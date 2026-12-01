#include "Anticheat.h"
#include "Http.h"
#include "Json.h"
#include "Signature.h"
#include <bcrypt.h>
#include <psapi.h>
#include <tlhelp32.h>
#include <wincrypt.h>
#include <chrono>
#include <map>
#include <memory>
#include <set>
#include <thread>

namespace rbx::anticheat {

namespace {

const std::wstring Api = L"https://games.rophix.lol/v1/anticheat/";
struct Outdated : Error { using Error::Error; };
constexpr UINT KilledExitCode = 0xAC0;

#ifdef ROPHIX_AC_SECRET
const std::string_view Secret = ROPHIX_AC_SECRET;
#else
const std::string_view Secret = ""; // unsigned heartbeats, only accepted while the server has no Anticheat:LauncherSecret
#endif

std::string HmacHex(std::string_view key, std::string_view msg)
{
	BYTE out[32]{};
	if (BCryptHash(BCRYPT_HMAC_SHA256_ALG_HANDLE, (PUCHAR)key.data(), (ULONG)key.size(), (PUCHAR)msg.data(), (ULONG)msg.size(), out, sizeof out) != 0) return {};
	std::string hex;
	for (auto b : out) hex += std::format("{:02x}", b);
	return hex;
}

// fresh chain (start menu launch, or the old chain broke): /rules with the token
bool Rechain(Session& s)
{
	auto r = http::PostJson(Api + L"rules", std::format(R"({{"token":{},"launcherMd5":{}}})", json::Quote(s.token), json::Quote(Md5File(SelfPath()))));
	if (r.status != 200) { Log("anticheat: new chain answered {}", r.status); return false; }
	auto res = json::Parse(r.body);
	s.sessionId = res["sessionId"].Str();
	s.nonce = res["nonce"].Str();
	return !s.sessionId.empty();
}

Rules Defaults()
{
	// used when the server can't be reached; the server's list (appsettings Anticheat) is the real one
	Rules r;
	r.blockedProcesses = { L"cheatengine-x86_64.exe", L"cheatengine-i386.exe", L"cheatengine-x86_64-sse4-avx2.exe", L"cheatengine.exe" };
	r.blockedModules = { L"speedhack-i386.dll", L"speedhack-x86_64.dll", L"vehdebug-i386.dll", L"vehdebug-x86_64.dll" };
	r.allowedModules = { L"rtsshooks.dll", L"rtsshooks64.dll", L"gameoverlayrenderer.dll", L"discord_hook.dll", L"graphics-hook32.dll", L"graphics-hook64.dll" };
	return r;
}

std::vector<std::wstring> LowerList(const json::Value& v)
{
	std::vector<std::wstring> out;
	for (auto& s : v.Strings()) out.push_back(Lower(Widen(s)));
	return out;
}

std::string Action(const json::Value& v, std::string fallback)
{
	auto s = Lower(v.Str());
	return s == "kill" || s == "report" || s == "off" ? s : fallback;
}

Rules ParseRules(const json::Value& r)
{
	auto out = Defaults();
	if (r.kind != json::Value::Kind::Object) return out;
	out.heartbeatSeconds = std::clamp((int)r["heartbeatSeconds"].Num(15), 5, 60);
	out.scanSeconds = std::clamp((int)r["scanSeconds"].Num(3), 1, 30);
	out.privateExecMinKb = std::clamp((int)r["privateExecMinKb"].Num(256), 16, 1 << 20);
	out.unsignedModule = Action(r["unsignedModuleAction"], out.unsignedModule);
	out.privateExec = Action(r["privateExecAction"], out.privateExec);
	out.debugger = Action(r["debuggerAction"], out.debugger);
	if (r["blockedProcesses"].kind == json::Value::Kind::Array) out.blockedProcesses = LowerList(r["blockedProcesses"]);
	if (r["blockedModules"].kind == json::Value::Kind::Array) out.blockedModules = LowerList(r["blockedModules"]);
	if (r["allowedModules"].kind == json::Value::Kind::Array) out.allowedModules = LowerList(r["allowedModules"]);
	return out;
}

// the token at rest: DPAPI (this windows user only), hex in the registry
std::wstring Protect(const std::string& plain)
{
	DATA_BLOB in{ (DWORD)plain.size(), (BYTE*)plain.data() }, out{};
	if (!CryptProtectData(&in, L"rophix launcher", nullptr, nullptr, nullptr, CRYPTPROTECT_UI_FORBIDDEN, &out)) return {};
	std::wstring hex;
	for (DWORD i = 0; i < out.cbData; i++) hex += std::format(L"{:02x}", out.pbData[i]);
	LocalFree(out.pbData);
	return hex;
}

std::string Unprotect(const std::wstring& hex)
{
	std::string bytes;
	for (size_t i = 0; i + 1 < hex.size(); i += 2) bytes += (char)wcstoul(hex.substr(i, 2).c_str(), nullptr, 16);
	DATA_BLOB in{ (DWORD)bytes.size(), (BYTE*)bytes.data() }, out{};
	if (bytes.empty() || !CryptUnprotectData(&in, nullptr, nullptr, nullptr, nullptr, CRYPTPROTECT_UI_FORBIDDEN, &out)) return {};
	std::string plain((char*)out.pbData, out.cbData);
	LocalFree(out.pbData);
	return plain;
}

bool In(const std::vector<std::wstring>& list, const std::wstring& name) { return std::ranges::find(list, name) != list.end(); }

std::wstring FileName(const std::wstring& path)
{
	auto slash = path.find_last_of(L"\\/");
	return slash == std::wstring::npos ? path : path.substr(slash + 1);
}

class Watcher
{
public:
	Watcher(const Session& s, HANDLE h, DWORD pid, const fs::path& installDir) : s_(s), h_(h), pid_(pid)
	{
		wchar_t win[MAX_PATH]{};
		GetWindowsDirectoryW(win, MAX_PATH);
		windir_ = Lower(std::wstring(win)) + L"\\";
		install_ = Lower(installDir.wstring()) + L"\\";
	}

	void Run()
	{
		auto stop = std::make_shared<std::atomic<bool>>(false);
		auto scans = std::make_shared<std::atomic<int>>(0);
		if (!s_.token.empty())
		{
			// own thread: a slow request never holds up scanning. Detached, the process ends right after Watch anyway
			std::thread([s = s_, pid = pid_, stop, scans]() mutable {
				for (long long seq = 1; !*stop;)
				{
					try
					{
						if (s.sessionId.empty() && Rechain(s)) seq = 1;
						int n = scans->load();
						auto sig = HmacHex(Secret, std::format("{}|{}|{}|{}|{}", s.sessionId, seq, s.nonce, n, pid));
						auto body = std::format(R"({{"token":{},"sessionId":{},"pid":{},"seq":{},"scans":{},"sig":{}}})",
							json::Quote(s.token), json::Quote(s.sessionId), pid, seq, n, json::Quote(sig));
						auto r = http::PostJson(Api + L"heartbeat", body);
						if (r.status == 200) { s.nonce = json::Parse(r.body)["nonce"].Str(); seq++; }
						else if (r.status == 409) { Log("anticheat: heartbeat chain broken, starting a new one"); s.sessionId.clear(); }
						else if (r.status == 401) { Log("anticheat: token rejected, no more heartbeats"); return; }
						else Log("anticheat: heartbeat answered {}", r.status); // 422: scans didn't move, same seq next time
					}
					catch (std::exception& e) { Log("anticheat: heartbeat failed: {}", e.what()); }
					for (int i = 0; i < s.rules.heartbeatSeconds * 4 && !*stop; i++) std::this_thread::sleep_for(std::chrono::milliseconds(250));
				}
			}).detach();
		}
		Log("anticheat: watching pid {} (token {})", pid_, s_.token.empty() ? "none" : "yes");
		for (int tick = 0;; tick++)
		{
			if (Scan(tick)) break;
			(*scans)++;
			if (WaitForSingleObject(h_, s_.rules.scanSeconds * 1000) != WAIT_TIMEOUT) break;
		}
		*stop = true;
		DWORD code = 0;
		GetExitCodeProcess(h_, &code);
		Log("anticheat: client exited ({:#x})", code);
	}

private:
	// true when the client was closed
	bool Hit(std::string_view kind, const std::string& detail, std::string_view action, const std::wstring& what)
	{
		if (action == "off") return false;
		if (!reported_.insert(std::string(kind) + "|" + detail).second) return false;
		Log("anticheat: {} ({}): {}", kind, action, detail);
		if (action != "kill")
		{
			std::thread([s = s_, k = std::string(kind), detail, a = std::string(action)] { Report(s, k, detail, a); }).detach();
			return false;
		}
		TerminateProcess(h_, KilledExitCode);
		Report(s_, kind, detail, action);
		auto text = L"Anticheat Detected " + what;
		MessageBoxW(nullptr, text.c_str(), L"Rophix", MB_OK | MB_ICONWARNING | MB_SETFOREGROUND | MB_TOPMOST);
		return true;
	}

	bool Scan(int tick)
	{
		BOOL dbg = FALSE;
		if (CheckRemoteDebuggerPresent(h_, &dbg) && dbg && Hit("debugger", "a debugger is attached to the client", s_.rules.debugger, L"debugger")) return true;
		if (Modules() || Processes()) return true;
		if (tick % 5 == 0 && PrivateExec()) return true;
		return false;
	}

	bool Modules()
	{
		std::vector<HMODULE> mods(1024);
		DWORD need = 0;
		// can fail while the loader is still busy right after start (ERROR_PARTIAL_COPY), next scan gets it
		if (!EnumProcessModulesEx(h_, mods.data(), (DWORD)(mods.size() * sizeof(HMODULE)), &need, LIST_MODULES_ALL)) return false;
		if (need > mods.size() * sizeof(HMODULE))
		{
			mods.resize(need / sizeof(HMODULE) + 64);
			if (!EnumProcessModulesEx(h_, mods.data(), (DWORD)(mods.size() * sizeof(HMODULE)), &need, LIST_MODULES_ALL)) return false;
		}
		mods.resize(std::min<size_t>(mods.size(), need / sizeof(HMODULE)));
		for (auto m : mods)
		{
			wchar_t buf[MAX_PATH * 2]{};
			if (!GetModuleFileNameExW(h_, m, buf, (DWORD)std::size(buf))) continue;
			std::wstring path = buf, lp = Lower(path);
			if (!seenModules_.insert(lp).second) continue;
			auto name = FileName(lp);
			if (In(s_.rules.blockedModules, name) && Hit("blocked_module", Narrow(path), "kill", FileName(path))) return true;
			if (lp.starts_with(windir_) || lp.starts_with(install_) || In(s_.rules.allowedModules, name)) continue;
			if (!sig::SignedByAnyone(path) &&
				Hit("unsigned_module", Narrow(path), s_.rules.unsignedModule, FileName(path))) return true;
		}
		return false;
	}

	bool Processes()
	{
		HANDLE snap = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
		if (snap == INVALID_HANDLE_VALUE) return false;
		PROCESSENTRY32W pe{ sizeof pe };
		std::wstring found;
		for (BOOL ok = Process32FirstW(snap, &pe); ok; ok = Process32NextW(snap, &pe))
			if (In(s_.rules.blockedProcesses, Lower(std::wstring(pe.szExeFile)))) { found = pe.szExeFile; break; }
		CloseHandle(snap);
		return !found.empty() && Hit("cheat_process", Narrow(found), "kill", found);
	}

	// code living in private memory no module owns: manual mapped dlls, shellcode
	bool PrivateExec()
	{
		std::map<uintptr_t, size_t> allocs;
		MEMORY_BASIC_INFORMATION mbi{};
		constexpr DWORD exec = PAGE_EXECUTE | PAGE_EXECUTE_READ | PAGE_EXECUTE_READWRITE | PAGE_EXECUTE_WRITECOPY;
		for (uintptr_t a = 0; VirtualQueryEx(h_, (LPCVOID)a, &mbi, sizeof mbi) == sizeof mbi;)
		{
			if (mbi.State == MEM_COMMIT && mbi.Type == MEM_PRIVATE && (mbi.Protect & exec) && !(mbi.Protect & PAGE_GUARD))
				allocs[(uintptr_t)mbi.AllocationBase] += mbi.RegionSize;
			auto next = (uintptr_t)mbi.BaseAddress + mbi.RegionSize;
			if (next <= a) break;
			a = next;
		}
		for (auto& [base, size] : allocs)
		{
			auto kb = size >> 10;
			if ((int)kb < s_.rules.privateExecMinKb || !flaggedAllocs_.insert(base).second) continue;
			if (Hit("private_exec", std::format("{} KB of executable memory no module owns", kb), s_.rules.privateExec, L"injected code")) return true;
		}
		return false;
	}

	const Session& s_;
	HANDLE h_;
	DWORD pid_;
	std::wstring windir_, install_;
	std::set<std::wstring> seenModules_;
	std::set<std::string> reported_;
	std::set<uintptr_t> flaggedAllocs_;
};

} // namespace

Session Offline(const std::string& launcherVersion)
{
	Session s;
	s.rules = Defaults();
	s.launcherVersion = launcherVersion;
	return s;
}

Session Begin(const std::wstring& regKey, const std::wstring& ticket, const std::string& launcherVersion)
{
	auto s = Offline(launcherVersion);
	try
	{
		json::Value res;
		if (!ticket.empty())
		{
			auto r = http::PostJson(Api + L"session", std::format(R"({{"ticket":{},"launcherVersion":{},"launcherMd5":{}}})",
				json::Quote(Narrow(ticket)), json::Quote(launcherVersion), json::Quote(Md5File(SelfPath()))));
			if (r.status == 426) throw Outdated("Rophix needs to update. Press Play again."); // games refused this launcher build
			if (r.status != 200) { Log("anticheat: session answered {}", r.status); return s; }
			res = json::Parse(r.body);
			s.token = res["token"].Str();
			if (!s.token.empty()) RegSet(HKEY_CURRENT_USER, regKey, L"acToken", Protect(s.token));
		}
		else if (auto stored = RegGet(HKEY_CURRENT_USER, regKey, L"acToken"); stored && !stored->empty())
		{
			auto token = Unprotect(*stored);
			if (token.empty()) return s;
			auto r = http::PostJson(Api + L"rules", std::format(R"({{"token":{},"launcherMd5":{}}})", json::Quote(token), json::Quote(Md5File(SelfPath()))));
			if (r.status == 401) { RegSet(HKEY_CURRENT_USER, regKey, L"acToken", L""); Log("anticheat: stored token expired"); return s; }
			if (r.status != 200) { Log("anticheat: rules answered {}", r.status); return s; }
			res = json::Parse(r.body);
			s.token = token;
		}
		else
		{
			Log("anticheat: no launch ticket and no stored token, scanning without a session");
			return s;
		}
		s.userId = (long long)res["userId"].Num();
		s.sessionId = res["sessionId"].Str();
		s.nonce = res["nonce"].Str();
		s.rules = ParseRules(res["rules"]);
		Log("anticheat: session for user {}", s.userId);
	}
	catch (Outdated&) { throw; } // shown to the player; network errors (also Error) just mean no session
	catch (std::exception& e)
	{
		Log("anticheat: no session ({})", e.what());
		s.token.clear();
	}
	return s;
}

void Report(const Session& s, std::string_view kind, std::string_view detail, std::string_view action)
{
	if (s.token.empty()) return;
	try
	{
		auto body = std::format(R"({{"token":{},"kind":{},"detail":{},"action":{},"launcherVersion":{}}})",
			json::Quote(s.token), json::Quote(kind), json::Quote(detail), json::Quote(action), json::Quote(s.launcherVersion));
		auto r = http::PostJson(Api + L"detection", body);
		if (r.status != 200) Log("anticheat: detection answered {}", r.status);
	}
	catch (std::exception& e) { Log("anticheat: report failed: {}", e.what()); }
}

void Watch(const Session& s, DWORD pid, const fs::path& installDir)
{
	HANDLE h = OpenProcess(SYNCHRONIZE | PROCESS_QUERY_INFORMATION | PROCESS_VM_READ | PROCESS_TERMINATE, FALSE, pid);
	if (!h) { Log("anticheat: can't open the client ({})", GetLastError()); return; }
	Watcher(s, h, pid, installDir).Run();
	CloseHandle(h);
}

} // namespace rbx::anticheat
