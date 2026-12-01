// RophixStudioLauncherBeta.exe: the 2016 BootstrapperQTStudio. Installs the 2021M Studio (its exe is patched on disk),
// owns the rophix-studio: protocol (develop page Edit) and .rbxl/.rbxlx files.
//   rophix-studio:1+launchmode:edit+task:EditPlace+placeId:..+universeId:..+gameinfo:<ticket>
//   -start                         shortcut: just open studio
//   -task EditFile -localPlaceFile <file>   double clicked place file (anything after -task goes to studio as is)
#include "../common/Bootstrapper.h"
#include "../common/Shell.h"

using namespace rbx;

namespace {

uint64_t DirSize(const fs::path& d)
{
	uint64_t n = 0;
	std::error_code ec;
	for (auto& e : fs::recursive_directory_iterator(d, ec)) if (e.is_regular_file(ec)) n += e.file_size(ec);
	return n;
}

class Studio : public Bootstrapper
{
public:
	using Bootstrapper::Bootstrapper;

protected:
	std::wstring Id() const override { return L"Studio"; }
	std::string FriendlyName() const override { return Narrow(channel::Title(L"Rophix Studio")); }
	std::wstring VersionFile() const override { return L"versionQTStudio"; }
	std::wstring BootstrapperName() const override { return L"RophixStudioLauncherBeta.exe"; }
	std::wstring AppExe() const override { return L"RobloxStudioBeta.exe"; }
	bool HasLaunchButton() const override { return true; }
	bool WantsLaunch() const override { return !Url().empty() || Flag(L"start") || Option(L"task").has_value(); }

	void Configure(const fs::path& dir) override
	{
		auto boot = dir / BootstrapperName();
		auto studio = dir / AppExe();
		bool first = !RegGet(HKEY_CURRENT_USER, RegKey(), L"previous");
		const auto name = channel::Title(L"Rophix Studio"); // "Rophix Studio - staging" in a channel build
		shell::RegisterProtocol(channel::Id(L"rophix-studio"), name, boot, studio);
		if (!channel::On()) // .rbxl files stay with prod's studio
		{
			for (auto ext : { L".rbxl", L".rbxlx" })
				shell::RegisterFileType(ext, L"Rophix.Place", L"Rophix Place", boot, L"-task EditFile -localPlaceFile \"%1\"", studio);
			shell::NotifyAssocChanged();
		}
		auto start = shell::ShortcutPath(shell::Folder::StartMenu, name);
		auto desk = shell::ShortcutPath(shell::Folder::Desktop, name);
		shell::CreateShortcut(start, boot, L"-start", name);
		if (first || fs::exists(desk)) shell::CreateShortcut(desk, boot, L"-start", name);
		shell::RegisterUninstall(channel::Id(L"rophix-studio"), name, boot, dir, Version(), DirSize(dir));
	}

	void Unconfigure() override
	{
		shell::UnregisterProtocol(channel::Id(L"rophix-studio"));
		if (!channel::On())
		{
			for (auto ext : { L".rbxl", L".rbxlx" }) shell::UnregisterFileType(ext, L"Rophix.Place");
			shell::NotifyAssocChanged();
		}
		shell::RemoveShortcut(shell::ShortcutPath(shell::Folder::StartMenu, channel::Title(L"Rophix Studio")));
		shell::RemoveShortcut(shell::ShortcutPath(shell::Folder::Desktop, channel::Title(L"Rophix Studio")));
		shell::UnregisterUninstall(channel::Id(L"rophix-studio"));
	}

	void Launch(const fs::path& dir) override
	{
		std::vector<std::wstring> args;
		if (!Url().empty())
		{
			// website Edit: studio redeems the ticket itself (-ticket)
			auto kv = ParseProtocolUrl(Url());
			auto task = UrlValue(kv, L"task");
			args = { L"-task", task.empty() ? L"EditPlace" : task };
			for (auto [key, flag] : { std::pair{ L"placeid", L"-placeId" }, { L"universeid", L"-universeId" }, { L"gameinfo", L"-ticket" }, { L"browsertrackerid", L"-browserTrackerId" } })
				if (auto v = UrlValue(kv, key); !v.empty()) { args.push_back(flag); args.push_back(v); }
		}
		else if (auto task = Option(L"task"))
		{
			// file association / command line: forward everything from -task on, minus our own flags
			bool on = false;
			for (size_t i = 0; i < Args().size(); i++)
			{
				auto& a = Args()[i];
				auto l = Lower(a);
				if (l == L"-task") on = true;
				if (!on) continue;
				if (l == L"-updated" || l == L"-noselfupdate" || l == L"-check") continue;
				if (l == L"-host") { i++; continue; }
				args.push_back(a);
			}
		}
		auto pi = Spawn(dir / AppExe(), args, dir);
		CloseHandle(pi.hThread);
		CloseHandle(pi.hProcess);
	}
};

} // namespace

int APIENTRY wWinMain(HINSTANCE inst, HINSTANCE, LPWSTR, int) { return RunBootstrapper<Studio>(inst); }
