# The ROPHIX stack on this machine: what runs (SERVICES), what each service is given (secrets, env), and the commands
# to run it. Nomad supervises everything (deploy/nomad.py): the ROPHIX task starts the agent at boot, the job "rophix"
# has one group per service, and each task is deploy/nomad_task.py starting its service with its secrets.
#   py deploy\stack.py status | deploy | start | stop | restart <name> | rebuild <name> | logs [name] [lines] | clearlogs
#                      scale [add <service> <n> | remove <service> | auto]
# (rphx <command> is the same thing.)
import ctypes
import json
import os
import subprocess
import sys
import time
import urllib.request
from ctypes import wintypes

DEPLOY = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(DEPLOY)
LOGS = os.path.join(ROOT, "logs")
SCALEFILE = os.path.join(LOGS, "scales.json")
OLD_SCALEFILE = os.path.join(LOGS, "watchdog.scale.json")  # (what the watchdog kept, read once if scales.json isn't there yet)
LOGFILE = os.path.join(LOGS, "stack.log")
CONFIG_DIR = os.path.join(ROOT, "config")
SECRETS_FILE = os.path.join(CONFIG_DIR, "secrets.json")      # deploy/rophix.py init makes it, never committed
SETTINGS_FILE = os.path.join(CONFIG_DIR, "rophix.json")      # deployment settings (domain, paths, environment)
ACL_FILE = os.path.join(DEPLOY, "internal-acl.json")          # who may call whose /i1 endpoints

if DEPLOY not in sys.path:
    sys.path.insert(0, DEPLOY)
import secretstore  # noqa: E402  vault (or the dev secrets.json) behind one call
import cluster  # noqa: E402  roles, ports, per service env
import nomad  # noqa: E402  the agent, the job, the api


def _read_json(path, default):
    try:
        with open(path, encoding="utf-8-sig") as fh:
            return json.load(fh)
    except (OSError, ValueError):
        return default


SETTINGS = _read_json(SETTINGS_FILE, {})
PORTS = cluster.ports(SETTINGS)          # prod: the built-in ports. an instance (staging) has its own, see cluster.py
INSTANCE = cluster.instance(SETTINGS)
TASK = cluster.task_name(SETTINGS)       # "ROPHIX", or "ROPHIX staging"
CONSUL = cluster.consul_url(SETTINGS)
_secrets_cache = {"at": 0, "doc": {}}
_consul_ready = False


ARBITER_DIR = SETTINGS.get("arbiterDir", "arbiter")  # an older layout keeps it next to the repo: "..\\rophix-arbiter"
ARBITER_EXE = SETTINGS.get("arbiterExe", ARBITER_DIR + "\\bin\\Debug\\net10.0\\rophix-arbiter.exe")
SERVICES = [
    {"name": "vault", "exe": "bins\\vault\\vault.exe", "dir": "bins\\vault", "args": ["server", "-config=" + os.path.join(CONFIG_DIR, "vault", "vault.hcl")]},
    {"name": "consul", "exe": "bins\\consul\\consul.exe", "dir": "bins\\consul", "args": (["agent", "-config-file=" + os.path.join(CONFIG_DIR, "consul.hcl")] if SETTINGS.get("cluster")
              else ["agent", "-dev", "-client=127.0.0.1", "-config-file=" + os.path.join(CONFIG_DIR, "consul.hcl")])},
    {"name": "seaweed", "exe": "bins\\seaweed\\weed.exe", "dir": "bins\\seaweed", "args": ["server", "-dir=.", "-ip=127.0.0.1", "-ip.bind=127.0.0.1", "-s3", "-filer", "-s3.config=" + os.path.join(CONFIG_DIR, "s3.json"), "-master.port=%d" % PORTS["seaweedMaster"], "-volume.port=%d" % PORTS["seaweedVolume"], "-filer.port=%d" % PORTS["seaweedFiler"], "-s3.port=%d" % PORTS["seaweedS3"], "-volume.max=20", "-volume.minFreeSpace=50MiB"]
     + (["-s3.port.iceberg=0", "-s3.port.lance=0"] if INSTANCE else [])},  # (unused s3 add-ons on fixed ports: off next to prod)
    {"name": "Roblox.Gateway", "exe": "Roblox\\src\\services\\Roblox.Gateway\\bin\\Debug\\net8.0\\Roblox.Gateway.exe", "dir": "Roblox\\src\\services\\Roblox.Gateway"},
    {"name": "Roblox.Authentication", "exe": "Roblox\\src\\services\\Roblox.Authentication\\bin\\Debug\\net8.0\\Roblox.Authentication.exe", "dir": "Roblox\\src\\services\\Roblox.Authentication"},
    {"name": "Roblox.AccountInformation", "exe": "Roblox\\src\\services\\Roblox.AccountInformation\\bin\\Debug\\net8.0\\Roblox.AccountInformation.exe", "dir": "Roblox\\src\\services\\Roblox.AccountInformation"},
    {"name": "Roblox.Users", "exe": "Roblox\\src\\services\\Roblox.Users\\bin\\Debug\\net8.0\\Roblox.Users.exe", "dir": "Roblox\\src\\services\\Roblox.Users"},
    {"name": "Roblox.PrivateMessages", "exe": "Roblox\\src\\services\\Roblox.PrivateMessages\\bin\\Debug\\net8.0\\Roblox.PrivateMessages.exe", "dir": "Roblox\\src\\services\\Roblox.PrivateMessages"},
    {"name": "Roblox.Economy", "exe": "Roblox\\src\\services\\Roblox.Economy\\bin\\Debug\\net8.0\\Roblox.Economy.exe", "dir": "Roblox\\src\\services\\Roblox.Economy"},
    {"name": "Roblox.PremiumFeatures", "exe": "Roblox\\src\\services\\Roblox.PremiumFeatures\\bin\\Debug\\net8.0\\Roblox.PremiumFeatures.exe", "dir": "Roblox\\src\\services\\Roblox.PremiumFeatures"},
    {"name": "Roblox.AssetDelivery", "exe": "Roblox\\src\\services\\Roblox.AssetDelivery\\bin\\Debug\\net8.0\\Roblox.AssetDelivery.exe", "dir": "Roblox\\src\\services\\Roblox.AssetDelivery"},
    {"name": "Roblox.Friends", "exe": "Roblox\\src\\services\\Roblox.Friends\\bin\\Debug\\net8.0\\Roblox.Friends.exe", "dir": "Roblox\\src\\services\\Roblox.Friends"},
    {"name": "Roblox.TextFilter", "exe": "Roblox\\src\\services\\Roblox.TextFilter\\bin\\Debug\\net8.0\\Roblox.TextFilter.exe", "dir": "Roblox\\src\\services\\Roblox.TextFilter"},
    {"name": "Roblox.Followings", "exe": "Roblox\\src\\services\\Roblox.Followings\\bin\\Debug\\net8.0\\Roblox.Followings.exe", "dir": "Roblox\\src\\services\\Roblox.Followings"},
    {"name": "Roblox.UserModeration", "exe": "Roblox\\src\\services\\Roblox.UserModeration\\bin\\Debug\\net8.0\\Roblox.UserModeration.exe", "dir": "Roblox\\src\\services\\Roblox.UserModeration"},
    {"name": "Roblox.Chat", "exe": "Roblox\\src\\services\\Roblox.Chat\\bin\\Debug\\net8.0\\Roblox.Chat.exe", "dir": "Roblox\\src\\services\\Roblox.Chat"},
    {"name": "Roblox.RealTime", "exe": "Roblox\\src\\services\\Roblox.RealTime\\bin\\Debug\\net8.0\\Roblox.RealTime.exe", "dir": "Roblox\\src\\services\\Roblox.RealTime"},
    {"name": "Roblox.AccountSettings", "exe": "Roblox\\src\\services\\Roblox.AccountSettings\\bin\\Debug\\net8.0\\Roblox.AccountSettings.exe", "dir": "Roblox\\src\\services\\Roblox.AccountSettings"},
    {"name": "Roblox.Presence", "exe": "Roblox\\src\\services\\Roblox.Presence\\bin\\Debug\\net8.0\\Roblox.Presence.exe", "dir": "Roblox\\src\\services\\Roblox.Presence"},
    {"name": "Roblox.Inventory", "exe": "Roblox\\src\\services\\Roblox.Inventory\\bin\\Debug\\net8.0\\Roblox.Inventory.exe", "dir": "Roblox\\src\\services\\Roblox.Inventory"},
    {"name": "Roblox.ClientSettings", "exe": "Roblox\\src\\services\\Roblox.ClientSettings\\bin\\Debug\\net8.0\\Roblox.ClientSettings.exe", "dir": "Roblox\\src\\services\\Roblox.ClientSettings"},
    {"name": "Roblox.ApiProxy", "exe": "Roblox\\src\\services\\Roblox.ApiProxy\\bin\\Debug\\net8.0\\Roblox.ApiProxy.exe", "dir": "Roblox\\src\\services\\Roblox.ApiProxy"},
    {"name": "Roblox.Badges", "exe": "Roblox\\src\\services\\Roblox.Badges\\bin\\Debug\\net8.0\\Roblox.Badges.exe", "dir": "Roblox\\src\\services\\Roblox.Badges"},
    {"name": "Roblox.Groups", "exe": "Roblox\\src\\services\\Roblox.Groups\\bin\\Debug\\net8.0\\Roblox.Groups.exe", "dir": "Roblox\\src\\services\\Roblox.Groups"},
    {"name": "Roblox.Catalog", "exe": "Roblox\\src\\services\\Roblox.Catalog\\bin\\Debug\\net8.0\\Roblox.Catalog.exe", "dir": "Roblox\\src\\services\\Roblox.Catalog"},
    {"name": "Roblox.Avatar", "exe": "Roblox\\src\\services\\Roblox.Avatar\\bin\\Debug\\net8.0\\Roblox.Avatar.exe", "dir": "Roblox\\src\\services\\Roblox.Avatar"},
    {"name": "Roblox.Thumbnails", "exe": "Roblox\\src\\services\\Roblox.Thumbnails\\bin\\Debug\\net8.0\\Roblox.Thumbnails.exe", "dir": "Roblox\\src\\services\\Roblox.Thumbnails"},
    {"name": "Roblox.Games", "exe": "Roblox\\src\\services\\Roblox.Games\\bin\\Debug\\net8.0\\Roblox.Games.exe", "dir": "Roblox\\src\\services\\Roblox.Games"},
    {"name": "Roblox.Notifications", "exe": "Roblox\\src\\services\\Roblox.Notifications\\bin\\Debug\\net8.0\\Roblox.Notifications.exe", "dir": "Roblox\\src\\services\\Roblox.Notifications"},
    {"name": "Roblox.Web", "exe": "Roblox\\src\\services\\Roblox.Web\\bin\\Debug\\net8.0\\Roblox.Web.exe", "dir": "Roblox\\src\\services\\Roblox.Web"},
    # discord oauth app + bot. one copy only (one gateway connection), so never in AUTOSCALE. net10: NetCord needs it
    {"name": "Roblox.Discord", "exe": "Roblox\\src\\services\\Roblox.Discord\\bin\\Debug\\net10.0\\Roblox.Discord.exe", "dir": "Roblox\\src\\services\\Roblox.Discord"},
    {"name": "Roblox.Admin", "exe": "Roblox\\src\\services\\Roblox.Admin\\bin\\Debug\\net8.0\\Roblox.Admin.exe", "dir": "Roblox\\src\\services\\Roblox.Admin"},    # last so clientsettings is up before rcc boots
    {"name": "arbiter", "exe": ARBITER_EXE, "dir": ARBITER_DIR},
    # the web client's tcp/udp tunnel (relay.rophix.lol). bins\relay\rophix-relay.exe is a copy of node.exe, so it has its own image to count
    {"name": "relay", "exe": "bins\\relay\\rophix-relay.exe", "dir": "relay", "args": [os.path.join(ROOT, "relay", "relay.js")]},
]
if cluster.runs_redis(SETTINGS):
    # an instance's own redis: memurai's exe (bins\redis\memurai.exe, a copy so it has its own image to count) with
    # config\redis\redis.conf (port, password, data dir) that deploy/instance.py writes
    SERVICES.insert(3, {"name": "redis", "exe": "bins\\redis\\memurai.exe", "dir": "bins\\redis", "args": [os.path.join(CONFIG_DIR, "redis", "redis.conf")]})
EXTRA_KILL = [ARBITER_DIR + "\\RCCService\\RCCService.exe"]
EXTRA_KILL_UNDER = [(ARBITER_DIR + "\\RCC", "RCCService.exe")]

DETACHED = 0x00000008
NO_WINDOW = 0x08000000
TH32CS_SNAPPROCESS = 0x00000002
QUERY_LIMITED = 0x1000
PROCESS_TERMINATE = 0x0001

_kernel = ctypes.WinDLL("kernel32", use_last_error=True)
_kernel.OpenProcess.restype = wintypes.HANDLE
_kernel.OpenProcess.argtypes = [wintypes.DWORD, wintypes.BOOL, wintypes.DWORD]
_kernel.TerminateProcess.argtypes = [wintypes.HANDLE, wintypes.UINT]
_kernel.GetCurrentProcess.restype = wintypes.HANDLE
_kernel.CloseHandle.argtypes = [wintypes.HANDLE]

class ProcEntry(ctypes.Structure):
    _fields_ = [("size", wintypes.DWORD), ("usage", wintypes.DWORD),
                ("pid", wintypes.DWORD), ("default_heap", ctypes.POINTER(wintypes.ULONG)),
                ("module_id", wintypes.DWORD), ("threads", wintypes.DWORD),
                ("parent_pid", wintypes.DWORD), ("pri_class", wintypes.LONG),
                ("flags", wintypes.DWORD), ("exe", wintypes.WCHAR * 260)]


def _load_json(path, default):  # (as the watchdog had it)
    try:
        with open(path, encoding="utf-8-sig") as fh:
            return json.load(fh)
    except (OSError, ValueError):
        return default


def load_secrets():
    # a few seconds of cache: the supervise loop asks once per pass, starts ask per service
    if secretstore.vault_role() != "watchdog":
        return {}  # a joined machine never sees the whole doc, only its services' projections
    if time.time() - _secrets_cache["at"] > 10 or not _secrets_cache["doc"]:
        try:
            doc = secretstore.load()
            if doc:
                _secrets_cache.update(at=time.time(), doc=doc)
        except Exception as e:
            log("secrets unavailable: " + str(e))
    return _secrets_cache["doc"]


def service_env(svc, secrets, acl):
    # secret part (one box: from the whole doc, cluster: this service's vault projection) + where/how to listen here
    sid = svc_id(svc["name"])
    if sid in ("consul", "vault", "seaweed", "redis"):
        return {}  # third-party servers get nothing from the store
    if sid == "relay":
        return cluster.instance_env(sid, SETTINGS)  # no secrets, but an instance's relay needs its ports
    env = secretstore_load_service(sid) if CLUSTER else cluster.secret_env(sid, secrets, acl, settings=SETTINGS)
    env.update(cluster.local_env(sid, SETTINGS, secretstore.TLS_DIR))
    return env


def secretstore_load_service(sid):
    try:
        return secretstore.load_service(sid)
    except Exception as e:
        log("no secrets for " + sid + ": " + str(e))
        return {}


def consul_token_works(secrets):
    # the services' token exists in the consul running now. a dev consul forgets every acl when it restarts, and then
    # nothing can register: the whole site is "No Service Found"
    tok = (secrets or {}).get("consulServiceToken")
    if not tok:
        return False
    import urllib.request
    try:
        req = urllib.request.Request(CONSUL + "/v1/acl/token/self", headers={"X-Consul-Token": tok})
        with urllib.request.urlopen(req, timeout=5) as r:
            return r.status == 200
    except urllib.error.HTTPError:
        return False  # 403 acl not found
    except Exception:
        return True  # consul not answering: not a missing token, nothing to fix from here


def consul_acl_heal(secrets):
    # put the services' acls back if consul lost them. True when it had to
    if not (secrets or {}).get("consulManagementToken") or consul_token_works(secrets):
        return False
    global _consul_ready
    _consul_ready = False
    consul_acl_setup(secrets)
    return True


def consul_acl_setup(secrets):
    # default-deny consul: make the services' policy + token (idempotent)
    global _consul_ready
    if _consul_ready or not secrets.get("consulManagementToken"):
        return  # (joined machines have no doc: the vault machine sets the cluster's acls up once, they persist)
    import urllib.request
    mgmt = secrets["consulManagementToken"]

    def call(method, path, body=None):
        req = urllib.request.Request(CONSUL + path, method=method,
                                     data=None if body is None else json.dumps(body).encode(),
                                     headers={"X-Consul-Token": mgmt})
        with urllib.request.urlopen(req, timeout=3) as r:
            return json.loads(r.read() or b"null")

    try:
        policies = call("GET", "/v1/acl/policies") or []
        if not any(p.get("Name") == "rophix-services" for p in policies):
            call("PUT", "/v1/acl/policy", {
                "Name": "rophix-services",
                "Rules": 'service_prefix "" { policy = "write" }\nnode_prefix "" { policy = "read" }\nagent_prefix "" { policy = "read" }\nkey_prefix "rophix/" { policy = "read" }'
            })
        try:
            tokens = call("GET", "/v1/acl/tokens") or []
        except Exception:
            tokens = []
        # by the secret itself: a token with the right description but an older secret (rotated) doesn't let anyone in
        if not consul_token_works(secrets):
            call("PUT", "/v1/acl/token", {"Description": "rophix services", "SecretID": secrets["consulServiceToken"],
                                          "Policies": [{"Name": "rophix-services"}]})
        if CLUSTER and secrets.get("consulAgentToken"):
            # agents on every machine: register their node, nothing more
            if not any(p.get("Name") == "rophix-agent" for p in policies):
                call("PUT", "/v1/acl/policy", {"Name": "rophix-agent",
                                               "Rules": 'node_prefix "" { policy = "write" }\nservice_prefix "" { policy = "read" }'})
            if not any(t.get("Description") == "rophix agents" for t in tokens):
                call("PUT", "/v1/acl/token", {"Description": "rophix agents", "SecretID": secrets["consulAgentToken"],
                                              "Policies": [{"Name": "rophix-agent"}]})
        _consul_ready = True
        log("consul acl ready")
    except Exception as e:
        log("consul acl setup waiting: " + str(e))


def is_admin():
    try:
        return bool(ctypes.windll.shell32.IsUserAnAdmin())
    except Exception:
        return False


def enable_debug_privilege():
    # elevated shells still cant open another account's processes without SeDebugPrivilege turned on
    advapi = ctypes.WinDLL("advapi32", use_last_error=True)
    advapi.OpenProcessToken.argtypes = [wintypes.HANDLE, wintypes.DWORD, ctypes.POINTER(wintypes.HANDLE)]
    advapi.LookupPrivilegeValueW.argtypes = [wintypes.LPCWSTR, wintypes.LPCWSTR, ctypes.c_void_p]
    advapi.AdjustTokenPrivileges.argtypes = [wintypes.HANDLE, wintypes.BOOL, ctypes.c_void_p, wintypes.DWORD, ctypes.c_void_p, ctypes.c_void_p]

    class LUID(ctypes.Structure):
        _fields_ = [("lo", wintypes.DWORD), ("hi", wintypes.LONG)]

    class TokenPrivs(ctypes.Structure):
        _fields_ = [("count", wintypes.DWORD), ("luid", LUID), ("attrs", wintypes.DWORD)]

    tok = wintypes.HANDLE()
    if not advapi.OpenProcessToken(_kernel.GetCurrentProcess(), 0x0020 | 0x0008, ctypes.byref(tok)):
        return False
    try:
        tp = TokenPrivs(count=1, attrs=0x2)  # SE_PRIVILEGE_ENABLED
        if not advapi.LookupPrivilegeValueW(None, "SeDebugPrivilege", ctypes.byref(tp.luid)):
            return False
        advapi.AdjustTokenPrivileges(tok, False, ctypes.byref(tp), 0, None, None)
        return ctypes.get_last_error() == 0  # 1300 = not held
    finally:
        _kernel.CloseHandle(tok)


def need_admin(what):
    # service account install: the stack isnt ours to touch from a normal shell (the account itself may: the admin panel's restart)
    account = (SETTINGS.get("serviceAccount") or "").split("\\")[-1].lower()
    if account and not is_admin() and os.environ.get("USERNAME", "").lower() != account:
        print("the stack runs as " + SETTINGS["serviceAccount"] + ", " + what + " from an admin terminal")
        sys.exit(1)


def log(msg):
    with open(LOGFILE, "a", encoding="utf-8") as f:
        f.write(time.strftime("%H:%M:%S") + " [" + str(os.getpid()) + "] " + msg + "\n")


def find_procs_under(dir_path, name):
    # every process called name whose image lives somewhere under dir_path
    base = os.path.normcase(os.path.normpath(os.path.join(ROOT, dir_path))) + os.sep
    out = []
    snap = _kernel.CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0)
    if snap == wintypes.HANDLE(-1).value:
        return out
    try:
        entry = ProcEntry()
        entry.size = ctypes.sizeof(entry)
        ok = _kernel.Process32FirstW(snap, ctypes.byref(entry))
        while ok:
            if entry.exe.lower() == name.lower():
                h = _kernel.OpenProcess(QUERY_LIMITED, False, entry.pid)
                if h:
                    try:
                        buf = ctypes.create_unicode_buffer(1024)
                        size = wintypes.DWORD(1024)
                        if _kernel.QueryFullProcessImageNameW(h, 0, buf, ctypes.byref(size)) and os.path.normcase(buf.value).startswith(base):
                            out.append(entry.pid)
                    finally:
                        _kernel.CloseHandle(h)
            ok = _kernel.Process32NextW(snap, ctypes.byref(entry))
    finally:
        _kernel.CloseHandle(snap)
    return out


def find_procs(exe_path, loose=False):
    # loose: status from a non-admin shell cant open rophix-svc's processes, count them by exe name
    full = os.path.normcase(os.path.normpath(os.path.join(ROOT, exe_path)))
    want = os.path.basename(exe_path).lower()
    out = []
    snap = _kernel.CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0)
    if snap == wintypes.HANDLE(-1).value:
        return out
    try:
        entry = ProcEntry()
        entry.size = ctypes.sizeof(entry)
        ok = _kernel.Process32FirstW(snap, ctypes.byref(entry))
        while ok:
            try:
                if entry.exe.lower() == want:
                    h = _kernel.OpenProcess(QUERY_LIMITED, False, entry.pid)
                    if h:
                        try:
                            buf = ctypes.create_unicode_buffer(260)
                            size = wintypes.DWORD(260)
                            if _kernel.QueryFullProcessImageNameW(h, 0, buf, ctypes.byref(size)):
                                if os.path.normcase(buf.value) == full:
                                    out.append(entry.pid)
                        finally:
                            _kernel.CloseHandle(h)
                    elif loose:
                        out.append(entry.pid)
            except OSError:
                pass
            ok = _kernel.Process32NextW(snap, ctypes.byref(entry))
    finally:
        _kernel.CloseHandle(snap)
    return out


def kill_pids(pids):
    # returns the pids that could not be killed
    failed = []
    for pid in pids:
        h = _kernel.OpenProcess(PROCESS_TERMINATE, False, pid)
        if not h:
            failed.append(pid)
            continue
        try:
            if not _kernel.TerminateProcess(h, 1):
                failed.append(pid)
        finally:
            _kernel.CloseHandle(h)
    return failed


def load_scales():
    try:
        with open(SCALEFILE, encoding="utf-8") as f:
            data = json.load(f)
        return {k: int(v) for k, v in data.items() if isinstance(v, int)}
    except (OSError, ValueError):
        return {}


def save_scales(all_counts):
    with open(SCALEFILE, "w", encoding="utf-8") as f:
        json.dump({k: int(v) for k, v in all_counts.items()}, f)


def want_count(svc, scales):
    if svc_id(svc["name"]) not in ON_THIS_NODE and not ({"all"} & set(SETTINGS.get("roles") or ["all"])):
        return 0  # another machine runs it
    if svc["name"] == "vault" and (secretstore.backend() != "vault" or not secretstore.local_vault()):
        return 0
    if svc["name"] == "consul":
        return 1  # consul stays single
    return max(0, int(scales.get(svc["name"], 1)))


def match_services(name):
    return [s for s in SERVICES if name.lower() in s["name"].lower()]


def cmd_clearlogs():
    need_admin("clear logs")
    for svc in SERVICES:
        for suffix in (".log", ".err.log"):
            try:
                open(os.path.join(LOGS, svc["name"] + suffix), "w").close()
            except OSError:
                pass
    try:
        open(LOGFILE, "w").close()
    except OSError:
        pass
    log("logs cleared")
    print("logs cleared")


def cmd_logs(name, count):
    try:
        n = int(count)
    except (TypeError, ValueError):
        n = 40
    if n <= 0:
        n = 40
    if not name:
        try:
            with open(LOGFILE, encoding="utf-8", errors="replace") as f:
                print("".join(f.readlines()[-n:]), end="")
        except OSError:
            pass
        return
    found = match_services(name)
    if not found:
        print("no match for " + name)
        return
    for svc in found:
        print("===== " + svc["name"] + " =====")
        for suffix in (".log", ".err.log"):
            try:
                with open(os.path.join(LOGS, svc["name"] + suffix), encoding="utf-8", errors="replace") as f:
                    print("".join(f.readlines()[-n:]), end="")
            except OSError:
                pass

svc_id = cluster.svc_id
CLUSTER = bool(SETTINGS.get("cluster"))
ON_THIS_NODE = cluster.node_services(SETTINGS)

# ---- autoscaling (deploy/autoscale.py): services that may run several copies behind the gateway (it picks an instance at
# random per request). Not here: what is one of a kind (vault, consul, seaweed, the arbiter, the relay and the gateway on
# their fixed ports, the admin panel), Games (join intents are kept in memory between requests) and RealTime (its
# SignalR connections live in one process).
AUTOSCALE = {name: {"min": 1, "max": 3} for name in (
    "Roblox.Authentication", "Roblox.AccountInformation", "Roblox.Users", "Roblox.PrivateMessages", "Roblox.Economy",
    "Roblox.PremiumFeatures", "Roblox.AssetDelivery", "Roblox.Friends", "Roblox.TextFilter", "Roblox.Followings",
    "Roblox.UserModeration", "Roblox.Chat", "Roblox.AccountSettings", "Roblox.Presence", "Roblox.Inventory",
    "Roblox.ClientSettings", "Roblox.ApiProxy", "Roblox.Badges", "Roblox.Groups", "Roblox.Catalog", "Roblox.Avatar",
    "Roblox.Thumbnails", "Roblox.Notifications", "Roblox.Web")}


def autoscale_settings():
    # config/rophix.json "autoscale": false turns it off, {"Roblox.Thumbnails": {"max": 5}} changes a service's range
    conf = SETTINGS.get("autoscale", True)
    if conf is False:
        return {}
    out = {k: dict(v) for k, v in AUTOSCALE.items()}
    if isinstance(conf, dict):
        for k, v in conf.items():
            if k in out and isinstance(v, dict):
                out[k].update(v)
            elif k in out and v is False:
                del out[k]
    return out


# ---- the job

def _load_scales_migrating():
    if not os.path.exists(SCALEFILE) and os.path.exists(OLD_SCALEFILE):
        try:
            os.replace(OLD_SCALEFILE, SCALEFILE)
        except OSError:
            pass
    return load_scales()


def counts():
    # what nomad runs of each service: the scale setting (1 unless changed), and for an autoscaled service what the
    # autoscaler chose (a deploy doesn't undo it), within its range
    scales = _load_scales_migrating()
    live = {}
    try:
        job = nomad.call("GET", "/v1/job/rophix")
        live = {tg["Name"]: tg["Count"] for tg in job["TaskGroups"]}
    except Exception:
        pass
    auto = autoscale_settings()
    out = {}
    for svc in SERVICES:
        n = want_count(svc, scales)
        if n and svc["name"] in auto:
            r = auto[svc["name"]]
            n = max(n, r["min"], min(r["max"], live.get(nomad.group_name(svc["name"]), n)))
        out[svc["name"]] = n
    return out


def internal_tasks():
    # (group, script args, count): the stack's own helpers, run by nomad too
    py = os.path.join(DEPLOY, "autoscale.py")
    return [
        ("autoscaler", [py], 1 if autoscale_settings() else 0),
        # cluster: a rotation on the vault machine updates this node's projections, restart what changed
        ("secrets-watch", [os.path.join(DEPLOY, "stack.py"), "watch-secrets"], 1 if CLUSTER else 0),
    ]


def job_hcl():
    return nomad.job_hcl(SERVICES, counts(), internal_tasks())


def deploy(force=False, quiet=False):
    say = (lambda m: None) if quiet else print
    for _ in range(60):
        if nomad.up():
            break
        time.sleep(2)
    else:
        say("nomad isn't answering on " + nomad.ADDR + " (start it: py deploy\\stack.py start)")
        return False
    if not nomad.ensure_token(log):
        say("no nomad token (config\\nomad.token) and the acl bootstrap failed")
        return False
    nomad.ensure_autoscale_token(log)
    changed = nomad.submit(job_hcl(), log, force=force)
    say("job rophix " + ("submitted" if changed else "unchanged"))
    return True


# ---- commands

def cmd_status():
    up = nomad.up()
    if INSTANCE:
        print("instance: " + INSTANCE + " (" + ROOT + ", " + SETTINGS.get("domain", "?") + ")")
    print("nomad: " + ("UP" if up else "DOWN") + " (" + nomad.ADDR + ")")
    groups, runs = {}, {}
    if up:
        try:
            groups = {tg["Name"]: tg["Count"] for tg in nomad.call("GET", "/v1/job/rophix")["TaskGroups"]}
            for a in nomad.allocations():
                if a["DesiredStatus"] == "run" and a["ClientStatus"] == "running":
                    runs[a["TaskGroup"]] = runs.get(a["TaskGroup"], 0) + 1
        except Exception as e:
            print("job: " + str(e))
    auto = autoscale_settings()
    for svc in SERVICES:
        g = nomad.group_name(svc["name"])
        procs = len(find_procs(svc["exe"], loose=True))
        rng = (" (auto %d-%d)" % (auto[svc["name"]]["min"], auto[svc["name"]]["max"])) if svc["name"] in auto else ""
        print("%-26s want %s, nomad running %s, processes %d%s" % (svc["name"], groups.get(g, "-"), runs.get(g, 0), procs, rng))
    for g, _, _ in internal_tasks():
        if groups.get(g):
            print("%-26s nomad running %s" % ("(" + g + ")", runs.get(g, 0)))


def cmd_start():
    if not os.path.exists(secretstore.APPROLE_FILE) and not os.path.exists(SECRETS_FILE):
        print("no secrets set up yet. Run: py deploy\\rophix.py init   (see deploy\\README.md)")
        return
    if not nomad.up():
        r = subprocess.run(["schtasks", "/Run", "/TN", TASK], capture_output=True, text=True)
        if r.returncode and "denied" in (r.stderr + r.stdout).lower():
            # the task is there but belongs to the service account: an agent started here would live in this logon
            # session and die with it at sign-out, so don't
            raise SystemExit("the " + TASK + " task needs an elevated prompt to start (it runs the agent outside your logon): "
                             "run this again as admin, or wait up to a minute for the task's own check to start it")
        if r.returncode:
            # no startup task (a dev box): run the agent as whoever typed this
            print("no " + TASK + " task (" + (r.stderr or r.stdout).strip() + "), starting the agent here")
            nomad.start_agent(log)
        else:
            print(TASK + " task started (it runs the nomad agent" + (" as " + SETTINGS["serviceAccount"] if SETTINGS.get("serviceAccount") else "") + ")")
    deploy()


def cmd_stop():
    need_admin("stop it")
    try:
        nomad.call("DELETE", "/v1/job/rophix")  # tasks stop, nothing restarts them
        print("job rophix stopped")
    except Exception as e:
        print("job stop: " + str(e))
    subprocess.run(["schtasks", "/End", "/TN", TASK], capture_output=True, text=True)
    for _ in range(10):  # the agent and its executors
        pids = find_procs(nomad.EXE)
        if not pids:
            break
        kill_pids(pids)
        time.sleep(0.5)
    left = _stack_pids()
    for _ in range(20):  # (and whatever nomad didn't start itself)
        if not left:
            break
        kill_pids([p for _, p in left])
        time.sleep(0.5)
        left = _stack_pids()
    if left:
        print("still running: " + ", ".join(n + " (" + str(p) + ")" for n, p in left))
        sys.exit(1)
    print("stack stopped (start: py deploy\\stack.py start)")


def _stack_pids():
    out = []
    for svc in SERVICES:
        out += [(svc["name"], p) for p in find_procs(svc["exe"])]
    for exe in EXTRA_KILL:
        out += [(os.path.basename(exe), p) for p in find_procs(exe)]
    for d, name in EXTRA_KILL_UNDER:
        out += [(name, p) for p in find_procs_under(d, name)]
    return out


def cmd_restart(name):
    # the process goes, its task notices and nomad starts it again (with fresh secrets)
    need_admin("restart it")
    targets = match_services(name) if name else SERVICES
    if not targets:
        print("no match for " + name)
        return
    failed = []
    for svc in targets:
        if kill_pids(find_procs(svc["exe"])):
            failed.append(svc["name"])
        else:
            log("restart " + svc["name"])
    ok = [s["name"] for s in targets if s["name"] not in failed]
    if ok:
        print("restarting: " + ", ".join(ok))
    if failed:
        print("could not kill: " + ", ".join(failed))


BELOW_NORMAL = 0x00004000  # process priority class: a build must not starve the live services


def consul_ids(cname):
    # the ids of this service's passing copies in consul (None: consul didn't answer)
    token = (load_secrets() or {}).get("consulServiceToken", "")
    try:
        req = urllib.request.Request(CONSUL + "/v1/health/service/" + cname + "?passing=true", headers={"X-Consul-Token": token})
        with urllib.request.urlopen(req, timeout=5) as r:
            return {x["Service"]["ID"] for x in json.loads(r.read() or b"[]")}
    except Exception:
        return None


def _deploy_retrying(tries=3):
    for i in range(tries):
        try:
            if deploy(quiet=True):
                return True
        except Exception as e:
            print("  submit failed (" + str(e) + "), retrying")
        time.sleep(5)
    return False


def cmd_rebuild(name):
    # one service, safely: build at low priority into build-staging\<name> while the old copy keeps serving (no locked
    # files, no starved services), then stop it, swap the files in, start it and wait until consul lists it again.
    # Never loop this over every service at once (deploy\README.md).
    need_admin("rebuild it")
    found = [s for s in SERVICES if s["name"].lower() == (name or "").lower()] or match_services(name or "")
    found = [s for s in found if s["name"].startswith("Roblox.") or s["name"] == "arbiter"]
    if len(found) != 1:
        print("rebuild one Roblox.* service (or the arbiter) at a time: " + (", ".join(s["name"] for s in found) or "no match for " + str(name)))
        return False
    svc = found[0]
    arbiter = svc["name"] == "arbiter"
    proj = os.path.join(ROOT, svc["dir"], ("rophix-arbiter" if arbiter else svc["name"]) + ".csproj")
    if arbiter:
        print("   note: the arbiter's rcc workers and running game servers go down with it while it swaps")
    stage = os.path.join(ROOT, "build-staging", svc["name"])
    live = os.path.dirname(os.path.join(ROOT, svc["exe"]))
    print("== " + svc["name"] + ": building (low priority) into " + os.path.relpath(stage, ROOT))
    r = subprocess.run(["dotnet", "build", proj, "-c", "Debug", "-o", stage, "-v", "q", "-nologo", "-p:UseAppHost=true"],
                       capture_output=True, text=True, creationflags=BELOW_NORMAL)
    if r.returncode and "CS1705" in (r.stdout + r.stderr):
        # a floating package (8.*) moved on in a shared project but this one still has the older pin: re-resolve, once
        print("   package versions disagree, re-resolving them")
        subprocess.run(["dotnet", "restore", proj, "--force-evaluate", "-v", "q"], capture_output=True, text=True, creationflags=BELOW_NORMAL)
        r = subprocess.run(["dotnet", "build", proj, "-c", "Debug", "-o", stage, "-v", "q", "-nologo", "-p:UseAppHost=true"],
                           capture_output=True, text=True, creationflags=BELOW_NORMAL)
    if r.returncode:
        errors = sorted({l.strip() for l in (r.stdout + r.stderr).splitlines() if " error " in l})
        print("build failed, nothing was stopped:\n  " + "\n  ".join(errors[:8]))
        return False

    cname = svc_id(svc["name"])
    before = consul_ids(cname) or set()  # the old copy may stay listed a few seconds after it stops: wait for a new one
    scales = _load_scales_migrating()
    had = scales.get(svc["name"])
    print("   stopping it")
    scales[svc["name"]] = 0
    save_scales(scales)
    _deploy_retrying()
    for _ in range(40):
        if not find_procs(svc["exe"]):
            break
        time.sleep(1)
    left = find_procs(svc["exe"])
    if left:
        kill_pids(left)
        time.sleep(2)

    print("   swapping the files in")
    c = subprocess.run(["robocopy", stage, live, "/E", "/R:5", "/W:1", "/NFL", "/NDL", "/NJH", "/NJS", "/NP"], capture_output=True, text=True)
    copied = c.returncode < 8  # robocopy: 0-7 is success

    scales = _load_scales_migrating()
    if had is None:
        scales.pop(svc["name"], None)
    else:
        scales[svc["name"]] = had
    save_scales(scales)
    print("   starting it")
    if not _deploy_retrying():
        print("   could not submit the job: run  py deploy\\stack.py deploy  now, " + svc["name"] + " is stopped")
        return False
    if not copied:
        print("   the copy failed (robocopy " + str(c.returncode) + "), it started on the old files")
        return False
    if arbiter:  # not in consul, its /health is open on loopback
        port = SETTINGS.get("arbiterPort", PORTS["arbiter"])
        for _ in range(60):
            try:
                with urllib.request.urlopen("http://127.0.0.1:%d/health" % port, timeout=3):
                    print("   back, the arbiter answers /health")
                    log("rebuild arbiter")
                    return True
            except Exception:
                time.sleep(2)
        print("   started, but the arbiter doesn't answer /health after 2 minutes: check logs\\arbiter.err.log")
        return False
    for _ in range(60):
        if (consul_ids(cname) or set()) - before:
            print("   back, consul lists the new " + cname)
            log("rebuild " + svc["name"])
            return True
        time.sleep(2)
    print("   started, but consul doesn't list " + cname + " after 2 minutes: check logs\\" + svc["name"] + ".err.log")
    return False


def cmd_scale(sub, target, num):
    scales = _load_scales_migrating()
    if not sub:
        cmd_status()
        return
    if sub in ("add", "remove"):
        found = match_services(target)
        if not found:
            print("no match for " + target)
            return
        for svc in found:
            if svc["name"] == "consul":
                print("consul stays single")
                continue
            if sub == "remove":
                scales[svc["name"]] = 0
                print(svc["name"] + " stopped (scale 0)")
                continue
            try:
                n = int(num)
            except (TypeError, ValueError):
                n = 1
            if svc["name"] in ("Roblox.Gateway", "relay") and n > 1:
                print("note: " + svc["name"] + " binds a fixed port, extra copies will fail")
            scales[svc["name"]] = n
            print(svc["name"] + " scaled to " + str(n) + (" (the autoscaler keeps at least this many)" if svc["name"] in autoscale_settings() else ""))
        save_scales(scales)
        deploy(quiet=False)
        return
    if sub == "auto":
        for name, r in autoscale_settings().items():
            print("%-26s %d-%d" % (name, r["min"], r["max"]))
        return
    print("usage: scale [add <service> [num] | remove <service> | auto]")


def cmd_watch_secrets():
    # cluster: a rotation on the vault machine bumps a service's projection; restart that service here (one at a time)
    versions = {}
    while True:
        try:
            tok = secretstore.login()
            for svc in SERVICES:
                sid = svc_id(svc["name"])
                if sid in ("consul", "vault", "seaweed", "relay", "redis") or want_count(svc, load_scales()) == 0:
                    continue
                try:
                    v = secretstore.vault("GET", "/v1/rophix/metadata/svc/" + sid, token=tok)["data"]["current_version"]
                except Exception:
                    continue
                old = versions.get(sid)
                versions[sid] = v
                if old is not None and v != old:
                    log("secrets of " + sid + " changed (v" + str(old) + " -> v" + str(v) + "), restarting it")
                    kill_pids(find_procs(svc["exe"]))
                    break  # rolling: the rest on the next pass
        except Exception as e:
            log("secrets-watch: " + str(e))
        time.sleep(60)


def main():
    os.makedirs(LOGS, exist_ok=True)
    if is_admin():
        enable_debug_privilege()
    args = sys.argv[1:] + ["", "", ""]
    action, a, b = args[0] or "status", args[1], args[2]
    if action == "status":
        cmd_status()
    elif action == "deploy":
        deploy(force=a == "force")
    elif action == "start":
        cmd_start()
    elif action == "stop":
        cmd_stop()
    elif action == "restart":
        cmd_restart(a)
    elif action == "rebuild":
        cmd_rebuild(a)
    elif action == "clearlogs":
        cmd_clearlogs()
    elif action == "logs":
        cmd_logs(a, b)
    elif action == "scale":
        cmd_scale(a, b, args[3])
    elif action == "job":
        print(job_hcl())
    elif action == "watch-secrets":
        cmd_watch_secrets()
    else:
        print("usage: stack.py [status | deploy | start | stop | restart [name] | rebuild <service> | logs [service] [lines] | clearlogs |"
              " scale [add <service> [num] | remove <service> | auto] | job]")


if __name__ == "__main__":
    main()
