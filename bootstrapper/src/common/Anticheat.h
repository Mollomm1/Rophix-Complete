#pragma once
#include "Util.h"

// Player launcher anticheat (server side: Roblox.Games AnticheatController). The launcher stays alive next to the client:
//   Begin      launch ticket -> signed launcher token + scan rules (games.rophix.lol/v1/anticheat/session). The token is
//              kept DPAPI-protected in the registry so start menu (-app) launches can still heartbeat.
//   Watch      until the client exits: debugger attached, dlls loaded from outside windows / the install folder that
//              aren't authenticode signed or are on the blocklist, known cheat tools running, large private
//              executable regions (manual mapped code). Each rule is kill (close the client, tell the player,
//              report) or report (just report) or off, the server decides. Heartbeats go out the whole time; with
//              the site flag on, windows players whose launcher stops heartbeating get kicked from their game.
// It all runs as the player on the player's machine, so it raises the bar rather than guarantees anything.
namespace rbx::anticheat {

struct Rules
{
	int heartbeatSeconds = 15, scanSeconds = 3, privateExecMinKb = 256;
	std::string unsignedModule = "kill", privateExec = "report", debugger = "kill";
	std::vector<std::wstring> blockedProcesses, blockedModules, allowedModules; // lowercase file names
};

struct Session
{
	std::string token; // empty: no server session (offline, never launched from the site); scans still run, nothing is reported
	long long userId = 0;
	Rules rules;
	std::string launcherVersion;
	std::string sessionId, nonce; // heartbeat chain: each heartbeat answers the last nonce, signed with ROPHIX_AC_SECRET
};

// no network (the version check already failed): local scans with the built-in rules, nothing reported
Session Offline(const std::string& launcherVersion);

// ticket empty: use the stored token from the last site launch
Session Begin(const std::wstring& regKey, const std::wstring& ticket, const std::string& launcherVersion);

// something the launcher found before the client ran (install files changed, stray dlls next to the exe)
void Report(const Session& s, std::string_view kind, std::string_view detail, std::string_view action);

// blocks until the client exits (or is closed for a detection). Call off the UI thread.
void Watch(const Session& s, DWORD pid, const fs::path& installDir);

} // namespace rbx::anticheat
