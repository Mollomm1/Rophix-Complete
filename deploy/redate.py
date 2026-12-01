# re-dates every stored roblox import to the version a 2021 client loaded: roblox's newest version uploaded by the end
# of 2021, under roblox's version number. every other stored version of that asset is deleted (and its file, when no
# other asset uses it). assets made after 2021 get their latest version, assets roblox no longer serves keep what's
# stored, images / sounds / meshes / videos are skipped (roblox never versions them).
#
# runs inside the admin service, started from here only (there is no panel button). on the vault machine, admin terminal:
#   py deploy\redate.py start [--from ID] [--yes]   start a pass (--from resumes below that asset id)
#   py deploy\redate.py status [--lines N]          counts, resume id, last log lines
#   py deploy\redate.py watch                       follow the log until the pass ends (ctrl+c only stops watching)
#   py deploy\redate.py stop                        stop after the assets in flight
#
# needs admin rebuilt with the re-date code and deploy/internal-acl.json letting admin take its own key
# (callers.admin has "admin"); admin picks that up on its next restart.
import argparse
import json
import os
import sys
import time
import urllib.error
import urllib.request

DEPLOY = os.path.dirname(os.path.abspath(__file__))
if DEPLOY not in sys.path:
    sys.path.insert(0, DEPLOY)
import secretstore  # noqa: E402


def admin_key():
    if secretstore.vault_role() != "watchdog":
        sys.exit("run this on the vault machine, a joined node can't read admin's key")
    try:
        doc = secretstore.load()
    except Exception as e:  # sealed vault, config\ not readable from this account
        sys.exit("secrets unavailable (" + str(e) + "), run from an admin terminal")
    key = (doc or {}).get("internalKeys", {}).get("admin")
    if not key:
        sys.exit("secrets unavailable or admin has no internal key (vault down or sealed? not an admin terminal?)")
    return key, doc.get("consulServiceToken", "")


def admin_base(consul_token):
    # a passing admin copy from consul, http (single node: no internal tls)
    req = urllib.request.Request("http://127.0.0.1:8500/v1/health/service/admin?passing=true", headers={"X-Consul-Token": consul_token})
    try:
        with urllib.request.urlopen(req, timeout=5) as r:
            rows = json.loads(r.read() or b"[]")
    except Exception as e:
        sys.exit("consul didn't answer (" + str(e) + ")")
    if not rows:
        sys.exit("admin isn't running (no passing copy in consul)")
    svc = rows[0]["Service"]
    return "http://" + (svc.get("Address") or rows[0]["Node"].get("Address") or "127.0.0.1") + ":" + str(svc["Port"])


def call(method, path, body=None):
    key, token = admin_key()
    req = urllib.request.Request(admin_base(token) + path, method=method, data=None if body is None else json.dumps(body).encode(),
                                 headers={"X-Internal-Key": key, "Content-Type": "application/json"})
    try:
        with urllib.request.urlopen(req, timeout=30) as r:
            return r.status, json.loads(r.read() or b"{}")
    except urllib.error.HTTPError as e:
        try:
            data = json.loads(e.read() or b"{}")
        except ValueError:
            data = {}
        if e.code == 403:
            sys.exit("admin refused its own key: rebuild admin with the re-date code and restart it so it reads "
                     "deploy/internal-acl.json (callers.admin must list \"admin\")")
        if e.code == 404 and path.startswith("/i1/import/redate") and method == "POST":
            sys.exit("admin has no re-date endpoint yet, rebuild it (py deploy\\stack.py rebuild admin)")
        return e.code, data


def err(data):
    return "; ".join(x.get("message", "") for x in data.get("errors", [])) or json.dumps(data)


def show(s, lines=True):
    print("pass %s: %s | %d re-dated, %d already right, %d failed%s" % (
        s["id"], s["state"].lower(), s["redated"], s["unchanged"], s["failed"],
        " | resume with --from %d" % s["resumeBelow"] if s.get("resumeBelow") else ""))
    if lines:
        for l in s.get("log") or []:
            print("  " + l)


def cmd_start(a):
    if not a.yes:
        print("every stored roblox import is replaced by roblox's newest version from 2021 or earlier, and its other")
        print("stored versions are deleted" + (" (below id %d)" % a.from_id if a.from_id else "") + ". this runs for hours.")
        if input("type redate to start: ").strip().lower() != "redate":
            sys.exit("not started")
    st, data = call("POST", "/i1/import/redate", {"fromId": a.from_id})
    if st != 200:
        sys.exit("not started: " + err(data))
    print("started pass " + data["id"] + ", following its log (ctrl+c stops watching, not the pass)")
    watch()


def watch():
    seen = []
    try:
        while True:
            st, s = call("GET", "/i1/import/redate?lines=300")
            if st != 200:
                sys.exit(err(s))
            log = s.get("log") or []
            # print what's new since the last poll (the tail window slides, match on the last line we printed)
            start = 0
            if seen:
                for i in range(len(log) - 1, -1, -1):
                    if log[i] == seen[-1]:
                        start = i + 1
                        break
            for l in log[start:]:
                print(l)
            if log:
                seen = log
            if s["state"] not in ("Queued", "Running"):
                show(s, lines=False)
                return
            time.sleep(5)
    except KeyboardInterrupt:
        print("\nstopped watching, the pass keeps going (py deploy\\redate.py status / stop)")


def cmd_status(a):
    st, s = call("GET", "/i1/import/redate?lines=%d" % a.lines)
    if st != 200:
        sys.exit(err(s))
    show(s)


def cmd_stop(a):
    st, s = call("POST", "/i1/import/redate/stop")
    if st != 200:
        sys.exit(err(s))
    print("stopping after the assets in flight")
    show(s, lines=False)


def main():
    p = argparse.ArgumentParser(description="re-date roblox imports to their 2021 versions (runs inside admin)")
    sub = p.add_subparsers(dest="cmd", required=True)
    s = sub.add_parser("start")
    s.add_argument("--from", dest="from_id", type=int, default=None, help="resume below this asset id")
    s.add_argument("--yes", action="store_true", help="skip the confirmation")
    st = sub.add_parser("status")
    st.add_argument("--lines", type=int, default=40)
    sub.add_parser("watch")
    sub.add_parser("stop")
    a = p.parse_args()
    {"start": cmd_start, "status": cmd_status, "watch": lambda _: watch(), "stop": cmd_stop}[a.cmd](a)


if __name__ == "__main__":
    main()
