#pragma once
#include "Util.h"

namespace rbx::patcher {

// rophix-client\patchkeys.py --launch, in C++. The 2021 client's .rdata/.data are VMProtect packed on disk, so:
// start it suspended, run it in ~1ms slices until it has unpacked, then (while suspended) swap
//   roblox.com -> rophix.lol (ascii + utf16; trust check, also checks the --play -j url at startup)
//   the embedded rbxsig2 PEM public keys -> ours (join script signatures)
//   "rbxcdn.com" -> rophix.lol (content provider image host)
// and let it go. Hit offsets are cached per exe (cacheFile) so later launches don't rescan.
struct Result { DWORD pid = 0; int patched = 0, total = 0; double seconds = 0; };

Result LaunchPatched(const fs::path& exe, const std::vector<std::wstring>& args, const std::string& publicKeyPem, const fs::path& cacheFile);

} // namespace rbx::patcher
