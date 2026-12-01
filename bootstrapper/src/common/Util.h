#pragma once
// small helpers shared by the three bootstrappers: strings, logging, errors, paths, md5, registry, processes
#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <windows.h>
#include <atomic>
#include <cstdint>
#include <filesystem>
#include <format>
#include <functional>
#include <optional>
#include <stdexcept>
#include <string>
#include <string_view>
#include <vector>

namespace rbx {

namespace fs = std::filesystem;

std::wstring Widen(std::string_view s);
std::string Narrow(std::wstring_view s);
std::string Lower(std::string s);
std::wstring Lower(std::wstring s);
std::string Trim(std::string s);

// error shown to the user as is
struct Error : std::runtime_error { using std::runtime_error::runtime_error; };
// user pressed cancel / closed the window
struct Cancelled : std::exception { const char* what() const noexcept override { return "cancelled"; } };

// shared cancel flag, checked by downloads and extraction
inline std::atomic<bool> g_cancel{ false };
inline void CheckCancel() { if (g_cancel) throw Cancelled(); }

// one log file per run under %LocalAppData%\Rophix\Logs
void LogOpen(std::wstring_view product);
void LogLine(std::string_view line);
template <class... A> void Log(std::format_string<A...> f, A&&... a) { LogLine(std::format(f, std::forward<A>(a)...)); }

fs::path LocalAppData();
fs::path RophixRoot();     // %LocalAppData%\Rophix (a channel build: Rophix - <channel>)
fs::path VersionsDir();    // %LocalAppData%\Rophix\Versions
fs::path SelfPath();
fs::path TempFile(std::wstring_view ext);

std::string Md5File(const fs::path& p);
std::string Md5(const void* data, size_t len);

// registry, HKCU unless said otherwise
std::optional<std::wstring> RegGet(HKEY root, const std::wstring& key, const std::wstring& name);
void RegSet(HKEY root, const std::wstring& key, const std::wstring& name, const std::wstring& value);
void RegSetDword(HKEY root, const std::wstring& key, const std::wstring& name, DWORD value);
void RegDeleteTree(HKEY root, const std::wstring& key);

// command line quoting (CommandLineToArgvW rules)
std::wstring Quote(std::wstring_view arg);
std::wstring JoinArgs(const std::vector<std::wstring>& args);

// starts exe (suspended if asked), throws on failure; caller owns the handles
PROCESS_INFORMATION Spawn(const fs::path& exe, const std::vector<std::wstring>& args, const fs::path& cwd, bool suspended = false);

// "%XX" decoding for protocol url values
std::wstring UrlDecode(std::wstring_view s);

// rophix-player:1+launchmode:play+gameinfo:..+placelauncherurl:<enc>  ->  {launchmode: play, ...}
// (roblox style: drop the scheme, split on +, each token key:value split on the first ':', keys lowercased, values decoded)
std::vector<std::pair<std::wstring, std::wstring>> ParseProtocolUrl(std::wstring_view url);
std::wstring UrlValue(const std::vector<std::pair<std::wstring, std::wstring>>& kv, std::wstring_view key);

// deletes a folder, retries a few times (files still mapped by a closing process), false if it couldn't
bool RemoveTree(const fs::path& p);

} // namespace rbx
