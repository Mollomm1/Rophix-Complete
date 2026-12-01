# where ROPHIX keeps its secrets, shared by deploy/stack.py and deploy/rophix.py
#
# two backends, picked by config/rophix.json "secrets":
# "vault" (default after `rophix.py init`): HashiCorp Vault on 127.0.0.1:8200, KV v2 at rophix/secrets
# - unsealed automatically from DPAPI-protected key shares (only the service account can decrypt them)
# - the services' tasks log in with a read-only AppRole (named "watchdog"), rotation uses a separate read/write AppRole
# - the root token is revoked right after setup
# "file": config/secrets.json in the clear, for a throwaway dev box only
#
# secret document shape (both backends):
# internalKeys {service: key}, previousInternalKeys {service: key}, rccKey, arbiterKey, redisPassword,
# consulManagementToken, consulServiceToken, s3 {accessKey, secretKey}, adminMfaKey, adminMfaKeyOld,
# importerRobloSecurity, rotatedAt {kind: unix seconds}
import base64
import ctypes
import json
import os
import time
import urllib.error
import urllib.request
from ctypes import wintypes

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
CONFIG_DIR = os.path.join(ROOT, "config")
SETTINGS_FILE = os.path.join(CONFIG_DIR, "rophix.json")
SECRETS_FILE = os.path.join(CONFIG_DIR, "secrets.json")
VAULT_DIR = os.path.join(CONFIG_DIR, "vault")
UNSEAL_FILE = os.path.join(CONFIG_DIR, "vault-unseal.dpapi")
APPROLE_FILE = os.path.join(CONFIG_DIR, "vault-approle.json")
TLS_DIR = os.path.join(CONFIG_DIR, "tls")
KV_PATH = "/v1/rophix/data/secrets"
SVC_PATH = "/v1/rophix/data/svc/"  # per service projections, what cluster nodes read
ENTROPY = b"rophix-vault-v1"


# --- DPAPI, machine scope: the blobs only open on this machine, and config\ is ACLed to the service account,
# SYSTEM and Administrators (install.ps1 / rophix.py init), so no other account can even read the files

class _Blob(ctypes.Structure):
    _fields_ = [("cbData", wintypes.DWORD), ("pbData", ctypes.POINTER(ctypes.c_char))]


def _blob(b):
    buf = ctypes.create_string_buffer(b, len(b))
    return _Blob(len(b), ctypes.cast(buf, ctypes.POINTER(ctypes.c_char))), buf


def dpapi_protect(data: bytes) -> bytes:
    crypt = ctypes.WinDLL("crypt32", use_last_error=True)
    src, _a = _blob(data)
    ent, _b = _blob(ENTROPY)
    out = _Blob()
    if not crypt.CryptProtectData(ctypes.byref(src), "rophix", ctypes.byref(ent), None, None, 0x1 | 0x4, ctypes.byref(out)):  # UI_FORBIDDEN | LOCAL_MACHINE
        raise OSError("CryptProtectData failed: %d" % ctypes.get_last_error())
    try:
        return ctypes.string_at(out.pbData, out.cbData)
    finally:
        ctypes.windll.kernel32.LocalFree(out.pbData)


def dpapi_unprotect(data: bytes) -> bytes:
    crypt = ctypes.WinDLL("crypt32", use_last_error=True)
    src, _a = _blob(data)
    ent, _b = _blob(ENTROPY)
    out = _Blob()
    if not crypt.CryptUnprotectData(ctypes.byref(src), None, ctypes.byref(ent), None, None, 0x1, ctypes.byref(out)):
        raise OSError("CryptUnprotectData failed (wrong account?): %d" % ctypes.get_last_error())
    try:
        return ctypes.string_at(out.pbData, out.cbData)
    finally:
        ctypes.windll.kernel32.LocalFree(out.pbData)


def write_protected(path, obj):
    with open(path, "wb") as f:
        f.write(base64.b64encode(dpapi_protect(json.dumps(obj).encode())))


def read_protected(path):
    with open(path, "rb") as f:
        return json.loads(dpapi_unprotect(base64.b64decode(f.read())))


# --- settings

def settings():
    try:
        with open(SETTINGS_FILE, encoding="utf-8-sig") as f:
            return json.load(f)
    except (OSError, ValueError):
        return {}


def backend():
    return settings().get("secrets", "vault" if os.path.exists(APPROLE_FILE) else "file")


def vault_addr():
    # local vault (one box / the vault node) or the cluster's, over tls checked against our ca
    return settings().get("vaultAddr") or "http://127.0.0.1:%d" % int((settings().get("ports") or {}).get("vault", 8200))


def vault_role():
    return settings().get("vaultRole", "watchdog")  # joined nodes log in as their own node role


def _ssl():
    import ssl
    ca = os.path.join(TLS_DIR, "ca.pem")
    return ssl.create_default_context(cafile=ca) if os.path.exists(ca) else ssl.create_default_context()


# --- vault http

def vault(method, path, body=None, token=None, timeout=5, headers=None):
    addr = vault_addr()
    req = urllib.request.Request(addr + path, method=method,
                                 data=None if body is None else json.dumps(body).encode(),
                                 headers={**({"X-Vault-Token": token} if token else {}), **(headers or {})})
    try:
        with urllib.request.urlopen(req, timeout=timeout, context=_ssl() if addr.startswith("https") else None) as r:
            raw = r.read()
            return json.loads(raw) if raw else {}
    except urllib.error.HTTPError as e:
        detail = e.read().decode(errors="replace")
        raise RuntimeError("vault %s %s -> %d %s" % (method, path, e.code, detail[:300]))


def vault_up():
    try:
        vault("GET", "/v1/sys/health?sealedcode=200&uninitcode=200&standbycode=200", timeout=2)
        return True
    except Exception:
        return False


def unseal():
    # sealed after every vault start; the DPAPI shares open it. returns True when unsealed
    st = vault("GET", "/v1/sys/seal-status")
    if not st.get("sealed"):
        return True
    if not os.path.exists(UNSEAL_FILE):
        return False
    for share in read_protected(UNSEAL_FILE)["shares"]:
        st = vault("PUT", "/v1/sys/unseal", {"key": share})
        if not st.get("sealed"):
            return True
    return not st.get("sealed")


_token = {"value": None, "until": 0, "role": None}


def login(role=None):
    # AppRole login; the secret_id is DPAPI protected. tokens are cached until shortly before they expire
    role = role or vault_role()
    if _token["value"] and _token["role"] == role and time.time() < _token["until"]:
        return _token["value"]
    creds = read_protected(APPROLE_FILE)[role]
    auth = vault("POST", "/v1/auth/approle/login", {"role_id": creds["role_id"], "secret_id": creds["secret_id"]})["auth"]
    _token.update(value=auth["client_token"], until=time.time() + max(60, auth["lease_duration"] - 60), role=role)
    return _token["value"]


# --- the document

def local_vault():
    return vault_addr().startswith("http://127.0.0.1")


def load_service(sid):
    # cluster node: just this service's projection (its node policy allows nothing else)
    if not vault_up() or (local_vault() and not unseal()):
        return {}
    try:
        return vault("GET", SVC_PATH + sid, token=login())["data"]["data"]
    except RuntimeError:
        return {}


def load(role=None):
    if backend() == "file":
        try:
            with open(SECRETS_FILE, encoding="utf-8-sig") as f:
                return json.load(f)
        except (OSError, ValueError):
            return {}
    if not vault_up() or (local_vault() and not unseal()):
        return {}
    return vault("GET", KV_PATH, token=login(role))["data"]["data"]


def save(doc, token=None):
    if backend() == "file":
        with open(SECRETS_FILE, "w", encoding="utf-8") as f:
            json.dump(doc, f, indent=2)
        return
    vault("POST", KV_PATH, {"data": doc}, token=token or login("rotator"))
