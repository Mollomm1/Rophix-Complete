# Autoscaling for the job "rophix", run by Nomad as the group "autoscaler" (deploy/stack.py internal_tasks).
# Nomad can't measure raw_exec tasks on Windows (its allocation stats are empty), so this measures each service's
# processes itself (CPU time from Windows) and moves the group's count through Nomad's scale api:
#   - target: TARGET of one CPU core per copy (config/rophix.json "autoscaleTarget", default 0.5)
#   - up: as soon as the last minute's average needs more copies (then 2 minutes of quiet)
#   - down: one copy at a time, only after 5 minutes in a row of needing fewer (then 5 minutes of quiet)
#   - within each service's range (stack.py AUTOSCALE, config "autoscale"), never under its scale setting
# Its token (config\nomad-autoscale.token) can read the job and change counts, nothing else.
#
# Also the consul backstop (one box only): a service whose process runs but that consul no longer lists gets
# "No Service Found" from the gateway while nomad shows it healthy. Services put themselves back within 15s
# (Roblox.ServiceDiscovery RunService); one still missing after MISSING_FOR seconds is restarted here.
import ctypes
import json
import math
import os
import sys
import time
import urllib.request
from ctypes import wintypes

DEPLOY = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, DEPLOY)
import stack  # noqa: E402
import nomad  # noqa: E402

SAMPLE = 15          # seconds between measurements
WINDOW = 4           # samples averaged (one minute)
UP_QUIET = 120       # after scaling up
DOWN_QUIET = 300     # after scaling down
DOWN_AFTER = 300     # needing fewer copies for this long before one goes
MISSING_FOR = 240    # consul backstop: running but unlisted this long -> restart it. copies put themselves back within
                     # 15s once a stall is over, a restart on a box that's paging only makes it worse
RESTART_QUIET = 300  # ... then leave it alone this long (it may be slow to start)

_k = ctypes.WinDLL("kernel32", use_last_error=True)
_k.OpenProcess.restype = wintypes.HANDLE
_k.OpenProcess.argtypes = [wintypes.DWORD, wintypes.BOOL, wintypes.DWORD]
_k.GetProcessTimes.argtypes = [wintypes.HANDLE] + [ctypes.POINTER(wintypes.FILETIME)] * 4
_k.CloseHandle.argtypes = [wintypes.HANDLE]


def cpu_seconds(pid):
    h = _k.OpenProcess(0x1000, False, pid)  # PROCESS_QUERY_LIMITED_INFORMATION
    if not h:
        return None
    try:
        c, e, kt, ut = (wintypes.FILETIME() for _ in range(4))
        if not _k.GetProcessTimes(h, ctypes.byref(c), ctypes.byref(e), ctypes.byref(kt), ctypes.byref(ut)):
            return None
        ft = lambda f: (f.dwHighDateTime << 32 | f.dwLowDateTime) / 1e7
        return ft(kt) + ft(ut)
    finally:
        _k.CloseHandle(h)


def token():
    try:
        return open(nomad.AUTOSCALE_TOKEN_FILE, encoding="utf-8").read().strip()
    except OSError:
        return ""


def api(method, path, body=None):
    req = urllib.request.Request(nomad.ADDR + path, method=method, data=None if body is None else json.dumps(body).encode(),
                                 headers={"X-Nomad-Token": token(), "Content-Type": "application/json"})
    with urllib.request.urlopen(req, timeout=10) as r:
        raw = r.read()
        return json.loads(raw) if raw else None


def log(msg):
    stack.log("[autoscale] " + msg)


class ConsulBackstop:
    # restarts services that run but are missing from consul (see the top of this file)

    def __init__(self):
        self.seen = set()          # consul names that have been listed at least once (the gateway never is)
        self.missing_since = {}    # consul name -> when it was first found missing
        self.quiet_until = {}      # consul name -> time
        self.off_said = False

    def listed(self, token):
        req = urllib.request.Request(stack.CONSUL + "/v1/catalog/services", headers={"X-Consul-Token": token})
        with urllib.request.urlopen(req, timeout=5) as r:
            return set(json.loads(r.read() or b"{}"))

    def check(self, counts):
        if stack.CLUSTER:
            return  # consul's catalog is cluster-wide there; which machine's copy is gone can't be told from here
        token = (stack.load_secrets() or {}).get("consulServiceToken")
        if not token:
            if not self.off_said:
                log("consul backstop off: no consul token")
                self.off_said = True
            return
        try:
            names = self.listed(token)  # consul down/unreachable: raises, the whole pass is skipped (nothing restarted)
        except urllib.error.HTTPError as e:
            if e.code != 403:
                raise
            # consul restarted and forgot its acls (dev mode keeps them in memory): put the services' token back,
            # they register again on their own. nothing gets restarted for it
            if stack.consul_acl_heal(stack.load_secrets()):
                log("consul backstop: consul had lost the services' acl token, made it again")
            self.missing_since.clear()
            return
        self.seen |= names
        now = time.time()
        for svc in stack.SERVICES:
            cname = stack.svc_id(svc["name"])
            if cname not in self.seen or cname == "consul":
                continue
            if cname in names or not counts.get(nomad.group_name(svc["name"])):
                self.missing_since.pop(cname, None)  # listed, or scaled to 0 on purpose
                continue
            pids = stack.find_procs(svc["exe"])
            if not pids or now < self.quiet_until.get(cname, 0):
                continue  # not running (nomad's job) or just restarted
            since = self.missing_since.setdefault(cname, now)
            if now - since < MISSING_FOR:
                continue
            failed = stack.kill_pids(pids)
            log("consul backstop: %s runs but has been missing from consul for %ds, restarting it%s"
                % (svc["name"], now - since, " (could not kill " + str(failed) + ")" if failed else ""))
            self.quiet_until[cname] = now + RESTART_QUIET
            self.missing_since.pop(cname, None)


def main():
    target = float(stack.SETTINGS.get("autoscaleTarget", 0.5))
    last_cpu = {}               # pid -> (cpu seconds, at)
    history = {}                # service -> recent cores used, all copies together
    quiet_until = {}            # service -> time
    fewer_since = {}            # service -> when it first needed fewer copies
    log("up: target %.2f core per copy" % target)
    backstop = ConsulBackstop()
    while True:
        try:
            counts = {tg["Name"]: tg["Count"] for tg in api("GET", "/v1/job/rophix")["TaskGroups"]}
            backstop.check(counts)
        except Exception as e:
            log("consul backstop pass failed: " + str(e))
        try:
            ranges = stack.autoscale_settings()
            scales = stack.load_scales()
            counts = {tg["Name"]: tg["Count"] for tg in api("GET", "/v1/job/rophix")["TaskGroups"]}
            deploying = (api("GET", "/v1/job/rophix/deployment") or {}).get("Status") == "running"  # nomad refuses to scale meanwhile
            now = time.time()
            for svc in stack.SERVICES:
                name = svc["name"]
                if name not in ranges:
                    continue
                cores = 0.0
                for pid in stack.find_procs(svc["exe"]):
                    s = cpu_seconds(pid)
                    if s is None:
                        continue
                    prev = last_cpu.get(pid)
                    last_cpu[pid] = (s, now)
                    if prev and now > prev[1]:
                        cores += max(0.0, s - prev[0]) / (now - prev[1])
                h = history.setdefault(name, [])
                h.append(cores)
                del h[:-WINDOW]
                if len(h) < WINDOW:
                    continue
                group = nomad.group_name(name)
                have = counts.get(group, 0)
                if not have:
                    continue  # scaled to 0 on purpose, or another machine's
                lo = max(ranges[name]["min"], stack.want_count(svc, scales))
                hi = max(lo, ranges[name]["max"])
                avg = sum(h) / len(h)
                need = min(hi, max(lo, math.ceil(avg / target) if avg > 0 else lo))
                if now < quiet_until.get(name, 0) or deploying:
                    continue
                if need > have:
                    fewer_since.pop(name, None)
                    move = need
                elif need < have:
                    since = fewer_since.setdefault(name, now)
                    if now - since < DOWN_AFTER:
                        continue
                    move = have - 1
                else:
                    fewer_since.pop(name, None)
                    continue
                msg = "%s %d -> %d copies (%.2f cores over the last minute, target %.2f each)" % (name, have, move, avg, target)
                api("POST", "/v1/job/rophix/scale", {"Count": move, "Target": {"Group": group}, "Message": msg})
                log(msg)
                quiet_until[name] = now + (UP_QUIET if move > have else DOWN_QUIET)
                fewer_since.pop(name, None)
            for pid in [p for p, (_, at) in last_cpu.items() if now - at > 5 * SAMPLE]:
                del last_cpu[pid]  # gone processes
        except Exception as e:
            log("pass failed: " + str(e))
        time.sleep(SAMPLE)


if __name__ == "__main__":
    main()
