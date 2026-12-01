#pragma once
#include "Channel.h"
#include "Dialog.h"
#include <shellapi.h>
#include <map>
#include <memory>

namespace rbx {

// the 2016 Bootstrapper::run() flow without boost/ATL/analytics:
//   version check -> self update -> install/update (rbxPkgManifest zips) -> product setup -> launch
// Products subclass it (BootstrapperClient / BootstrapperQTStudio / BootstrapperRccService in 2016).
class Bootstrapper
{
public:
	Bootstrapper(HINSTANCE inst, int argc, wchar_t** argv);
	virtual ~Bootstrapper() = default;
	int Main(); // runs the dialog on this thread and the work on another, returns the exit code

protected:
	// ---- product ----
	virtual std::wstring Id() const = 0;                 // Player / Studio / RCC: registry key, logs, uninstall key
	virtual std::string FriendlyName() const = 0;        // shown in messages ("Rophix", "Rophix Studio")
	virtual std::wstring VersionFile() const = 0;        // version / versionQTStudio / versionRCCService
	virtual std::wstring BootstrapperName() const = 0;   // RophixPlayerLauncher.exe ...
	virtual std::wstring AppExe() const = 0;             // RobloxPlayerBeta.exe ...
	virtual bool HasLaunchButton() const { return false; }
	virtual fs::path InstallRoot() const { return VersionsDir(); }
	virtual void Configure(const fs::path& dir) = 0;     // after install: protocol, shortcuts, uninstall entry
	virtual void Unconfigure() = 0;                      // uninstall: undo Configure
	virtual bool WantsLaunch() const = 0;                // the command line asks to start the app
	virtual void Launch(const fs::path& dir) = 0;        // start it (dialog still up for messages)
	virtual bool VerifyEveryLaunch() const { return false; } // md5 every file before launching, not only with -check
	virtual void BeforeChecks() {}                       // version known, about to check the install (player: anticheat session)

	// ---- helpers for products ----
	std::wstring RegKey() const { return L"Software\\" + channel::Folder() + L"\\" + Id(); } // channel builds: their own key
	bool Flag(std::wstring_view name) const;             // -name present
	std::optional<std::wstring> Option(std::wstring_view name) const; // -name value
	const std::vector<std::wstring>& Args() const { return args_; }
	std::wstring Url() const { return url_; }            // protocol url (first arg with a ':' scheme), or empty
	void Message(std::string_view m) { Log("> {}", m); if (dialog_) dialog_->SetMessage(m); }
	Dialog* Ui() { return dialog_.get(); }
	std::wstring SetupHost() const { return setupHost_; }
	std::string Version() const { return version_; }
	fs::path CurrentDir() const { return InstallRoot() / Widen(version_); }
	std::optional<fs::path> InstalledDir() const;        // registry version folder if its exe exists
	bool quiet_ = false;                                 // no window (rcc console mode, -quiet)
	std::vector<std::string> integrity_;                 // what the every-launch check found changed or stray (player reports it)

private:
	void Work();
	void Run();
	void SelfUpdate();
	bool NeedsInstall();
	void Install();
	void Uninstall();
	void RemoveOldVersions(const std::wstring& keep);

	HINSTANCE inst_;
	std::vector<std::wstring> args_;
	std::wstring url_;
	std::wstring setupHost_ = L"https://setup.rophix.lol";
	std::string version_;
	std::unique_ptr<Dialog> dialog_;
	int exit_ = 0;
	bool installed_ = false;
};

// WinMain body for every product
template <class T> int RunBootstrapper(HINSTANCE inst)
{
	int argc = 0;
	wchar_t** argv = CommandLineToArgvW(GetCommandLineW(), &argc);
	T b(inst, argc, argv);
	return b.Main();
}

} // namespace rbx
