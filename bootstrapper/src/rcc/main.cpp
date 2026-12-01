// RophixRCCServiceBootstrapper.exe: the 2016 BootstrapperRccService, for rophix's arbiter instead of a Windows service.
// Deploys the published RCC into <arbiter>\RCC\version-x, points the arbiter's appsettings.json (Arbiter:RccExe/RccDir)
// at it and restarts the arbiter (the rphx watchdog brings it back in ~5s, on the new RCC).
//   -arbiter <folder>   rophix-arbiter folder (remembered; found automatically when run from inside it)
//   -norestart          switch the config only, the arbiter picks it up on its next start
//   -quiet              no window, errors on stderr (scripts / rphx)
//   -check, -uninstall  as the other bootstrappers (uninstall points the arbiter back at RCCService\)
#include "../common/Bootstrapper.h"
#include <tlhelp32.h>
#include <fstream>
#include <regex>
#include <sstream>

using namespace rbx;

namespace {

bool IsArbiterDir(const fs::path& d)
{
	std::error_code ec;
	auto cfg = d / L"appsettings.json";
	if (!fs::exists(cfg, ec)) return false;
	std::ifstream in(cfg);
	std::stringstream ss;
	ss << in.rdbuf();
	return ss.str().find("\"RccExe\"") != std::string::npos;
}

std::string ReadText(const fs::path& p)
{
	std::ifstream in(p, std::ios::binary);
	std::stringstream ss;
	ss << in.rdbuf();
	return ss.str();
}

std::string JsonPath(const fs::path& rel)
{
	auto s = Narrow(rel.generic_wstring());
	std::string out;
	for (char c : s) { if (c == '"' || c == '\\') out += '\\'; out += c; }
	return out;
}

// every process with this exe name whose image is under dir
std::vector<DWORD> ProcsUnder(const fs::path& dir, const std::wstring& name)
{
	std::vector<DWORD> out;
	auto base = Lower(fs::weakly_canonical(dir).wstring());
	if (!base.ends_with(L'\\')) base += L'\\';
	HANDLE snap = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
	if (snap == INVALID_HANDLE_VALUE) return out;
	PROCESSENTRY32W e{ sizeof(e) };
	for (BOOL ok = Process32FirstW(snap, &e); ok; ok = Process32NextW(snap, &e))
	{
		if (Lower(std::wstring(e.szExeFile)) != Lower(name)) continue;
		HANDLE h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, FALSE, e.th32ProcessID);
		if (!h) continue;
		wchar_t buf[1024];
		DWORD n = 1024;
		if (QueryFullProcessImageNameW(h, 0, buf, &n) && Lower(std::wstring(buf, n)).starts_with(base)) out.push_back(e.th32ProcessID);
		CloseHandle(h);
	}
	CloseHandle(snap);
	return out;
}

void Kill(DWORD pid)
{
	HANDLE h = OpenProcess(PROCESS_TERMINATE | SYNCHRONIZE, FALSE, pid);
	if (!h) return;
	TerminateProcess(h, 1);
	WaitForSingleObject(h, 5000);
	CloseHandle(h);
}

class Rcc : public Bootstrapper
{
public:
	Rcc(HINSTANCE inst, int argc, wchar_t** argv) : Bootstrapper(inst, argc, argv) { arbiter_ = FindArbiter(); }

protected:
	std::wstring Id() const override { return L"RCC"; }
	std::string FriendlyName() const override { return "RCC Service"; }
	std::wstring VersionFile() const override { return L"versionRCCService"; }
	std::wstring BootstrapperName() const override { return L"RophixRCCServiceBootstrapper.exe"; }
	std::wstring AppExe() const override { return L"RCCService.exe"; }
	bool WantsLaunch() const override { return true; } // "launch" = make sure the arbiter runs this version

	fs::path InstallRoot() const override
	{
		if (arbiter_.empty()) throw Error("Can't find the rophix-arbiter folder. Run this with -arbiter <path to rophix-arbiter>.");
		return arbiter_ / L"RCC";
	}

	void Configure(const fs::path&) override
	{
		RegSet(HKEY_CURRENT_USER, RegKey(), L"arbiter", arbiter_.wstring());
	}

	void Unconfigure() override
	{
		// back to the hand staged RCCService\ if it's still there
		if (!arbiter_.empty() && fs::exists(arbiter_ / L"RCCService" / L"RCCService.exe")) Log("{}", PointArbiter(arbiter_ / L"RCCService"));
	}

	void Launch(const fs::path& dir) override
	{
		auto summary = PointArbiter(dir);
		if (Ui()) Ui()->Error(summary, true);
	}

private:
	fs::path arbiter_;

	fs::path FindArbiter() const
	{
		if (auto a = Option(L"arbiter")) return fs::absolute(*a);
		if (auto r = RegGet(HKEY_CURRENT_USER, RegKey(), L"arbiter"); r && IsArbiterDir(*r)) return *r;
		// running from <arbiter>\RCC\version-x, or from somewhere inside it
		for (fs::path d : { SelfPath().parent_path(), fs::current_path() })
			for (; !d.empty() && d != d.root_path(); d = d.parent_path())
				if (IsArbiterDir(d)) return d;
		// the usual ROPHIX checkout
		wchar_t profile[MAX_PATH];
		if (GetEnvironmentVariableW(L"USERPROFILE", profile, MAX_PATH))
			if (auto d = fs::path(profile) / L"Documents" / L"ROPHIX" / L"rophix-arbiter"; IsArbiterDir(d)) return d;
		return {};
	}

	// appsettings.json Arbiter:RccExe/RccDir -> this version (relative to the arbiter), then restart the arbiter
	std::string PointArbiter(const fs::path& dir)
	{
		auto cfgPath = arbiter_ / L"appsettings.json";
		auto text = ReadText(cfgPath);
		auto rel = fs::relative(dir, arbiter_);
		auto exe = JsonPath(rel / AppExe()), rdir = JsonPath(rel);
		auto updated = std::regex_replace(text, std::regex(R"re("RccExe"\s*:\s*"[^"]*")re"), "\"RccExe\": \"" + exe + "\"");
		updated = std::regex_replace(updated, std::regex(R"re("RccDir"\s*:\s*"[^"]*")re"), "\"RccDir\": \"" + rdir + "\"");
		if (updated == text) { Log("arbiter already on {}", rdir); return "RCC Service " + Version() + " is up to date."; }

		Message("Switching the arbiter to " + Version() + "...");
		auto tmp = fs::path(cfgPath).concat(L".tmp");
		{
			std::ofstream out(tmp, std::ios::binary | std::ios::trunc);
			out << updated;
			if (!out) throw Error("Can't write " + Narrow(cfgPath.wstring()));
		}
		if (!MoveFileExW(tmp.c_str(), cfgPath.c_str(), MOVEFILE_REPLACE_EXISTING)) throw Error("Can't update " + Narrow(cfgPath.wstring()));
		Log("arbiter config -> {}", exe);

		if (Flag(L"norestart")) return "The arbiter will use RCC Service " + Version() + " the next time it starts.";
		// the arbiter only clears stale RCCs from its own (new) path, so the old ones go here
		auto arbiters = ProcsUnder(arbiter_, L"rophix-arbiter.exe");
		for (auto pid : arbiters) { Log("stopping arbiter pid {}", pid); Kill(pid); }
		for (auto pid : ProcsUnder(arbiter_, L"RCCService.exe"))
		{
			Log("stopping rcc pid {}", pid);
			Kill(pid);
		}
		if (arbiters.empty()) return "RCC Service " + Version() + " is installed. The arbiter wasn't running, it will use it when started.";
		return "RCC Service " + Version() + " is installed. The arbiter is restarting on it.";
	}
};

} // namespace

int APIENTRY wWinMain(HINSTANCE inst, HINSTANCE, LPWSTR, int)
{
	// -quiet from a console: attach so errors reach it
	AttachConsole(ATTACH_PARENT_PROCESS);
	return RunBootstrapper<Rcc>(inst);
}
