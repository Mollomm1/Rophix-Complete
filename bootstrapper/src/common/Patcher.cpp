#include "Patcher.h"
#include <winternl.h>
#include <chrono>
#include <fstream>
#include <sstream>
#include <thread>

#pragma comment(lib, "ntdll.lib")
#pragma comment(lib, "winmm.lib")

extern "C" {
NTSTATUS NTAPI NtSuspendProcess(HANDLE);
NTSTATUS NTAPI NtResumeProcess(HANDLE);
}
extern "C" __declspec(dllimport) unsigned int __stdcall timeBeginPeriod(unsigned int);
extern "C" __declspec(dllimport) unsigned int __stdcall timeEndPeriod(unsigned int);

namespace rbx::patcher {

namespace {

struct Section { uintptr_t addr; size_t size; };
struct Hit { uintptr_t addr; std::string data; };

std::string Read(HANDLE h, uintptr_t addr, size_t size)
{
	std::string buf(size, '\0');
	SIZE_T n = 0;
	if (!ReadProcessMemory(h, (LPCVOID)addr, buf.data(), size, &n)) return {};
	buf.resize(n);
	return buf;
}

bool Write(HANDLE h, uintptr_t addr, const std::string& data)
{
	DWORD old = 0, tmp = 0;
	VirtualProtectEx(h, (LPVOID)addr, data.size(), PAGE_READWRITE, &old);
	SIZE_T n = 0;
	BOOL ok = WriteProcessMemory(h, (LPVOID)addr, data.data(), data.size(), &n);
	VirtualProtectEx(h, (LPVOID)addr, data.size(), old, &tmp);
	return ok && n == data.size();
}

// main module base from the PEB: works while suspended (no loader data yet). 32 bit client = wow64 PEB, ImageBaseAddress at +8
uintptr_t ImageBase(HANDLE h)
{
	ULONG_PTR wow = 0;
	if (NtQueryInformationProcess(h, ProcessWow64Information, &wow, sizeof(wow), nullptr) == 0 && wow)
	{
		auto b = Read(h, wow + 8, 4);
		return b.size() == 4 ? *(uint32_t*)b.data() : 0;
	}
	PROCESS_BASIC_INFORMATION pbi{};
	NtQueryInformationProcess(h, ProcessBasicInformation, &pbi, sizeof(pbi), nullptr);
	auto b = Read(h, (uintptr_t)pbi.PebBaseAddress + 0x10, 8);
	return b.size() == 8 ? (uintptr_t) * (uint64_t*)b.data() : 0;
}

// .rdata/.data from the in-memory section table (names and ranges survive packing)
std::vector<Section> Sections(HANDLE h, uintptr_t base)
{
	auto hdr = Read(h, base, 0x1000);
	if (hdr.size() < 0x400) return {};
	uint32_t e = *(uint32_t*)&hdr[0x3c];
	uint16_t n = *(uint16_t*)&hdr[e + 6], opt = *(uint16_t*)&hdr[e + 20];
	std::vector<Section> out;
	for (int i = 0; i < n; i++)
	{
		size_t o = e + 24 + opt + i * 40;
		if (o + 40 > hdr.size()) break;
		std::string name(&hdr[o], strnlen(&hdr[o], 8));
		uint32_t vs = *(uint32_t*)&hdr[o + 8], va = *(uint32_t*)&hdr[o + 12];
		if (name == ".rdata" || name == ".data") out.push_back({ base + va, vs });
	}
	return out;
}

std::string Utf16(std::string_view a)
{
	std::string r;
	for (char c : a) { r += c; r += '\0'; }
	return r;
}

// every occurrence of needle in hay (optionally only when surrounded by NULs, i.e. a whole C string)
std::vector<size_t> FindAll(const std::string& hay, std::string_view needle, bool wholeString)
{
	std::vector<size_t> r;
	for (size_t p = hay.find(needle); p != std::string::npos; p = hay.find(needle, p + 1))
	{
		if (wholeString && ((p > 0 && hay[p - 1] != '\0') || (p + needle.size() < hay.size() && hay[p + needle.size()] != '\0'))) continue;
		r.push_back(p);
	}
	return r;
}

bool Base64Line(char c) { return isalnum((unsigned char)c) || c == '+' || c == '/' || c == '=' || c == '\n'; }

std::vector<Hit> Scan(HANDLE h, const std::vector<Section>& secs, const std::string& ours)
{
	std::vector<Hit> hits;
	const std::string begin = "-----BEGIN PUBLIC KEY-----\n", end = "-----END PUBLIC KEY-----";
	for (auto& s : secs)
	{
		auto mem = Read(h, s.addr, s.size);
		for (auto p : FindAll(mem, "roblox.com", false)) hits.push_back({ s.addr + p, "rophix.lol" });
		auto w = Utf16("roblox.com");
		for (auto p : FindAll(mem, w, false)) hits.push_back({ s.addr + p, Utf16("rophix.lol") });
		for (auto p : FindAll(mem, "rbxcdn.com", true)) hits.push_back({ s.addr + p, "rophix.lol" });
		// PEM blocks of the same length as ours (2048 bit keys), same as the python regex
		for (auto p : FindAll(mem, begin, false))
		{
			auto q = mem.find(end, p + begin.size());
			if (q == std::string::npos) continue;
			size_t body = q - (p + begin.size());
			if (body < 380 || body > 400) continue;
			if (!std::all_of(mem.begin() + p + begin.size(), mem.begin() + q, Base64Line)) continue;
			if (q + end.size() - p == ours.size()) hits.push_back({ s.addr + p, ours });
		}
	}
	return hits;
}

// unpacked: every cached target has a non zero first byte, or (no cache yet) both ends of .rdata hold data
bool Unpacked(HANDLE h, const std::vector<Section>& secs, const std::vector<Hit>& cached)
{
	if (!cached.empty())
	{
		for (auto& c : cached) { auto b = Read(h, c.addr, 1); if (b.empty() || b[0] == '\0') return false; }
		return true;
	}
	if (secs.empty()) return false;
	auto& s = secs[0];
	auto head = Read(h, s.addr, 0x1000), tail = Read(h, s.addr + s.size - 0x2000, 0x1000);
	return !head.empty() && !tail.empty() && std::count(head.begin(), head.end(), '\0') < 3000 && std::count(tail.begin(), tail.end(), '\0') < 3500;
}

std::string Hex(const std::string& s) { std::string r; for (unsigned char c : s) r += std::format("{:02x}", c); return r; }
std::string Unhex(const std::string& s) { std::string r; for (size_t i = 0; i + 1 < s.size(); i += 2) r += (char)std::stoi(s.substr(i, 2), nullptr, 16); return r; }

// cache: first line = exe key (size|mtime), then "rva hexdata" per hit
std::string ExeKey(const fs::path& exe)
{
	std::error_code ec;
	auto t = fs::last_write_time(exe, ec).time_since_epoch().count();
	return std::format("{}|{}", fs::file_size(exe, ec), t);
}

std::optional<std::vector<std::pair<uintptr_t, std::string>>> LoadCache(const fs::path& file, const std::string& key)
{
	std::ifstream in(file);
	std::string line;
	if (!std::getline(in, line) || line != key) return std::nullopt;
	std::vector<std::pair<uintptr_t, std::string>> r;
	while (std::getline(in, line))
	{
		std::istringstream l(line);
		uintptr_t rva; std::string hex;
		if (l >> std::hex >> rva >> hex) r.push_back({ rva, Unhex(hex) });
	}
	return r.empty() ? std::nullopt : std::optional(r);
}

void SaveCache(const fs::path& file, const std::string& key, uintptr_t base, const std::vector<Hit>& hits)
{
	std::ofstream out(file, std::ios::trunc);
	out << key << "\n";
	for (auto& h : hits) out << std::hex << (h.addr - base) << " " << Hex(h.data) << "\n";
}

} // namespace

Result LaunchPatched(const fs::path& exe, const std::vector<std::wstring>& args, const std::string& ours, const fs::path& cacheFile)
{
	auto pi = Spawn(exe, args, exe.parent_path(), true);
	HANDLE h = pi.hProcess;
	struct Closer { PROCESS_INFORMATION& p; ~Closer() { CloseHandle(p.hThread); CloseHandle(p.hProcess); } } closer{ pi };
	Result res{ pi.dwProcessId };

	timeBeginPeriod(1);
	auto t0 = std::chrono::steady_clock::now();
	auto elapsed = [&] { return std::chrono::duration<double>(std::chrono::steady_clock::now() - t0).count(); };
	uintptr_t base = ImageBase(h);
	auto secs = Sections(h, base);
	auto key = ExeKey(exe);
	auto cache = LoadCache(cacheFile, key);
	std::vector<Hit> cached;
	if (cache) for (auto& [rva, d] : *cache) cached.push_back({ base + rva, d });
	Log("patcher: base {:#x}, {} sections, {} cached hits", base, secs.size(), cached.size());

	// CREATE_SUSPENDED left the main thread suspended: resume once, then slice the whole process until it unpacks
	NtResumeProcess(h);
	bool ready = false;
	while (elapsed() < 30)
	{
		std::this_thread::sleep_for(std::chrono::milliseconds(1));
		NtSuspendProcess(h);
		if (WaitForSingleObject(h, 0) == WAIT_OBJECT_0) break; // it died
		if (Unpacked(h, secs, cached)) { ready = true; break; }
		NtResumeProcess(h);
	}
	if (ready)
	{
		std::vector<Hit> hits = cache ? cached : Scan(h, secs, ours);
		if (!cache && !hits.empty()) SaveCache(cacheFile, key, base, hits);
		res.total = (int)hits.size();
		for (auto& hit : hits) if (Write(h, hit.addr, hit.data)) res.patched++;
	}
	res.seconds = elapsed();
	NtResumeProcess(h);
	timeEndPeriod(1);
	Log("patcher: patched {}/{} (hosts/keys/cdn) after {:.3f}s{}", res.patched, res.total, res.seconds, ready ? "" : " - never unpacked");
	if (!ready) throw Error("Rophix didn't start properly. Please try again.");
	return res;
}

} // namespace rbx::patcher
