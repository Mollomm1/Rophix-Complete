# What a Nomad task runs: py deploy\nomad_task.py <service name from deploy/stack.py SERVICES>
# Starts the service (exe, args, folder, its secrets in the environment, logs\<name>.log) and
# lives as long as it does, so Nomad restarts it when it stops. After vault it unseals it, after consul it sets up the acls.
# A copy that is already running (from before Nomad took over, or left by a crashed agent) is adopted, not restarted: the task waits
# on it and starts a fresh one once it ends.
import ctypes
import os
import subprocess
import sys
import time
from ctypes import wintypes

DEPLOY = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(DEPLOY)
sys.path.insert(0, DEPLOY)
os.chdir(ROOT)
import stack  # noqa: E402  (SERVICES, service_env, find_procs, the consul/vault helpers)
secretstore = stack.secretstore

NO_SECRETS = ("vault", "consul", "seaweed", "relay", "redis")  # third-party servers and the relay get nothing from the store (stack.service_env)
SYNCHRONIZE = 0x00100000
_k = ctypes.WinDLL("kernel32", use_last_error=True)
_k.OpenProcess.restype = wintypes.HANDLE
_k.OpenProcess.argtypes = [wintypes.DWORD, wintypes.BOOL, wintypes.DWORD]


def log(msg):
    stack.log("[nomad] " + msg)


class _Limits(ctypes.Structure):  # JOBOBJECT_EXTENDED_LIMIT_INFORMATION, only LimitFlags is set
    _fields_ = [("PerProcessUserTimeLimit", ctypes.c_int64), ("PerJobUserTimeLimit", ctypes.c_int64), ("LimitFlags", wintypes.DWORD),
                ("MinimumWorkingSetSize", ctypes.c_size_t), ("MaximumWorkingSetSize", ctypes.c_size_t), ("ActiveProcessLimit", wintypes.DWORD),
                ("Affinity", ctypes.c_size_t), ("PriorityClass", wintypes.DWORD), ("SchedulingClass", wintypes.DWORD),
                ("io", ctypes.c_uint64 * 6), ("ProcessMemoryLimit", ctypes.c_size_t), ("JobMemoryLimit", ctypes.c_size_t),
                ("PeakProcessMemoryUsed", ctypes.c_size_t), ("PeakJobMemoryUsed", ctypes.c_size_t)]


_job = None


def tie_to_task(pid):
    # an adopted process isn't in this task's process tree, so nomad stopping the task wouldn't stop it: put it in a job of
    # ours that kills what's in it when its last handle closes (when this process ends, however it ends)
    global _job
    _k.CreateJobObjectW.restype = wintypes.HANDLE
    _job = _k.CreateJobObjectW(None, None)
    lim = _Limits(LimitFlags=0x2000)  # JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
    _k.SetInformationJobObject.argtypes = [wintypes.HANDLE, ctypes.c_int, ctypes.c_void_p, wintypes.DWORD]
    _k.AssignProcessToJobObject.argtypes = [wintypes.HANDLE, wintypes.HANDLE]
    h = _k.OpenProcess(0x0100 | 0x0001, False, pid)  # PROCESS_SET_QUOTA | PROCESS_TERMINATE
    ok = bool(_job and h and _k.SetInformationJobObject(_job, 9, ctypes.byref(lim), ctypes.sizeof(lim)) and _k.AssignProcessToJobObject(_job, h))
    if h:
        _k.CloseHandle(h)
    return ok


def wait_pid(pid):
    h = _k.OpenProcess(SYNCHRONIZE, False, pid)
    if not h:
        return
    try:
        _k.WaitForSingleObject(h, 0xFFFFFFFF)
    finally:
        _k.CloseHandle(h)


def after_start(svc):
    if svc["name"] == "vault":
        for _ in range(30):  # sealed on every start, the dpapi shares open it
            try:
                if secretstore.vault_up() and secretstore.unseal():
                    log("vault unsealed")
                    return
            except Exception as e:
                log("vault unseal waiting: " + str(e))
            time.sleep(1)
    if svc["name"] == "consul":
        # dev consul keeps its acls in memory: a fresh one needs the services' token before anyone registers.
        # vault starts alongside and may still be sealed: wait for the secrets instead of giving up on an empty store
        # (that left the whole site on "No Service Found" until someone noticed). autoscale.py heals it later too
        if secretstore.vault_role() != "watchdog":
            return  # a joined machine: the vault machine set the cluster's acls up, they persist
        stack._consul_ready = False
        said = False
        for _ in range(180):
            secrets = stack.load_secrets()
            if secrets:
                stack.consul_acl_setup(secrets)
                if stack._consul_ready:
                    return
            elif not said:
                log("consul acls wait for vault to unseal")
                said = True
            time.sleep(2)
        log("consul acls still not set up after 6 minutes, autoscale.py keeps trying")


def main():
    name = sys.argv[1]
    svc = next((s for s in stack.SERVICES if s["name"] == name), None)
    if not svc:
        log("no service " + name)
        return 2
    # several copies (scale, autoscale): each allocation index keeps the pid it runs in logs\nomad-pids, and adopts only a
    # running copy no other index claims
    index = os.environ.get("NOMAD_ALLOC_INDEX", "0")
    claims = os.path.join(stack.LOGS, "nomad-pids")
    os.makedirs(claims, exist_ok=True)
    mine = os.path.join(claims, name + "." + index + ".pid")

    def claimed_by_others():
        out = set()
        for f in os.listdir(claims):
            if f.startswith(name + ".") and f != os.path.basename(mine):
                try:
                    out.add(int(open(os.path.join(claims, f)).read().strip()))
                except (OSError, ValueError):
                    pass
        return out

    def claim(pid):
        with open(mine, "w") as f:
            f.write(str(pid))

    free = [p for p in stack.find_procs(svc["exe"]) if p not in claimed_by_others()]
    if free:
        claim(free[0])
        tied = tie_to_task(free[0])
        log("adopted " + name + " pid " + str(free[0]) + " (copy " + index + ")" + ("" if tied else ", not tied: it would outlive this task"))
        wait_pid(free[0])
        log(name + " pid " + str(free[0]) + " ended")
        return 1
    exe = os.path.join(ROOT, svc["exe"])
    env = dict(os.environ)
    for k in [k for k in env if k.startswith("NOMAD_")]:
        del env[k]  # (the task's own variables include its token-free metadata, the service has no use for them)
    secrets = {}
    if name not in NO_SECRETS:
        # vault answers slowly on a busy machine and the store then returns nothing: without its secrets a service can't
        # register or reach its database, so wait for them, and leave it to nomad to try again rather than start it broken
        for _ in range(12):
            secrets = stack.load_secrets()
            if secrets:
                break
            time.sleep(5)
        if not secrets:
            log("no secrets for " + name + " yet, not starting it")
            return 1
    env.update(stack.service_env(svc, secrets, stack._load_json(stack.ACL_FILE, {})))
    if name.startswith("Roblox."):
        # server gc keeps a heap per core in every process: 28 of them on 8 cores ran the box out of memory and into
        # paging stalls (services frozen for up to 50s, dropped by consul, restarted). workstation gc is plenty for these
        env.setdefault("DOTNET_gcServer", "0")
        env.setdefault("DOTNET_GCConserveMemory", "5")
    with open(os.path.join(stack.LOGS, name + ".log"), "ab") as out, open(os.path.join(stack.LOGS, name + ".err.log"), "ab") as err:
        p = subprocess.Popen([exe] + svc.get("args", []), cwd=os.path.join(ROOT, svc["dir"]), env=env, stdout=out, stderr=err,
                             creationflags=0x08000000)
        claim(p.pid)
        log("started " + name + " pid " + str(p.pid) + " (copy " + index + ")")
        after_start(svc)
        code = p.wait()
    log(name + " pid " + str(p.pid) + " exited " + str(code))
    return code or 1


if __name__ == "__main__":
    sys.exit(main())
