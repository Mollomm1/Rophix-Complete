#include "Zip.h"
#include "unzip.h"
#include "iowin32.h"

namespace rbx::zip {

namespace {

// rejects absolute paths, drive letters and .. so a zip can't write outside the install folder
std::optional<fs::path> SafeRelative(std::string name)
{
	for (auto& c : name) if (c == '\\') c = '/';
	if (name.empty() || name[0] == '/' || name.find(':') != std::string::npos) return std::nullopt;
	fs::path p = fs::path(Widen(name)).lexically_normal();
	for (auto& part : p) if (part == L"..") return std::nullopt;
	return p;
}

}

void Extract(const fs::path& zipFile, const fs::path& dest, const std::function<void(uint64_t, uint64_t)>& progress)
{
	zlib_filefunc64_def io;
	fill_win32_filefunc64W(&io);
	unzFile z = unzOpen2_64(zipFile.c_str(), &io);
	if (!z) throw Error("The downloaded file " + Narrow(zipFile.filename().wstring()) + " is damaged.");
	struct Closer { unzFile z; ~Closer() { unzClose(z); } } closer{ z };

	// total unpacked size for the progress bar
	uint64_t total = 0, done = 0;
	for (int rc = unzGoToFirstFile(z); rc == UNZ_OK; rc = unzGoToNextFile(z))
	{
		unz_file_info64 info;
		if (unzGetCurrentFileInfo64(z, &info, nullptr, 0, nullptr, 0, nullptr, 0) == UNZ_OK) total += info.uncompressed_size;
	}

	std::vector<char> buf(1 << 18);
	for (int rc = unzGoToFirstFile(z); rc == UNZ_OK; rc = unzGoToNextFile(z))
	{
		CheckCancel();
		unz_file_info64 info;
		char name[1024];
		if (unzGetCurrentFileInfo64(z, &info, name, sizeof(name), nullptr, 0, nullptr, 0) != UNZ_OK) throw Error("Bad zip entry.");
		auto rel = SafeRelative(name);
		if (!rel) throw Error(std::string("Refusing zip entry with an unsafe path: ") + name);
		auto out = dest / *rel;
		std::error_code ec;
		std::string sname = name;
		if (!sname.empty() && (sname.back() == '/' || sname.back() == '\\')) { fs::create_directories(out, ec); continue; }
		fs::create_directories(out.parent_path(), ec);
		if (unzOpenCurrentFile(z) != UNZ_OK) throw Error("Can't read " + sname + " from the download.");
		HANDLE f = CreateFileW(out.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
		if (f == INVALID_HANDLE_VALUE)
		{
			unzCloseCurrentFile(z);
			throw Error(std::format("Can't write {} (error {}). Is Rophix still running?", Narrow(out.wstring()), GetLastError()));
		}
		for (;;)
		{
			int n = unzReadCurrentFile(z, buf.data(), (unsigned)buf.size());
			if (n < 0) { CloseHandle(f); unzCloseCurrentFile(z); throw Error("The download of " + sname + " is damaged."); }
			if (n == 0) break;
			DWORD w = 0;
			if (!WriteFile(f, buf.data(), (DWORD)n, &w, nullptr) || w != (DWORD)n) { CloseHandle(f); unzCloseCurrentFile(z); throw Error("Not enough disk space to install Rophix."); }
			done += (uint64_t)n;
			if (progress) progress(done, total);
		}
		CloseHandle(f);
		if (unzCloseCurrentFile(z) == UNZ_CRCERROR) throw Error("The download of " + sname + " is damaged (crc).");
	}
}

} // namespace rbx::zip
