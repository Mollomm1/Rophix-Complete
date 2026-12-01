#include "Http.h"
#include <winhttp.h>
#include <chrono>
#include <thread>

#pragma comment(lib, "winhttp.lib")

namespace rbx::http {

namespace {

struct Handle
{
	HINTERNET h = nullptr;
	Handle() = default;
	explicit Handle(HINTERNET x) : h(x) {}
	Handle(Handle&& o) noexcept : h(o.h) { o.h = nullptr; }
	Handle& operator=(Handle&& o) noexcept { std::swap(h, o.h); return *this; }
	~Handle() { if (h) WinHttpCloseHandle(h); }
	operator HINTERNET() const { return h; }
};

HINTERNET Session()
{
	static HINTERNET s = [] {
		HINTERNET h = WinHttpOpen(L"RophixBootstrapper/2.0", WINHTTP_ACCESS_TYPE_AUTOMATIC_PROXY, WINHTTP_NO_PROXY_NAME, WINHTTP_NO_PROXY_BYPASS, 0);
		if (!h) h = WinHttpOpen(L"RophixBootstrapper/2.0", WINHTTP_ACCESS_TYPE_DEFAULT_PROXY, WINHTTP_NO_PROXY_NAME, WINHTTP_NO_PROXY_BYPASS, 0);
		DWORD proto = WINHTTP_FLAG_SECURE_PROTOCOL_TLS1_2 | WINHTTP_FLAG_SECURE_PROTOCOL_TLS1_3;
		WinHttpSetOption(h, WINHTTP_OPTION_SECURE_PROTOCOLS, &proto, sizeof(proto));
		DWORD decomp = WINHTTP_DECOMPRESSION_FLAG_ALL;
		WinHttpSetOption(h, WINHTTP_OPTION_DECOMPRESSION, &decomp, sizeof(decomp));
		WinHttpSetTimeouts(h, 15000, 15000, 30000, 60000);
		return h;
	}();
	if (!s) throw Error("Couldn't start the network stack.");
	return s;
}

struct Request
{
	Handle connect, request;
	int status = 0;
	uint64_t length = 0; // content-length, 0 if unknown
};

// opens and sends a request (GET unless a method is given), reads the status. false = network error (retryable)
bool Open(Request& r, const std::wstring& url, const std::vector<std::pair<std::wstring, std::wstring>>& headers, DWORD& err,
	const wchar_t* method = L"GET", const std::string* body = nullptr)
{
	URL_COMPONENTS u{ sizeof(u) };
	wchar_t host[256]{}, path[4096]{};
	u.lpszHostName = host; u.dwHostNameLength = 256;
	u.lpszUrlPath = path; u.dwUrlPathLength = 4096;
	wchar_t extra[4096]{};
	u.lpszExtraInfo = extra; u.dwExtraInfoLength = 4096;
	if (!WinHttpCrackUrl(url.c_str(), 0, 0, &u)) throw Error("Bad url: " + Narrow(url));
	r.connect = Handle(WinHttpConnect(Session(), host, u.nPort, 0));
	if (!r.connect) { err = GetLastError(); return false; }
	std::wstring target = std::wstring(path) + extra;
	r.request = Handle(WinHttpOpenRequest(r.connect, method, target.c_str(), nullptr, WINHTTP_NO_REFERER, WINHTTP_DEFAULT_ACCEPT_TYPES,
		u.nScheme == INTERNET_SCHEME_HTTPS ? WINHTTP_FLAG_SECURE : 0));
	if (!r.request) { err = GetLastError(); return false; }
	std::wstring hdr;
	for (auto& [k, v] : headers) hdr += k + L": " + v + L"\r\n";
	LPVOID data = body ? (LPVOID)body->data() : WINHTTP_NO_REQUEST_DATA;
	DWORD dataLen = body ? (DWORD)body->size() : 0;
	if (!WinHttpSendRequest(r.request, hdr.empty() ? WINHTTP_NO_ADDITIONAL_HEADERS : hdr.c_str(), (DWORD)-1L, data, dataLen, dataLen, 0) ||
		!WinHttpReceiveResponse(r.request, nullptr))
	{
		err = GetLastError();
		return false;
	}
	DWORD status = 0, size = sizeof(status);
	WinHttpQueryHeaders(r.request, WINHTTP_QUERY_STATUS_CODE | WINHTTP_QUERY_FLAG_NUMBER, nullptr, &status, &size, nullptr);
	r.status = (int)status;
	wchar_t len[32]{};
	size = sizeof(len);
	if (WinHttpQueryHeaders(r.request, WINHTTP_QUERY_CONTENT_LENGTH, nullptr, len, &size, nullptr)) r.length = _wcstoui64(len, nullptr, 10);
	return true;
}

std::string Describe(DWORD err)
{
	switch (err)
	{
	case ERROR_WINHTTP_NAME_NOT_RESOLVED: return "the server name couldn't be resolved";
	case ERROR_WINHTTP_CANNOT_CONNECT: return "couldn't connect to the server";
	case ERROR_WINHTTP_TIMEOUT: return "the connection timed out";
	case ERROR_WINHTTP_SECURE_FAILURE: return "the server's certificate isn't trusted";
	default: return std::format("network error {}", err);
	}
}

template <class F> auto WithRetry(const std::wstring& url, F&& attempt)
{
	DWORD err = 0;
	for (int i = 0; i < 4; i++)
	{
		CheckCancel();
		if (auto r = attempt(err)) return *r;
		Log("{} failed: {} (try {})", Narrow(url), Describe(err), i + 1);
		if (err == ERROR_WINHTTP_SECURE_FAILURE) break; // retrying won't fix a bad certificate
		std::this_thread::sleep_for(std::chrono::milliseconds(500 << i));
	}
	throw Error("Cannot connect to Rophix: " + Describe(err) + ".");
}

Response Send(const std::wstring& url, const std::vector<std::pair<std::wstring, std::wstring>>& headers, const wchar_t* method, const std::string* body)
{
	return WithRetry(url, [&](DWORD& err) -> std::optional<Response> {
		Request r;
		if (!Open(r, url, headers, err, method, body)) return std::nullopt;
		Response out{ r.status };
		char buf[16384];
		DWORD n = 0;
		for (;;)
		{
			if (!WinHttpReadData(r.request, buf, sizeof(buf), &n)) { err = GetLastError(); return std::nullopt; }
			if (!n) break;
			out.body.append(buf, n);
		}
		return out;
	});
}

} // namespace

Response Get(const std::wstring& url, const std::vector<std::pair<std::wstring, std::wstring>>& headers)
{
	return Send(url, headers, L"GET", nullptr);
}

Response PostJson(const std::wstring& url, const std::string& json)
{
	return Send(url, { { L"Content-Type", L"application/json" } }, L"POST", &json);
}

std::string GetString(const std::wstring& url)
{
	auto r = Get(url);
	if (r.status != 200) throw Error(std::format("The server answered {} for {}.", r.status, Narrow(url)));
	return Trim(r.body);
}

void Download(const std::wstring& url, const fs::path& to, const Progress& progress)
{
	auto part = fs::path(to).concat(L".part");
	std::error_code ec;
	fs::remove(part, ec);
	uint64_t have = 0;
	DWORD err = 0;
	for (int attempt = 0; attempt < 6; attempt++)
	{
		CheckCancel();
		Request r;
		std::vector<std::pair<std::wstring, std::wstring>> headers;
		if (have) headers.push_back({ L"Range", std::format(L"bytes={}-", have) });
		if (!Open(r, url, headers, err))
		{
			Log("download {} failed: {} (try {})", Narrow(url), Describe(err), attempt + 1);
			if (err == ERROR_WINHTTP_SECURE_FAILURE) break;
			std::this_thread::sleep_for(std::chrono::milliseconds(500 << std::min(attempt, 4)));
			continue;
		}
		if (have && r.status == 200) have = 0; // server ignored the range, start over
		else if (r.status != 200 && r.status != 206) throw Error(std::format("The server answered {} for {}.", r.status, Narrow(url)));
		uint64_t total = r.length ? r.length + have : 0;
		HANDLE f = CreateFileW(part.c_str(), GENERIC_WRITE, 0, nullptr, have ? OPEN_ALWAYS : CREATE_ALWAYS, 0, nullptr);
		if (f == INVALID_HANDLE_VALUE) throw Error("Can't write " + Narrow(part.wstring()));
		LARGE_INTEGER pos; pos.QuadPart = (LONGLONG)have;
		SetFilePointerEx(f, pos, nullptr, FILE_BEGIN);
		SetEndOfFile(f);
		std::vector<char> buf(1 << 18);
		bool dropped = false;
		for (;;)
		{
			if (g_cancel) { CloseHandle(f); fs::remove(part, ec); throw Cancelled(); }
			DWORD n = 0, w = 0;
			if (!WinHttpReadData(r.request, buf.data(), (DWORD)buf.size(), &n)) { err = GetLastError(); dropped = true; break; }
			if (!n) break;
			if (!WriteFile(f, buf.data(), n, &w, nullptr) || w != n) { CloseHandle(f); throw Error("Not enough disk space to install Rophix."); }
			have += n;
			if (progress) progress(have, total);
		}
		CloseHandle(f);
		if (!dropped && (!total || have == total))
		{
			fs::rename(part, to, ec);
			if (ec) { fs::remove(to, ec); fs::rename(part, to, ec); }
			if (ec) throw Error("Can't write " + Narrow(to.wstring()));
			return;
		}
		Log("download {} dropped at {} bytes, resuming", Narrow(url), have);
	}
	fs::remove(part, ec);
	throw Error("Cannot connect to Rophix: " + Describe(err) + ".");
}

} // namespace rbx::http
