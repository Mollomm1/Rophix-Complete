#pragma once
#include <filesystem>
#include <string>

namespace sig {
	// thumbprint baked in at build time (cmake -DROPHIX_SIGNER=<sha1>), empty = unsigned build
	std::wstring Signer();
	// true when unsigned build, or the file has a valid authenticode signature from that exact cert
	bool Trusted(const std::filesystem::path& file);
	// any valid embedded authenticode signature (anticheat: dlls loaded into the client from outside windows)
	bool SignedByAnyone(const std::filesystem::path& file);
}
