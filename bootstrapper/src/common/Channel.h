#pragma once
#include "Util.h"

// Release channel of this build: empty for prod, or a name from -DROPHIX_CHANNEL=<name> (deploy\instance.py bootstrapper
// passes the instance, e.g. staging). A channel build installs next to prod on the same Windows account without touching
// it: its own %LocalAppData% folder, registry key, protocols (rophix-player-<name>:, which that instance's site fires),
// shortcuts and uninstall entries ("Rophix Player - <name>"), no .rbxl associations, and no anticheat.
// The domain isn't here: it's in the source, which `rophix.py set-domain` rewrites for the instance.
namespace rbx::channel {

inline std::string Name()
{
#ifdef ROPHIX_CHANNEL
	return ROPHIX_CHANNEL;
#else
	return "";
#endif
}

inline bool On() { return !Name().empty(); }

// display names: "Rophix Player" -> "Rophix Player - staging"
inline std::wstring Title(std::wstring_view base) { return std::wstring(base) + (On() ? L" - " + Widen(Name()) : L""); }

// protocols, uninstall keys, mutexes: "rophix-player" -> "rophix-player-staging"
inline std::wstring Id(std::wstring_view base) { return std::wstring(base) + (On() ? L"-" + Widen(Name()) : L""); }

// %LocalAppData%\<Folder>, HKCU\Software\<Folder>, the start menu folder: "Rophix" / "Rophix - staging"
inline std::wstring Folder() { return Title(L"Rophix"); }

} // namespace rbx::channel
