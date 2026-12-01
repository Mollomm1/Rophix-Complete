#pragma once
#include "Util.h"

namespace rbx::shell {

enum class Folder { Desktop, StartMenu };
fs::path ShortcutPath(Folder where, std::wstring_view name); // ...\name.lnk (start menu: inside a "Rophix" folder)
void CreateShortcut(const fs::path& lnk, const fs::path& target, const std::wstring& args, const std::wstring& description);
void RemoveShortcut(const fs::path& lnk);

// HKCU\Software\Classes\<scheme>, command gets the url as "%1"
void RegisterProtocol(const std::wstring& scheme, const std::wstring& friendly, const fs::path& exe, const fs::path& icon);
void UnregisterProtocol(const std::wstring& scheme);

// .ext -> progId -> command, per user
void RegisterFileType(const std::wstring& ext, const std::wstring& progId, const std::wstring& friendly, const fs::path& exe,
	const std::wstring& args, const fs::path& icon);
void UnregisterFileType(const std::wstring& ext, const std::wstring& progId);

// Apps & features entry
void RegisterUninstall(const std::wstring& key, const std::wstring& displayName, const fs::path& exe, const fs::path& installDir,
	const std::string& version, uint64_t sizeBytes);
void UnregisterUninstall(const std::wstring& key);

void NotifyAssocChanged();

} // namespace rbx::shell
