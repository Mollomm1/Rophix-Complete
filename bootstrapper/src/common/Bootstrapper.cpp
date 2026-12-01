#include "Signature.h"
#include "Bootstrapper.h"
#include "Http.h"
#include "Zip.h"
#include <objbase.h>
#include <set>
#include <sstream>
#include <thread>

namespace rbx {

namespace {
// the updated bootstrapper took over, this one just exits
struct Restarted {};

struct Package
{
	std::string name, md5;
	uint64_t zipSize = 0, rawSize = 0;
};

// 2016 rbxPkgManifest: "v0", then name / md5 / zip size / unpacked size per package
std::vector<Package> ParsePkgManifest(const std::string& text)
{
	std::istringstream in(text);
	std::string line;
	std::vector<std::string> lines;
	while (std::getline(in, line)) { line = Trim(line); if (!line.empty()) lines.push_back(line); }
	if (lines.empty() || lines[0] != "v0") throw Error("Unknown package manifest format.");
	std::vector<Package> out;
	for (size_t i = 1; i + 3 < lines.size(); i += 4)
	{
		Package p{ lines[i], lines[i + 1], std::stoull(lines[i + 2]), std::stoull(lines[i + 3]) };
		if (p.name.find_first_of("/\\:") != std::string::npos || p.md5.size() != 32) throw Error("Bad package manifest entry.");
		out.push_back(p);
	}
	if (out.empty()) throw Error("The package manifest is empty.");
	return out;
}
}

Bootstrapper::Bootstrapper(HINSTANCE inst, int argc, wchar_t** argv) : inst_(inst)
{
	for (int i = 1; i < argc; i++)
	{
		std::wstring a = argv[i];
		args_.push_back(a);
		auto colon = a.find(L':');
		if (url_.empty() && a.size() > 2 && a[0] != L'-' && colon != std::wstring::npos && colon > 1 && Lower(a).starts_with(L"rophix-")) url_ = a;
	}
	if (auto host = Option(L"host")) setupHost_ = *host; // -host https://setup.example for testing
	while (!setupHost_.empty() && setupHost_.back() == L'/') setupHost_.pop_back();
	quiet_ = Flag(L"quiet");
}

bool Bootstrapper::Flag(std::wstring_view name) const
{
	for (auto& a : args_)
		if ((a.starts_with(L'-') || a.starts_with(L'/')) && Lower(a.substr(a.find_first_not_of(L"-/"))) == Lower(std::wstring(name))) return true;
	return false;
}

std::optional<std::wstring> Bootstrapper::Option(std::wstring_view name) const
{
	for (size_t i = 0; i + 1 < args_.size(); i++)
	{
		auto& a = args_[i];
		if ((a.starts_with(L'-') || a.starts_with(L'/')) && Lower(a.substr(a.find_first_not_of(L"-/"))) == Lower(std::wstring(name))) return args_[i + 1];
	}
	return std::nullopt;
}

std::optional<fs::path> Bootstrapper::InstalledDir() const
{
	auto v = RegGet(HKEY_CURRENT_USER, RegKey(), L"version");
	if (!v || v->empty()) return std::nullopt;
	auto d = InstallRoot() / *v;
	std::error_code ec;
	return fs::exists(d / AppExe(), ec) ? std::optional(d) : std::nullopt;
}

int Bootstrapper::Main()
{
	CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED);
	LogOpen(Id());
	Log("{} {}", Narrow(SelfPath().wstring()), Narrow(JoinArgs(args_)));
	if (quiet_)
	{
		Work();
		return exit_;
	}
	dialog_ = std::make_unique<Dialog>(inst_, HasLaunchButton());
	dialog_->Show();
	std::thread worker([this] {
		Work();
		dialog_->Close();
	});
	dialog_->Run();
	worker.join();
	return exit_;
}

void Bootstrapper::Work()
{
	CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED);
	try
	{
		Run();
	}
	catch (Restarted&)
	{
		Log("handed over to the updated bootstrapper");
	}
	catch (Cancelled&)
	{
		Log("cancelled");
		exit_ = 1;
	}
	catch (std::exception& e)
	{
		Log("error: {}", e.what());
		exit_ = 2;
		if (dialog_) dialog_->Error(e.what());
		else
		{
			// console (rcc -quiet, attached to the parent console): print it
			HANDLE con = CreateFileW(L"CONOUT$", GENERIC_WRITE, FILE_SHARE_WRITE, nullptr, OPEN_EXISTING, 0, nullptr);
			if (con != INVALID_HANDLE_VALUE)
			{
				DWORD w;
				auto s = std::string("\nerror: ") + e.what() + "\n";
				WriteFile(con, s.data(), (DWORD)s.size(), &w, nullptr);
				CloseHandle(con);
			}
		}
	}
	CoUninitialize();
}

void Bootstrapper::Run()
{
	if (Flag(L"uninstall")) { Uninstall(); return; }

	Message("Connecting to Rophix...");
	if (dialog_) dialog_->SetMarquee(true);
	try
	{
		version_ = http::GetString(setupHost_ + L"/" + VersionFile());
	}
	catch (Error& e)
	{
		// offline: start what's installed rather than nothing (2016 asked first, there's nothing to decide here)
		auto dir = InstalledDir();
		if (!dir || !WantsLaunch()) throw;
		Log("version check failed ({}), starting the installed copy", e.what());
		version_ = Narrow(dir->filename().wstring());
		Message("Starting " + FriendlyName() + "...");
		Launch(*dir);
		return;
	}
	if (!version_.starts_with("version-") || version_.find_first_of("/\\: ") != std::string::npos) throw Error("The server sent a bad version: " + version_);
	Log("current {} {}", Narrow(VersionFile()), version_);

	SelfUpdate();
	BeforeChecks();
	if (NeedsInstall()) Install();
	Log("up to date, launch {}", WantsLaunch());

	if (WantsLaunch())
	{
		Message("Starting " + FriendlyName() + "...");
		Launch(CurrentDir());
	}
	else if (dialog_)
	{
		if (dialog_->Success() == Dialog::Finish::Launch) Launch(CurrentDir());
	}
}

// 2016 checkBootstrapperVersion: if the published bootstrapper differs from this exe, fetch it and hand over
void Bootstrapper::SelfUpdate()
{
	if (Flag(L"updated") || Flag(L"noselfupdate")) return;
	auto stem = fs::path(BootstrapperName()).stem().wstring();
	auto r = http::Get(setupHost_ + L"/" + Widen(version_) + L"-" + stem + L".md5");
	if (r.status != 200) { Log("no published bootstrapper for {}, not self updating", version_); return; }
	auto want = Lower(Trim(r.body));
	auto have = Md5File(SelfPath());
	if (want == have) return;
	Log("bootstrapper {} != published {}, updating", have, want);
	Message("Getting the latest Rophix...");
	auto tmp = TempFile(L".exe");
	http::Download(setupHost_ + L"/" + Widen(version_) + L"-" + BootstrapperName(), tmp);
	if (Md5File(tmp) != want) throw Error("The downloaded bootstrapper is damaged, please try again.");
	if (!sig::Trusted(tmp)) { fs::remove(tmp); throw Error("The downloaded bootstrapper is not signed by ROPHIX, not running it."); }
	auto args = args_;
	args.push_back(L"-updated");
	auto pi = Spawn(tmp, args, {});
	CloseHandle(pi.hThread);
	CloseHandle(pi.hProcess);
	throw Restarted{};
}

bool Bootstrapper::NeedsInstall()
{
	auto installed = RegGet(HKEY_CURRENT_USER, RegKey(), L"version");
	std::error_code ec;
	if (!installed || Narrow(*installed) != version_ || !fs::exists(CurrentDir() / AppExe(), ec))
	{
		Log("installed {} wants {}", installed ? Narrow(*installed) : "nothing", version_);
		return true;
	}
	const bool forced = Flag(L"check");
	if (!forced && !VerifyEveryLaunch()) return false;
	// 2016 "Performing file check...": every file's md5 against rbxManifest (player: on every launch, the anticheat's first step)
	Message(forced ? "Performing file check..." : "Checking " + FriendlyName() + "...");
	std::string manifest;
	try { manifest = http::GetString(setupHost_ + L"/" + Widen(version_) + L"-rbxManifest.txt"); }
	catch (Error& e)
	{
		if (forced) throw;
		Log("no file manifest ({}), skipping the launch file check", e.what());
		return false;
	}
	std::istringstream in(manifest);
	std::string file, md5;
	std::set<std::wstring> top; // files the package puts next to the exe
	while (std::getline(in, file) && std::getline(in, md5))
	{
		CheckCancel();
		file = Trim(file); md5 = Trim(md5);
		if (file.empty()) continue;
		if (file.find_first_of("/\\") == std::string::npos) top.insert(Lower(Widen(file)));
		if (Md5File(CurrentDir() / Widen(file)) != md5)
		{
			Log("{} is damaged or missing, reinstalling", file);
			integrity_.push_back(file + " was changed or missing (reinstalled)");
			return true;
		}
	}
	if (!forced)
	{
		// dlls dropped next to the exe load into the client before anything else (dxgi.dll / version.dll proxies)
		ec.clear();
		std::vector<fs::path> stray;
		for (auto& e : fs::directory_iterator(CurrentDir(), ec))
			if (e.is_regular_file(ec) && Lower(e.path().extension().wstring()) == L".dll" && !top.contains(Lower(e.path().filename().wstring())))
				stray.push_back(e.path());
		for (auto& p : stray)
		{
			auto name = Narrow(p.filename().wstring());
			Log("removing {} from the install folder, not part of {}", name, version_);
			integrity_.push_back(name + " was in the install folder (removed)");
			fs::remove(p, ec);
			if (ec) throw Error("Rophix can't start while " + name + " is in its folder. Delete it and press Play again.");
		}
	}
	Log("file check passed");
	return false;
}

void Bootstrapper::Install()
{
	// one installer per product at a time (two protocol clicks in a row)
	HANDLE mutex = CreateMutexW(nullptr, FALSE, (L"Local\\" + channel::Id(L"RophixBootstrapper") + Id()).c_str()); // prod and a channel build run side by side
	struct Release { HANDLE m; bool owned = false; ~Release() { if (owned) ReleaseMutex(m); CloseHandle(m); } } lock{ mutex };
	for (bool first = true;; first = false)
	{
		DWORD r = WaitForSingleObject(mutex, 100);
		if (r == WAIT_OBJECT_0 || r == WAIT_ABANDONED) { lock.owned = true; break; }
		if (first) Message("Please wait...");
		CheckCancel();
	}
	if (!NeedsInstall()) return; // the other one just did it

	const auto root = InstallRoot();
	const auto ver = Widen(version_);
	auto pkgs = ParsePkgManifest(http::GetString(setupHost_ + L"/" + ver + L"-rbxPkgManifest.txt"));
	uint64_t zipTotal = 0, rawTotal = 0;
	for (auto& p : pkgs) { zipTotal += p.zipSize; rawTotal += p.rawSize; }
	Log("{} packages, {} bytes download, {} bytes installed", pkgs.size(), zipTotal, rawTotal);

	std::error_code ec;
	auto downloads = root / L"Downloads";
	auto partial = root / (ver + L".partial");
	fs::create_directories(downloads, ec);
	if (!RemoveTree(partial)) throw Error("Can't clear " + Narrow(partial.wstring()) + ".");
	fs::create_directories(partial, ec);
	auto space = fs::space(root, ec);
	if (!ec && space.available < zipTotal + rawTotal) throw Error(std::format("Not enough disk space to install {} ({} MB needed).", FriendlyName(), (zipTotal + rawTotal) >> 20));

	// download (80% of the bar), each zip verified against the manifest md5; a finished zip from an interrupted run is kept
	uint64_t done = 0;
	auto weightTotal = zipTotal + rawTotal / 4;
	for (auto& p : pkgs)
	{
		Message("Downloading " + FriendlyName() + "...");
		auto zip = downloads / (ver + L"-" + Widen(p.name));
		if (fs::exists(zip, ec) && Md5File(zip) == p.md5) { done += p.zipSize; continue; }
		for (int attempt = 0;; attempt++)
		{
			auto base = done;
			http::Download(setupHost_ + L"/" + ver + L"-" + Widen(p.name), zip, [&](uint64_t got, uint64_t) {
				if (dialog_) dialog_->SetProgress(base + got, weightTotal);
			});
			if (Md5File(zip) == p.md5) break;
			Log("{} md5 mismatch (try {})", p.name, attempt + 1);
			fs::remove(zip, ec);
			if (attempt == 1) throw Error("The download of " + p.name + " is damaged, please try again.");
		}
		done += p.zipSize;
	}
	// unpack (the rest of the bar)
	Message("Installing " + FriendlyName() + "...");
	uint64_t unpacked = 0;
	for (auto& p : pkgs)
	{
		auto zip = downloads / (ver + L"-" + Widen(p.name));
		auto base = unpacked;
		zip::Extract(zip, partial, [&](uint64_t got, uint64_t) {
			if (dialog_) dialog_->SetProgress(zipTotal + (base + got) / 4, weightTotal);
		});
		unpacked += p.rawSize;
		fs::remove(zip, ec);
	}
	fs::remove(downloads, ec); // only if empty
	if (!sig::Trusted(partial / AppExe())) throw Error("The downloaded " + FriendlyName() + " is not signed by ROPHIX, not installing it.");
	if (sig::Signer().empty()) Log("unsigned build: downloads checked by md5 only");

	// the installed copy of this bootstrapper is what the protocol and shortcuts run
	fs::copy_file(SelfPath(), partial / BootstrapperName(), fs::copy_options::overwrite_existing, ec);
	if (ec) throw Error("Can't copy the bootstrapper: " + ec.message());

	auto final = root / ver;
	if (fs::exists(final, ec) && !RemoveTree(final)) throw Error("Can't replace " + Narrow(final.wstring()) + ". Close " + FriendlyName() + " and try again.");
	fs::rename(partial, final, ec);
	if (ec) throw Error("Can't finish installing " + FriendlyName() + ": " + ec.message());

	auto previous = RegGet(HKEY_CURRENT_USER, RegKey(), L"version");
	RegSet(HKEY_CURRENT_USER, RegKey(), L"version", ver);
	RegSet(HKEY_CURRENT_USER, RegKey(), L"path", final.wstring());
	RegSet(HKEY_CURRENT_USER, RegKey(), L"host", setupHost_);
	installed_ = true;
	Log("installed {} to {}", version_, Narrow(final.wstring()));

	Message("Configuring " + FriendlyName() + "...");
	if (dialog_) dialog_->SetMarquee(true);
	Configure(final);
	RemoveOldVersions(ver);
}

// earlier versions of this product (registry keeps the list), leftovers retried next time
void Bootstrapper::RemoveOldVersions(const std::wstring& keep)
{
	auto list = RegGet(HKEY_CURRENT_USER, RegKey(), L"previous").value_or(L"");
	std::wstring left;
	std::wistringstream in(list + L";" + keep);
	std::wstring v;
	std::vector<std::wstring> all;
	while (std::getline(in, v, L';')) if (!v.empty() && std::ranges::find(all, v) == all.end()) all.push_back(v);
	for (auto& old : all)
	{
		if (old == keep) continue;
		std::error_code ec;
		auto d = InstallRoot() / old;
		if (fs::exists(d, ec) && !RemoveTree(d)) left += old + L";";
		else Log("removed old {}", Narrow(old));
	}
	RegSet(HKEY_CURRENT_USER, RegKey(), L"previous", left + keep);
}

void Bootstrapper::Uninstall()
{
	// can't delete the folder we're running from: continue from a temp copy
	auto self = SelfPath();
	auto rel = fs::relative(self, InstallRoot());
	if (!rel.empty() && *rel.begin() != L"..")
	{
		auto tmp = TempFile(L".exe");
		fs::copy_file(self, tmp);
		auto pi = Spawn(tmp, args_, {});
		CloseHandle(pi.hThread);
		CloseHandle(pi.hProcess);
		throw Restarted{};
	}
	Message("Uninstalling " + FriendlyName() + "...");
	if (dialog_) dialog_->SetMarquee(true);
	Unconfigure();
	auto list = RegGet(HKEY_CURRENT_USER, RegKey(), L"previous").value_or(L"");
	if (auto v = RegGet(HKEY_CURRENT_USER, RegKey(), L"version")) list += L";" + *v;
	std::wistringstream in(list);
	std::wstring v;
	while (std::getline(in, v, L';')) if (!v.empty()) RemoveTree(InstallRoot() / v);
	RegDeleteTree(HKEY_CURRENT_USER, RegKey());
	Log("uninstalled");
	if (dialog_) dialog_->Error(FriendlyName() + " has been uninstalled.", true);
}

} // namespace rbx
