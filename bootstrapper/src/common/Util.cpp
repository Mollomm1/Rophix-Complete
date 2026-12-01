#include "Util.h"
#include "Channel.h"
#include <bcrypt.h>
#include <shlobj.h>
#include <algorithm>
#include <chrono>
#include <fstream>
#include <mutex>
#include <thread>

#pragma comment(lib, "bcrypt.lib")

namespace rbx {

std::wstring Widen(std::string_view s)
{
	if (s.empty()) return {};
	int n = MultiByteToWideChar(CP_UTF8, 0, s.data(), (int)s.size(), nullptr, 0);
	std::wstring w(n, L'\0');
	MultiByteToWideChar(CP_UTF8, 0, s.data(), (int)s.size(), w.data(), n);
	return w;
}

std::string Narrow(std::wstring_view s)
{
	if (s.empty()) return {};
	int n = WideCharToMultiByte(CP_UTF8, 0, s.data(), (int)s.size(), nullptr, 0, nullptr, nullptr);
	std::string a(n, '\0');
	WideCharToMultiByte(CP_UTF8, 0, s.data(), (int)s.size(), a.data(), n, nullptr, nullptr);
	return a;
}

std::string Lower(std::string s) { std::ranges::transform(s, s.begin(), [](unsigned char c) { return (char)tolower(c); }); return s; }
std::wstring Lower(std::wstring s) { std::ranges::transform(s, s.begin(), [](wchar_t c) { return (wchar_t)towlower(c); }); return s; }

std::string Trim(std::string s)
{
	auto ws = [](unsigned char c) { return isspace(c); };
	while (!s.empty() && ws(s.back())) s.pop_back();
	size_t i = 0;
	while (i < s.size() && ws(s[i])) i++;
	return s.substr(i);
}

// ---- log ----
static std::mutex g_logLock;
static std::ofstream g_log;

void LogOpen(std::wstring_view product)
{
	auto dir = RophixRoot() / L"Logs";
	std::error_code ec;
	fs::create_directories(dir, ec);
	SYSTEMTIME t; GetLocalTime(&t);
	auto name = std::format(L"{}_{:04}{:02}{:02}T{:02}{:02}{:02}_{}.log", product, t.wYear, t.wMonth, t.wDay, t.wHour, t.wMinute, t.wSecond, GetCurrentProcessId());
	std::lock_guard l(g_logLock);
	g_log.open(dir / name, std::ios::app);
}

void LogLine(std::string_view line)
{
	SYSTEMTIME t; GetLocalTime(&t);
	auto s = std::format("{:02}:{:02}:{:02}.{:03} {}\n", t.wHour, t.wMinute, t.wSecond, t.wMilliseconds, line);
	std::lock_guard l(g_logLock);
	if (g_log.is_open()) { g_log << s; g_log.flush(); }
	OutputDebugStringA(s.c_str());
}

// ---- paths ----
fs::path LocalAppData()
{
	PWSTR p = nullptr;
	if (FAILED(SHGetKnownFolderPath(FOLDERID_LocalAppData, 0, nullptr, &p))) throw Error("Can't find the local app data folder.");
	fs::path r = p;
	CoTaskMemFree(p);
	return r;
}

fs::path RophixRoot() { return LocalAppData() / channel::Folder(); } // a channel build (staging) keeps its own
fs::path VersionsDir() { return RophixRoot() / L"Versions"; }

fs::path SelfPath()
{
	std::wstring buf(MAX_PATH, L'\0');
	for (;;)
	{
		DWORD n = GetModuleFileNameW(nullptr, buf.data(), (DWORD)buf.size());
		if (n < buf.size()) { buf.resize(n); return buf; }
		buf.resize(buf.size() * 2);
	}
}

fs::path TempFile(std::wstring_view ext)
{
	wchar_t dir[MAX_PATH + 1];
	GetTempPathW(MAX_PATH + 1, dir);
	static std::atomic<unsigned> counter{ 0 };
	return fs::path(dir) / std::format(L"rophix-{}-{}-{}{}", GetCurrentProcessId(), GetTickCount64(), counter++, ext);
}

// ---- md5 (CNG) ----
namespace {
struct Md5Ctx
{
	BCRYPT_ALG_HANDLE alg = nullptr;
	BCRYPT_HASH_HANDLE hash = nullptr;
	Md5Ctx()
	{
		if (BCryptOpenAlgorithmProvider(&alg, BCRYPT_MD5_ALGORITHM, nullptr, 0) != 0 ||
			BCryptCreateHash(alg, &hash, nullptr, 0, nullptr, 0, 0) != 0) throw Error("MD5 is unavailable.");
	}
	~Md5Ctx() { if (hash) BCryptDestroyHash(hash); if (alg) BCryptCloseAlgorithmProvider(alg, 0); }
	void Add(const void* p, size_t n) { BCryptHashData(hash, (PUCHAR)p, (ULONG)n, 0); }
	std::string Hex()
	{
		unsigned char d[16];
		BCryptFinishHash(hash, d, 16, 0);
		std::string s;
		for (auto b : d) s += std::format("{:02x}", b);
		return s;
	}
};
}

std::string Md5(const void* data, size_t len) { Md5Ctx c; c.Add(data, len); return c.Hex(); }

std::string Md5File(const fs::path& p)
{
	HANDLE f = CreateFileW(p.c_str(), GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_DELETE, nullptr, OPEN_EXISTING, FILE_FLAG_SEQUENTIAL_SCAN, nullptr);
	if (f == INVALID_HANDLE_VALUE) return {};
	Md5Ctx c;
	std::vector<char> buf(1 << 20);
	DWORD n = 0;
	while (ReadFile(f, buf.data(), (DWORD)buf.size(), &n, nullptr) && n) c.Add(buf.data(), n);
	CloseHandle(f);
	return c.Hex();
}

// ---- registry ----
std::optional<std::wstring> RegGet(HKEY root, const std::wstring& key, const std::wstring& name)
{
	DWORD size = 0, type = 0;
	if (RegGetValueW(root, key.c_str(), name.empty() ? nullptr : name.c_str(), RRF_RT_REG_SZ, &type, nullptr, &size) != ERROR_SUCCESS) return std::nullopt;
	std::wstring v(size / sizeof(wchar_t), L'\0');
	if (RegGetValueW(root, key.c_str(), name.empty() ? nullptr : name.c_str(), RRF_RT_REG_SZ, &type, v.data(), &size) != ERROR_SUCCESS) return std::nullopt;
	v.resize(wcsnlen(v.c_str(), v.size()));
	return v;
}

void RegSet(HKEY root, const std::wstring& key, const std::wstring& name, const std::wstring& value)
{
	HKEY h;
	if (RegCreateKeyExW(root, key.c_str(), 0, nullptr, 0, KEY_SET_VALUE, nullptr, &h, nullptr) != ERROR_SUCCESS)
		throw Error("Can't write registry key " + Narrow(key));
	RegSetValueExW(h, name.empty() ? nullptr : name.c_str(), 0, REG_SZ, (const BYTE*)value.c_str(), DWORD((value.size() + 1) * sizeof(wchar_t)));
	RegCloseKey(h);
}

void RegSetDword(HKEY root, const std::wstring& key, const std::wstring& name, DWORD value)
{
	HKEY h;
	if (RegCreateKeyExW(root, key.c_str(), 0, nullptr, 0, KEY_SET_VALUE, nullptr, &h, nullptr) != ERROR_SUCCESS)
		throw Error("Can't write registry key " + Narrow(key));
	RegSetValueExW(h, name.c_str(), 0, REG_DWORD, (const BYTE*)&value, sizeof(value));
	RegCloseKey(h);
}

void RegDeleteTree(HKEY root, const std::wstring& key) { RegDeleteTreeW(root, key.c_str()); RegDeleteKeyW(root, key.c_str()); }

// ---- processes ----
std::wstring Quote(std::wstring_view a)
{
	if (!a.empty() && a.find_first_of(L" \t\"") == std::wstring_view::npos) return std::wstring(a);
	std::wstring r = L"\"";
	size_t slashes = 0;
	for (wchar_t c : a)
	{
		if (c == L'\\') { slashes++; continue; }
		if (c == L'"') r.append(slashes * 2 + 1, L'\\');
		else r.append(slashes, L'\\');
		slashes = 0;
		r += c;
	}
	r.append(slashes * 2, L'\\');
	return r + L"\"";
}

std::wstring JoinArgs(const std::vector<std::wstring>& args)
{
	std::wstring r;
	for (auto& a : args) { if (!r.empty()) r += L' '; r += Quote(a); }
	return r;
}

PROCESS_INFORMATION Spawn(const fs::path& exe, const std::vector<std::wstring>& args, const fs::path& cwd, bool suspended)
{
	std::wstring cmd = Quote(exe.wstring());
	if (!args.empty()) cmd += L" " + JoinArgs(args);
	STARTUPINFOW si{ sizeof(si) };
	PROCESS_INFORMATION pi{};
	if (!CreateProcessW(exe.c_str(), cmd.data(), nullptr, nullptr, FALSE, suspended ? CREATE_SUSPENDED : 0, nullptr,
		cwd.empty() ? nullptr : cwd.c_str(), &si, &pi))
		throw Error(std::format("Couldn't start {} (error {}).", Narrow(exe.filename().wstring()), GetLastError()));
	Log("started {} pid {}", Narrow(cmd), pi.dwProcessId);
	return pi;
}

std::wstring UrlDecode(std::wstring_view s)
{
	std::string bytes;
	for (size_t i = 0; i < s.size(); i++)
	{
		if (s[i] == L'%' && i + 2 < s.size() && iswxdigit(s[i + 1]) && iswxdigit(s[i + 2]))
		{
			bytes += (char)std::stoi(std::string{ (char)s[i + 1], (char)s[i + 2] }, nullptr, 16);
			i += 2;
		}
		else bytes += Narrow(std::wstring(1, s[i]));
	}
	return Widen(bytes);
}

std::vector<std::pair<std::wstring, std::wstring>> ParseProtocolUrl(std::wstring_view url)
{
	std::vector<std::pair<std::wstring, std::wstring>> out;
	auto colon = url.find(L':');
	std::wstring_view body = colon == std::wstring_view::npos ? url : url.substr(colon + 1);
	size_t start = 0;
	while (start <= body.size())
	{
		size_t plus = body.find(L'+', start);
		auto tok = body.substr(start, plus == std::wstring_view::npos ? std::wstring_view::npos : plus - start);
		if (auto c = tok.find(L':'); c != std::wstring_view::npos) out.push_back({ Lower(std::wstring(tok.substr(0, c))), UrlDecode(tok.substr(c + 1)) });
		if (plus == std::wstring_view::npos) break;
		start = plus + 1;
	}
	return out;
}

std::wstring UrlValue(const std::vector<std::pair<std::wstring, std::wstring>>& kv, std::wstring_view key)
{
	for (auto& [k, v] : kv) if (k == key) return v;
	return {};
}

bool RemoveTree(const fs::path& p)
{
	for (int i = 0; i < 5; i++)
	{
		std::error_code ec;
		fs::remove_all(p, ec);
		if (!fs::exists(p, ec)) return true;
		std::this_thread::sleep_for(std::chrono::milliseconds(300));
	}
	Log("couldn't remove {}", Narrow(p.wstring()));
	return false;
}

} // namespace rbx
