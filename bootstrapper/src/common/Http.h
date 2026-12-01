#pragma once
#include "Util.h"

namespace rbx::http {

// progress(bytes so far, total or 0 when the server sent no length)
using Progress = std::function<void(uint64_t, uint64_t)>;

struct Response
{
	int status = 0;
	std::string body;
};

// GET, TLS verified, redirects followed, retried on network errors. Throws Error when it never connects.
Response Get(const std::wstring& url, const std::vector<std::pair<std::wstring, std::wstring>>& headers = {});
std::string GetString(const std::wstring& url); // 200 only, trimmed
// POST a json body, same retries as Get (network errors only, any status is returned)
Response PostJson(const std::wstring& url, const std::string& json);

// streams to a file (written next to it as .part, renamed when complete), resumes with Range after a dropped connection
void Download(const std::wstring& url, const fs::path& to, const Progress& progress = {});

} // namespace rbx::http
