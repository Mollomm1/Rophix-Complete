// authenticode check for what we download, only when built with ROPHIX_SIGNER (cert sha1 thumbprint)
// md5 from the same host only catches broken downloads, this catches a swapped setup host
#include <windows.h>
#include <wintrust.h>
#include <softpub.h>
#include <wincrypt.h>
#include "Signature.h"

namespace sig {

std::wstring Signer()
{
#ifdef ROPHIX_SIGNER
	return L"" ROPHIX_SIGNER;
#else
	return L"";
#endif
}

bool Trusted(const std::filesystem::path& file)
{
	auto want = Signer();
	if (want.empty()) return true; // unsigned build, md5 only (logged by the caller)

	WINTRUST_FILE_INFO fi{};
	fi.cbStruct = sizeof fi;
	fi.pcwszFilePath = file.c_str();
	WINTRUST_DATA wd{};
	wd.cbStruct = sizeof wd;
	wd.dwUIChoice = WTD_UI_NONE;
	wd.fdwRevocationChecks = WTD_REVOKE_NONE;
	wd.dwUnionChoice = WTD_CHOICE_FILE;
	wd.pFile = &fi;
	wd.dwStateAction = WTD_STATEACTION_VERIFY;
	GUID action = WINTRUST_ACTION_GENERIC_VERIFY_V2;
	bool ok = false;
	if (WinVerifyTrust(static_cast<HWND>(INVALID_HANDLE_VALUE), &action, &wd) == ERROR_SUCCESS)
	{
		// valid signature, now is it ours
		auto prov = WTHelperProvDataFromStateData(wd.hWVTStateData);
		auto signer = prov ? WTHelperGetProvSignerFromChain(prov, 0, FALSE, 0) : nullptr;
		auto cert = signer ? WTHelperGetProvCertFromChain(signer, 0) : nullptr;
		BYTE h[20];
		DWORD n = sizeof h;
		if (cert && CertGetCertificateContextProperty(cert->pCert, CERT_SHA1_HASH_PROP_ID, h, &n))
		{
			wchar_t hex[41]{};
			for (DWORD i = 0; i < n; i++) swprintf_s(hex + i * 2, 3, L"%02X", h[i]);
			std::wstring got(hex), w;
			for (auto c : want) if (iswxdigit(c)) w += static_cast<wchar_t>(towupper(c));
			ok = got == w;
		}
	}
	wd.dwStateAction = WTD_STATEACTION_CLOSE;
	WinVerifyTrust(static_cast<HWND>(INVALID_HANDLE_VALUE), &action, &wd);
	return ok;
}

bool SignedByAnyone(const std::filesystem::path& file)
{
	WINTRUST_FILE_INFO fi{};
	fi.cbStruct = sizeof fi;
	fi.pcwszFilePath = file.c_str();
	WINTRUST_DATA wd{};
	wd.cbStruct = sizeof wd;
	wd.dwUIChoice = WTD_UI_NONE;
	wd.fdwRevocationChecks = WTD_REVOKE_NONE;
	wd.dwProvFlags = WTD_CACHE_ONLY_URL_RETRIEVAL; // never go to the network from the watchdog
	wd.dwUnionChoice = WTD_CHOICE_FILE;
	wd.pFile = &fi;
	wd.dwStateAction = WTD_STATEACTION_VERIFY;
	GUID action = WINTRUST_ACTION_GENERIC_VERIFY_V2;
	LONG r = WinVerifyTrust(static_cast<HWND>(INVALID_HANDLE_VALUE), &action, &wd);
	wd.dwStateAction = WTD_STATEACTION_CLOSE;
	WinVerifyTrust(static_cast<HWND>(INVALID_HANDLE_VALUE), &action, &wd);
	return r == ERROR_SUCCESS;
}

} // namespace sig
