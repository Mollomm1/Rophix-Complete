// RophixPlayerLauncher.exe: the 2016 BootstrapperClient. Installs the player, owns the rophix-player: protocol, and starts
// the 2021 client with the in-memory patch (what rophix-client\launcher.py + patchkeys.py did).
//   rophix-player:1+launchmode:play+gameinfo:<ticket>+placelauncherurl:<url>+...   website Play
//   -app       lua app (start menu / desktop shortcut)
//   -check     verify every file, reinstall if something's off (launches do this too, see VerifyEveryLaunch)
// While the client runs this stays alive as its anticheat watchdog (common\Anticheat.h).
//   -uninstall
#include "../common/Anticheat.h"
#include "../common/Bootstrapper.h"
#include "../common/Patcher.h"
#include "../common/Shell.h"
#include <fstream>
#include <set>
#include <sstream>

using namespace rbx;

namespace {

uint64_t DirSize(const fs::path& d)
{
	uint64_t n = 0;
	std::error_code ec;
	for (auto& e : fs::recursive_directory_iterator(d, ec)) if (e.is_regular_file(ec)) n += e.file_size(ec);
	return n;
}

class Player : public Bootstrapper
{
public:
	using Bootstrapper::Bootstrapper;

protected:
	std::wstring Id() const override { return L"Player"; }
	std::string FriendlyName() const override { return Narrow(channel::Title(L"Rophix")); }
	std::wstring VersionFile() const override { return L"version"; }
	std::wstring BootstrapperName() const override { return L"RophixPlayerLauncher.exe"; }
	std::wstring AppExe() const override { return L"RobloxPlayerBeta.exe"; }
	bool WantsLaunch() const override { return !Url().empty() || Flag(L"app"); }
	bool VerifyEveryLaunch() const override { return WantsLaunch(); }

	// the launch ticket is good for 2 minutes and the client redeems it, so the session is made first thing
	anticheat::Session ac_;
	bool acStarted_ = false;
	void BeforeChecks() override
	{
		if (!WantsLaunch() || channel::On()) return; // channel builds (staging) run without the anticheat
		Message("Connecting to Rophix...");
		ac_ = anticheat::Begin(RegKey(), Url().empty() ? L"" : UrlValue(ParseProtocolUrl(Url()), L"gameinfo"), Version());
		acStarted_ = true;
	}

	void Configure(const fs::path& dir) override
	{
		auto boot = dir / BootstrapperName();
		bool first = !RegGet(HKEY_CURRENT_USER, RegKey(), L"previous");
		const auto name = channel::Title(L"Rophix Player"); // "Rophix Player - staging" in a channel build
		shell::RegisterProtocol(channel::Id(L"rophix-player"), channel::Title(L"Rophix"), boot, boot);
		shell::CreateShortcut(shell::ShortcutPath(shell::Folder::StartMenu, name), boot, L"-app", channel::Title(L"Rophix"));
		if (first) shell::CreateShortcut(shell::ShortcutPath(shell::Folder::Desktop, name), boot, L"-app", channel::Title(L"Rophix"));
		else if (fs::exists(shell::ShortcutPath(shell::Folder::Desktop, name))) // keep it, point it at the new version
			shell::CreateShortcut(shell::ShortcutPath(shell::Folder::Desktop, name), boot, L"-app", channel::Title(L"Rophix"));
		shell::RegisterUninstall(channel::Id(L"rophix-player"), name, boot, dir, Version(), DirSize(dir));
	}

	void Unconfigure() override
	{
		shell::UnregisterProtocol(channel::Id(L"rophix-player"));
		shell::RemoveShortcut(shell::ShortcutPath(shell::Folder::StartMenu, channel::Title(L"Rophix Player")));
		shell::RemoveShortcut(shell::ShortcutPath(shell::Folder::Desktop, channel::Title(L"Rophix Player")));
		shell::UnregisterUninstall(channel::Id(L"rophix-player"));
	}

	// http(s)://rophix.lol or a subdomain, nothing else (no userinfo tricks like https://rophix.lol@evil)
	static bool OurUrl(const std::wstring& url)
	{
		auto u = Lower(url);
		size_t start = u.starts_with(L"https://") ? 8 : u.starts_with(L"http://") ? 7 : std::wstring::npos;
		if (start == std::wstring::npos) return false;
		auto end = u.find_first_of(L"/?#", start);
		auto host = u.substr(start, end == std::wstring::npos ? std::wstring::npos : end - start);
		if (host.find(L'@') != std::wstring::npos || host.find(L'\\') != std::wstring::npos) return false;
		if (auto colon = host.find(L':'); colon != std::wstring::npos) host = host.substr(0, colon);
		const std::wstring base = L"rophix.lol";
		return host == base || (host.size() > base.size() && host.ends_with(L"." + base));
	}

	void Launch(const fs::path& dir) override
	{
		std::vector<std::wstring> args;
		if (Url().empty())
			args = { L"--app" };
		else
		{
			auto kv = ParseProtocolUrl(Url());
			auto ticket = UrlValue(kv, L"gameinfo"), placeUrl = UrlValue(kv, L"placelauncherurl");
			if (ticket.empty() || placeUrl.empty()) throw Error("This game link is missing its launch info. Please press Play again.");
			if (!OurUrl(placeUrl)) throw Error("This game link points somewhere else. Only press Play on the website."); // any page can fire rophix-player:, dont send the client to someone elses placelauncher
			auto or_ = [](std::wstring v, const wchar_t* d) { return v.empty() ? std::wstring(d) : v; };
			args = {
				L"--play",
				L"-a", L"https://auth.rophix.lol/v1/authentication-ticket/redeem",
				L"-t", ticket,
				L"-j", placeUrl,
				L"-b", or_(UrlValue(kv, L"browsertrackerid"), L"0"),
				L"--launchtime=" + or_(UrlValue(kv, L"launchtime"), L"0"),
				L"--rloc", or_(UrlValue(kv, L"robloxlocale"), L"en_us"),
				L"--gloc", or_(UrlValue(kv, L"gamelocale"), L"en_us"),
			};
		}
		// our join signature key ships in the player package
		std::ifstream in(dir / L"joinsig2.pub.pem", std::ios::binary);
		std::stringstream ss;
		ss << in.rdbuf();
		std::string pem = ss.str(), clean;
		for (char c : pem) if (c != '\r') clean += c;
		clean = Trim(clean);
		if (clean.find("BEGIN PUBLIC KEY") == std::string::npos) throw Error("Rophix's install is damaged (missing key). Run it with -check to repair.");
		if (!acStarted_ && !channel::On()) ac_ = anticheat::Offline(Version()); // offline start, no version check happened
		auto res = patcher::LaunchPatched(dir / AppExe(), args, clean, dir / L"rophix-patch.cache");
		if (channel::On()) return; // no anticheat in channel builds: nothing to watch, this process can go
		std::set<std::string> notes(integrity_.begin(), integrity_.end());
		for (auto& n : notes) anticheat::Report(ac_, "files_modified", n, "report");
		if (!res.pid) return;
		// the window goes, this process stays with the client until it exits
		if (Ui()) Ui()->Close();
		anticheat::Watch(ac_, res.pid, dir);
	}
};

} // namespace

int APIENTRY wWinMain(HINSTANCE inst, HINSTANCE, LPWSTR, int) { return RunBootstrapper<Player>(inst); }
