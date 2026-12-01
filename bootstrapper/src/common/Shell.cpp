#include "Shell.h"
#include "Channel.h"
#include <shlobj.h>
#include <shobjidl.h>
#include <wrl/client.h>

namespace rbx::shell {

using Microsoft::WRL::ComPtr;

fs::path ShortcutPath(Folder where, std::wstring_view name)
{
	PWSTR p = nullptr;
	if (FAILED(SHGetKnownFolderPath(where == Folder::Desktop ? FOLDERID_Desktop : FOLDERID_Programs, 0, nullptr, &p))) throw Error("Can't find the shortcut folder.");
	fs::path dir = p;
	CoTaskMemFree(p);
	if (where == Folder::StartMenu) dir /= channel::Folder();
	return dir / (std::wstring(name) + L".lnk");
}

void CreateShortcut(const fs::path& lnk, const fs::path& target, const std::wstring& args, const std::wstring& description)
{
	std::error_code ec;
	fs::create_directories(lnk.parent_path(), ec);
	ComPtr<IShellLinkW> link;
	if (FAILED(CoCreateInstance(CLSID_ShellLink, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&link)))) { Log("shell link unavailable"); return; }
	link->SetPath(target.c_str());
	link->SetArguments(args.c_str());
	link->SetWorkingDirectory(target.parent_path().c_str());
	link->SetDescription(description.c_str());
	link->SetIconLocation(target.c_str(), 0);
	ComPtr<IPersistFile> file;
	if (SUCCEEDED(link.As(&file)) && SUCCEEDED(file->Save(lnk.c_str(), TRUE))) Log("shortcut {}", Narrow(lnk.wstring()));
	else Log("couldn't save shortcut {}", Narrow(lnk.wstring()));
}

void RemoveShortcut(const fs::path& lnk)
{
	std::error_code ec;
	fs::remove(lnk, ec);
	if (fs::is_empty(lnk.parent_path(), ec) && lnk.parent_path().filename() == channel::Folder()) fs::remove(lnk.parent_path(), ec);
}

void RegisterProtocol(const std::wstring& scheme, const std::wstring& friendly, const fs::path& exe, const fs::path& icon)
{
	auto key = L"Software\\Classes\\" + scheme;
	RegSet(HKEY_CURRENT_USER, key, L"", L"URL: " + friendly + L" Protocol");
	RegSet(HKEY_CURRENT_USER, key, L"URL Protocol", L"");
	RegSet(HKEY_CURRENT_USER, key + L"\\DefaultIcon", L"", Quote(icon.wstring()));
	RegSet(HKEY_CURRENT_USER, key + L"\\shell\\open\\command", L"", Quote(exe.wstring()) + L" \"%1\"");
	Log("protocol {} -> {}", Narrow(scheme), Narrow(exe.wstring()));
}

void UnregisterProtocol(const std::wstring& scheme) { RegDeleteTree(HKEY_CURRENT_USER, L"Software\\Classes\\" + scheme); }

void RegisterFileType(const std::wstring& ext, const std::wstring& progId, const std::wstring& friendly, const fs::path& exe,
	const std::wstring& args, const fs::path& icon)
{
	RegSet(HKEY_CURRENT_USER, L"Software\\Classes\\" + ext, L"", progId);
	auto key = L"Software\\Classes\\" + progId;
	RegSet(HKEY_CURRENT_USER, key, L"", friendly);
	RegSet(HKEY_CURRENT_USER, key + L"\\DefaultIcon", L"", Quote(icon.wstring()) + L",0");
	RegSet(HKEY_CURRENT_USER, key + L"\\shell\\open\\command", L"", Quote(exe.wstring()) + L" " + args);
}

void UnregisterFileType(const std::wstring& ext, const std::wstring& progId)
{
	if (RegGet(HKEY_CURRENT_USER, L"Software\\Classes\\" + ext, L"") == progId) RegDeleteTree(HKEY_CURRENT_USER, L"Software\\Classes\\" + ext);
	RegDeleteTree(HKEY_CURRENT_USER, L"Software\\Classes\\" + progId);
}

void RegisterUninstall(const std::wstring& key, const std::wstring& displayName, const fs::path& exe, const fs::path& installDir,
	const std::string& version, uint64_t sizeBytes)
{
	auto k = L"Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\" + key;
	RegSet(HKEY_CURRENT_USER, k, L"DisplayName", displayName);
	RegSet(HKEY_CURRENT_USER, k, L"DisplayIcon", exe.wstring());
	RegSet(HKEY_CURRENT_USER, k, L"DisplayVersion", Widen(version));
	RegSet(HKEY_CURRENT_USER, k, L"Publisher", L"Rophix");
	RegSet(HKEY_CURRENT_USER, k, L"InstallLocation", installDir.wstring());
	RegSet(HKEY_CURRENT_USER, k, L"UninstallString", Quote(exe.wstring()) + L" -uninstall");
	RegSet(HKEY_CURRENT_USER, k, L"URLInfoAbout", L"https://www.rophix.lol");
	RegSetDword(HKEY_CURRENT_USER, k, L"NoModify", 1);
	RegSetDword(HKEY_CURRENT_USER, k, L"NoRepair", 1);
	RegSetDword(HKEY_CURRENT_USER, k, L"EstimatedSize", DWORD(sizeBytes / 1024));
}

void UnregisterUninstall(const std::wstring& key) { RegDeleteTree(HKEY_CURRENT_USER, L"Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\" + key); }

void NotifyAssocChanged() { SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, nullptr, nullptr); }

} // namespace rbx::shell
