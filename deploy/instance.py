# A second ROPHIX stack on this machine, next to prod: staging. Same code, its own folder, domain, ports, databases,
# redis, vault, consul, nomad and startup task, so it can run at the same time and break without touching prod.
#
# Run from the PROD folder (it copies from where it lives):
#   py deploy\instance.py create staging --dir C:\ROPHIX\rophix-staging --domain rophx.test     (admin: folder rights)
#   py deploy\instance.py sync   --dir C:\ROPHIX\rophix-staging      prod's current code -> staging, domain swapped
#   py deploy\instance.py build  --dir C:\ROPHIX\rophix-staging [service]   build staging's services (low priority, one at a time)
#   py deploy\instance.py ca     --dir C:\ROPHIX\rophix-staging      local CA + wildcard cert, CA trusted on this machine (admin)
#   py deploy\instance.py hosts  --dir C:\ROPHIX\rophix-staging      every staging hostname -> 127.0.0.1 in the hosts file (admin)
#   py deploy\instance.py apache --dir C:\ROPHIX\rophix-staging      vhosts for the staging domain -> its gateway (admin)
#   py deploy\instance.py ports  --dir C:\ROPHIX\rophix-staging      what it listens on, and whether those ports are free
#   py deploy\instance.py sqlgrant --dir C:\ROPHIX\rophix-staging   the service account into its databases (if it first ran as you)
#   py deploy\instance.py webclient --dir C:\ROPHIX\rophix-staging   play.<staging domain>: prod's engine, domain swapped, relay on (admin)
#   py deploy\instance.py bootstrapper --dir C:\ROPHIX\rophix-staging   "Rophix Player - staging" launchers + its setup cdn (admin)
#   py deploy\instance.py rcc --dir C:\ROPHIX\rophix-staging         its rcc builds: domain swapped in RCCService.exe, local CA in ssl\cacert.pem (admin)
#
# Everything after create runs in the staging folder with its own copy of the deploy tools, which read its
# config\rophix.json: py deploy\rophix.py init, py deploy\stack.py start/status/rebuild..., deploy\boot-task.ps1 -Account rophix-svc.
# deploy\README.md "A second stack on one machine" has the whole walkthrough.
import argparse
import ctypes
import json
import os
import re
import shutil
import socket
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import cluster  # noqa: E402

PROD = os.path.dirname(HERE)  # the folder this copy of the tool lives in (run it from prod)

# a staging instance's ports: clear of prod's and of each other, above nomad's executor plugin range (14000-25000: both
# agents' executors take loopback ports there) and below the windows ephemeral range (49152+), except the arbiter family,
# which sits under prod's (the arbiter skips ports already bound anyway). vault's cluster port is its port + 1
STAGING_PORTS = {
    "nomad": 34646, "consul": 28500, "consulDns": 28600, "consulServer": 28300, "consulSerfLan": 28301, "consulSerfWan": 28302,
    "consulGrpc": 28502, "consulGrpcTls": 28503, "vault": 28200, "gateway": 35000,
    "seaweedMaster": 29333, "seaweedVolume": 28080, "seaweedFiler": 28888, "seaweedS3": 28333,
    "redis": 36379, "arbiter": 63990, "rccBase": 63989, "gameSoapBase": 63000, "gameUdpBase": 53700,
    "relay": 36420, "relayIngress": 28443,
}

# never copied from prod: build output, wherever it is (robocopy /XD with a bare name matches at any depth)
SKIP_DIRS = [".git", "node_modules", "bin", "obj", "dist", "__pycache__"]
# per-stack state and secrets: the top-level folders only (a bare "config" also dropped RCC's
# ExtraContent\...\UIBlox\Core\Config, and RCC then quits at startup)
SKIP_TOP = ["logs", "config", "bins", "build-staging", ".claude"]
# data that staging owns after create (flags edited in its own panel, its own rcc builds)
SKIP_ON_SYNC = [os.path.join("Roblox", "src", "services", "Roblox.ClientSettings", "Data"), os.path.join("arbiter", "RCC")]
SHARED_NODE_MODULES = ["frontend", "admin-panel", "relay"]  # junctions to prod's: builds only read them

MEMURAI = os.path.join(os.environ.get("ProgramFiles", r"C:\Program Files"), "Memurai")
APACHE = r"C:\Apache24"


def say(*a):
    print("[instance]", *a, flush=True)


def is_admin():
    try:
        return bool(ctypes.windll.shell32.IsUserAnAdmin())
    except Exception:
        return False


def need_admin(what):
    if not is_admin():
        raise SystemExit(what + " needs an elevated (admin) terminal")


def read_json(p, default=None):
    try:
        with open(p, encoding="utf-8-sig") as f:
            return json.load(f)
    except (OSError, ValueError):
        return default if default is not None else {}


def settings_of(root):
    return read_json(os.path.join(root, "config", "rophix.json"))


def staging_root(a):
    root = os.path.abspath(a.dir)
    if os.path.normcase(root) == os.path.normcase(PROD):
        raise SystemExit("--dir is this folder (prod). Give the staging folder.")
    return root


def need_instance(root):
    st = settings_of(root)
    if not st.get("instance"):
        raise SystemExit(root + " is not an instance (no config\\rophix.json \"instance\"). Run create first.")
    return st


def port_busy(port):
    for host in ("127.0.0.1", "0.0.0.0"):
        s = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
        try:
            s.bind((host, port))
        except OSError:
            return True
        finally:
            s.close()
    return False


def all_ports(pt):
    # every tcp port a stack binds, named (nomad rpc/serf and seaweed grpc are derived)
    out = dict(pt)
    out.update({"nomadRpc": pt["nomad"] + 1, "nomadSerf": pt["nomad"] + 2, "vaultCluster": pt["vault"] + 1})
    for k in ("seaweedMaster", "seaweedVolume", "seaweedFiler", "seaweedS3"):
        out[k + "Grpc"] = pt[k] + 10000
    out.pop("gameUdpBase", None)  # udp, a range
    out.pop("rccBase", None)      # a range start the arbiter walks up from
    out.pop("gameSoapBase", None)
    return out


def need_prod(what):
    # create and sync copy from the folder this tool lives in: that has to be prod
    if settings_of(PROD).get("instance"):
        raise SystemExit(what + " runs from the prod folder (this one is instance %s)" % settings_of(PROD)["instance"])


def check_ports(pt, label):
    # prod never has "instance"/"ports": its ports are the defaults (also when this runs from a staging folder)
    me = settings_of(PROD)
    prod = all_ports(cluster.ports({} if me.get("instance") else me))
    mine = all_ports(pt)
    clash = sorted("%s %d (prod's %s)" % (k, v, pk) for k, v in mine.items() for pk, pv in prod.items() if v == pv)
    seen, dup = {}, []
    for k, v in mine.items():
        if v in seen:
            dup.append("%s and %s both %d" % (seen[v], k, v))
        seen[v] = k
    if clash or dup:
        raise SystemExit("port clash: " + "; ".join(clash + dup))
    busy = [k + " " + str(v) for k, v in sorted(mine.items(), key=lambda x: x[1]) if port_busy(v)]
    if busy:
        say(label + ": in use right now: " + ", ".join(busy) + (" (fine if this instance is running)" if label == "check" else ""))
    return busy


# ---- copying

def robocopy(src, dst, extra):
    xd = [os.path.join(src, d) for d in SKIP_TOP] + [os.path.join(src, d) if os.sep in d else d for d in extra]
    r = subprocess.run(["robocopy", src, dst, "/MIR", "/R:2", "/W:1", "/NFL", "/NDL", "/NJH", "/NJS", "/NP", "/MT:8",
                        "/XD", *SKIP_DIRS, *xd, "/XF", ".git", "*.pyc"], capture_output=True, text=True)
    # (robocopy can exit 0 on "Access is denied" for a whole folder: read its ERROR lines too)
    errors = [l.strip() for l in (r.stdout + r.stderr).splitlines() if " ERROR " in l]
    if r.returncode >= 8 or errors:
        raise SystemExit("robocopy failed (%d): %s" % (r.returncode, "\n".join(errors[:6]) or (r.stdout + r.stderr).strip()[-800:])
                         + "\n(the staging folder is writable from an elevated terminal only)")


def junction(link, target):
    if os.path.exists(link) or not os.path.isdir(target):
        return
    subprocess.run(["cmd", "/c", "mklink", "/J", link, target], capture_output=True, text=True)


def copy_source(root, first):
    say("copying prod's code (%s -> %s)" % (PROD, root))
    # robocopy /MIR purges what isn't in prod, but never inside an excluded folder: staging's config, logs, bins, its
    # flag data and its rcc builds stay
    robocopy(PROD, root, [] if first else SKIP_ON_SYNC)
    for d in SHARED_NODE_MODULES:
        junction(os.path.join(root, d, "node_modules"), os.path.join(PROD, d, "node_modules"))


def set_domain(root, old, new):
    r = subprocess.run([sys.executable, "-I", os.path.join(root, "deploy", "rophix.py"), "set-domain", new, "--old", old],
                       capture_output=True, text=True, cwd=root)
    print((r.stdout + r.stderr).strip())
    if r.returncode:
        raise SystemExit("set-domain failed")


def copy_bins(root):
    for name, files in (("consul", ["consul.exe"]), ("nomad", ["nomad.exe"]), ("vault", ["vault.exe"]), ("seaweed", ["weed.exe"]),
                        ("relay", ["rophix-relay.exe"])):
        d = os.path.join(root, "bins", name)
        os.makedirs(d, exist_ok=True)
        for f in files:  # only the program: prod's data next to it (seaweed volumes, nomad state) stays prod's
            src = os.path.join(PROD, "bins", name, f)
            if os.path.exists(src) and not os.path.exists(os.path.join(d, f)):
                shutil.copy2(src, d)
    d = os.path.join(root, "bins", "redis")
    os.makedirs(d, exist_ok=True)
    if os.path.isdir(MEMURAI):
        for f in os.listdir(MEMURAI):
            if f.lower().endswith((".exe", ".dll")) or f.lower().startswith("memurai-license"):
                if not os.path.exists(os.path.join(d, f)):
                    shutil.copy2(os.path.join(MEMURAI, f), d)
    else:
        say("WARNING: no Memurai in " + MEMURAI + ": put a redis-server compatible memurai.exe in bins\\redis yourself")


def grant(root, account):
    # like install.ps1: code read + run, state folders modify. nothing about the account itself changes
    if not account:
        return
    subprocess.run(["icacls", root, "/grant", account + ":(OI)(CI)RX", "/T", "/Q"], capture_output=True)
    for w in ("logs", "config", r"bins\seaweed", r"bins\consul", r"bins\vault", r"bins\nomad", r"bins\redis",
              r"Roblox\src\services\Roblox.ClientSettings\Data", r"Roblox\src\services\Roblox.Admin\wwwroot", "arbiter"):
        p = os.path.join(root, w)
        os.makedirs(p, exist_ok=True) if w in ("logs", "config") else None
        if os.path.exists(p):
            subprocess.run(["icacls", p, "/grant", account + ":(OI)(CI)M", "/T", "/Q"], capture_output=True)


# ---- commands

def cmd_create(a):
    need_admin("create (it sets folder rights for the service account)")
    need_prod("create")
    root = staging_root(a)
    name = a.name.strip().lower()
    if not re.fullmatch(r"[a-z][a-z0-9-]{1,20}", name):
        raise SystemExit("instance name: letters, digits, dashes")
    prod = settings_of(PROD)
    if prod.get("cluster"):
        raise SystemExit("prod is a cluster; instances are for one machine")
    if prod.get("instance"):
        raise SystemExit("run this from the prod folder, not from an instance")
    old, new = prod.get("domain", "rophix.lol"), a.domain.strip().lower()
    if new == old:
        raise SystemExit("staging needs its own domain")
    if len(new) != len(old):
        say("note: %s is %d characters, %s is %d: the patched client needs the same length" % (new, len(new), old, len(old)))
    if os.path.exists(os.path.join(root, "config", "rophix.json")):
        raise SystemExit(root + " already has a config. Use sync to update its code.")
    pt = dict(STAGING_PORTS)
    for kv in a.port or []:
        k, v = kv.split("=", 1)
        if k not in pt:
            raise SystemExit("unknown port " + k + " (" + ", ".join(pt) + ")")
        pt[k] = int(v)
    check_ports(pt, "create")

    os.makedirs(root, exist_ok=True)
    copy_source(root, first=True)
    copy_bins(root)
    os.makedirs(os.path.join(root, "config"), exist_ok=True)
    os.makedirs(os.path.join(root, "logs"), exist_ok=True)
    st = {
        "instance": name,
        "serviceAccount": prod.get("serviceAccount", ""),
        "domain": old,  # set-domain below moves it
        "siteName": prod.get("siteName", "ROPHIX") + " " + name.capitalize(),
        "environment": prod.get("environment", "Production"),
        "arbiterDir": prod.get("arbiterDir", "arbiter"),
        "adminAllowedNetworks": prod.get("adminAllowedNetworks", []),
        "ownerUserIds": [1],
        "ports": pt,
        "sqlDatabasePrefix": name + "_",
        "autoscale": False,  # one copy of everything: staging shares the box with prod
        # no rcc kept warm or game servers prestarted: they start when asked (prod's arbiter keeps 2 + 2 running).
        # per service env, change freely
        "env": {"arbiter": {"Arbiter__MinWarm": "0", "Arbiter__MaxRcc": "2", "GameServers__Prestart": "0", "GameServers__Max": "4"}},
    }
    with open(os.path.join(root, "config", "rophix.json"), "w", encoding="utf-8") as f:
        json.dump(st, f, indent=2)
    # not started by default: the discord bot (one token = one connection, prod's) and the web client relay
    with open(os.path.join(root, "logs", "scales.json"), "w", encoding="utf-8") as f:
        json.dump({"Roblox.Discord": 0, "relay": 0}, f)
    set_domain(root, old, new)
    grant(root, prod.get("serviceAccount", ""))
    say("instance %s made in %s (%s). Next, in that folder:" % (name, root, new))
    for line in ("py deploy\\rophix.py init                      its own vault, secrets and redis config",
                 "py deploy\\instance.py build --dir .  (from prod: py deploy\\instance.py build --dir %s)" % root,
                 "powershell -File deploy\\boot-task.ps1 -Account %s   (admin; also re-stores the password in prod's task)" % (prod.get("serviceAccount", "rophix-svc").split("\\")[-1]),
                 "py deploy\\stack.py start",
                 "py deploy\\rophix.py rcc-key-from-registry",
                 "and from prod (admin): py deploy\\instance.py ca / hosts / apache --dir " + root):
        print("    " + line)


def cmd_sync(a):
    need_prod("sync")
    need_admin("sync (the staging folder is admin-writable only)")
    root = staging_root(a)
    st = need_instance(root)
    old = settings_of(PROD).get("domain", "rophix.lol")
    copy_source(root, first=False)
    set_domain(root, old, st["domain"])
    say("synced. Changed services need a rebuild in staging: py deploy\\stack.py rebuild <service> (in %s)" % root)


def dotnet_targets(root, st):
    sys.path.insert(0, os.path.join(root, "deploy"))
    out = []
    services = os.path.join(root, "Roblox", "src", "services")
    for n in sorted(os.listdir(services)):
        proj = os.path.join(services, n, n + ".csproj")
        if os.path.exists(proj):
            out.append((n, proj))
    arb = os.path.join(root, st.get("arbiterDir", "arbiter"), "rophix-arbiter.csproj")
    if os.path.exists(arb):
        out.append(("arbiter", arb))
    return out


def cmd_build(a):
    root = os.path.abspath(a.dir)
    st = need_instance(root)
    targets = [t for t in dotnet_targets(root, st) if not a.service or a.service.lower() in t[0].lower()]
    if not targets:
        raise SystemExit("nothing matches " + str(a.service))
    running = subprocess.run([sys.executable, "-I", os.path.join(root, "deploy", "stack.py"), "status"], capture_output=True, text=True, cwd=root)
    if "nomad: UP" in running.stdout:
        raise SystemExit("staging is running: rebuild one service at a time there (py deploy\\stack.py rebuild <name>), or stop it first")
    for name, proj in targets:
        say("building " + name + " (low priority)")
        r = subprocess.run(["dotnet", "build", proj, "-c", "Debug", "-v", "q", "-nologo", "-p:UseAppHost=true"],
                           capture_output=True, text=True, creationflags=0x00004000)
        if r.returncode:
            errs = sorted({l.strip() for l in (r.stdout + r.stderr).splitlines() if " error " in l})
            raise SystemExit(name + " failed:\n  " + "\n  ".join(errs[:8]))
    if not a.service:
        for d, cmd in (("frontend", ["npm", "run", "build"]), ("admin-panel", ["npm", "run", "build"])):
            if os.path.isdir(os.path.join(root, d)):
                say("building " + d)
                r = subprocess.run(cmd, cwd=os.path.join(root, d), capture_output=True, text=True, shell=True, creationflags=0x00004000)
                if r.returncode:
                    raise SystemExit(d + " build failed:\n" + (r.stdout + r.stderr)[-1500:])
    say("built")


def hostnames(root, domain):
    # every name the gateway answers to (its routes), plus the ones apache serves itself
    names = {domain, "www." + domain, "play." + domain, "relay." + domain, "admin." + domain, "setup." + domain}

    def walk(o):
        if isinstance(o, dict):
            for k, v in o.items():
                if k == "Hosts" and isinstance(v, list):
                    names.update(h.lower() for h in v if isinstance(h, str))
                else:
                    walk(v)
        elif isinstance(o, list):
            for x in o:
                walk(x)
    walk(read_json(os.path.join(root, "Roblox", "src", "services", "Roblox.Gateway", "appsettings.json")))
    return sorted(n for n in names if n == domain or n.endswith("." + domain))


def certs_dir(root):
    # the CA (its key never leaves here: config\ is locked to admins + the service account)
    return os.path.join(root, "config", "certs")


def served_dir(st):
    # what apache reads, next to prod's C:\certs\rophix (apache may run as LocalService, which can't open config\)
    return os.path.join(os.path.splitdrive(APACHE)[0] + "\\", "certs", "rophix-" + st["instance"])


def openssl():
    exe = os.path.join(APACHE, "bin", "openssl.exe")
    if not os.path.exists(exe):
        raise SystemExit("no " + exe + " (Apache Lounge ships it)")
    return exe


def cmd_ca(a):
    need_admin("ca (it trusts the CA on this machine)")
    root = os.path.abspath(a.dir)
    st = need_instance(root)
    domain = st["domain"]
    d = certs_dir(root)
    os.makedirs(d, exist_ok=True)
    ossl = openssl()
    env = dict(os.environ, OPENSSL_CONF=os.path.join(APACHE, "conf", "openssl.cnf"))
    ca_key, ca_pem = os.path.join(d, "ca.key"), os.path.join(d, "ca.pem")

    def run(*args):
        r = subprocess.run([ossl, *args], capture_output=True, text=True, env=env, cwd=d)
        if r.returncode:
            raise SystemExit("openssl " + args[0] + " failed: " + (r.stdout + r.stderr).strip()[-600:])

    if not os.path.exists(ca_pem):
        say("making the local CA")
        run("req", "-x509", "-newkey", "rsa:3072", "-nodes", "-keyout", ca_key, "-out", ca_pem, "-days", "3650", "-sha256",
            "-subj", "/CN=ROPHIX %s local CA" % st["instance"],
            "-addext", "basicConstraints=critical,CA:TRUE,pathlen:0", "-addext", "keyUsage=critical,keyCertSign,cRLSign",
            # it can only ever vouch for the staging domain, whatever else it gets asked to sign
            "-addext", "nameConstraints=critical,permitted;DNS:%s,permitted;DNS:.%s" % (domain, domain))
    # every wildcard level the gateway uses (*.api.<domain>, *.api.w.<domain>, ...)
    sans = {domain, "*." + domain}
    for h in hostnames(root, domain):
        parts = h.split(".")
        if len(parts) > len(domain.split(".")) + 1:
            sans.add("*." + ".".join(parts[1:]))
    cnf = os.path.join(d, "leaf.cnf")
    with open(cnf, "w", encoding="ascii") as f:
        f.write("[req]\ndistinguished_name=dn\nprompt=no\n[dn]\nCN=%s\n[ext]\nsubjectAltName=%s\nbasicConstraints=CA:FALSE\n"
                "keyUsage=critical,digitalSignature,keyEncipherment\nextendedKeyUsage=serverAuth\n"
                % (domain, ",".join("DNS:" + s for s in sorted(sans))))
    say("issuing the %s certificate (%s)" % (domain, ", ".join(sorted(sans))))
    run("req", "-new", "-newkey", "rsa:2048", "-nodes", "-keyout", "key.pem", "-out", "leaf.csr", "-config", cnf)
    run("x509", "-req", "-in", "leaf.csr", "-CA", ca_pem, "-CAkey", ca_key, "-CAcreateserial", "-out", "cert.pem",
        "-days", "397", "-sha256", "-extfile", cnf, "-extensions", "ext")
    out = served_dir(st)
    os.makedirs(out, exist_ok=True)
    with open(os.path.join(out, "fullchain.pem"), "w", encoding="ascii") as f:
        f.write(open(os.path.join(d, "cert.pem")).read() + open(ca_pem).read())
    shutil.copyfile(os.path.join(d, "key.pem"), os.path.join(out, "key.pem"))
    os.remove(os.path.join(d, "key.pem"))
    say("certificate for apache in " + out)
    r = subprocess.run(["certutil", "-addstore", "-f", "Root", ca_pem], capture_output=True, text=True)
    say("CA trusted on this machine (Trusted Root store)" if r.returncode == 0 else "could not trust the CA: " + r.stdout.strip()[-300:])
    say("other PCs that should reach staging: import %s as a trusted root there, and add the hosts lines" % ca_pem)
    say("Firefox keeps its own store: set security.enterprise_roots.enabled = true, or import ca.pem there")
    if not settings_of(PROD).get("instance"):
        patch_rcc(root, st, settings_of(PROD).get("domain", "rophix.lol"))  # rcc trusts only its own bundle


HOSTS = os.path.join(os.environ.get("SystemRoot", r"C:\Windows"), "System32", "drivers", "etc", "hosts")


def cmd_hosts(a):
    root = os.path.abspath(a.dir)
    st = need_instance(root)
    names = hostnames(root, st["domain"])
    begin, end = "# >>> rophix %s (deploy/instance.py hosts)" % st["instance"], "# <<< rophix %s" % st["instance"]
    block = [begin] + ["127.0.0.1 " + n for n in names] + [end]
    if a.print:
        print("\n".join(block))
        return
    need_admin("hosts")
    text = open(HOSTS, encoding="utf-8", errors="replace").read()
    text = re.sub(re.escape(begin) + r".*?" + re.escape(end) + r"\r?\n?", "", text, flags=re.S)
    text = text.rstrip("\r\n") + "\r\n" + "\r\n".join(block) + "\r\n"
    shutil.copy2(HOSTS, HOSTS + ".bak-rophix")
    with open(HOSTS, "w", encoding="utf-8", newline="") as f:
        f.write(text)
    subprocess.run(["ipconfig", "/flushdns"], capture_output=True)
    say("%d names -> 127.0.0.1 in %s (backup: hosts.bak-rophix)" % (len(names), HOSTS))


PLAY_SRC = os.path.join(APACHE, "htdocs", "play")  # prod's web client (deploy/play/sync.sh)


def play_dir(st):
    return os.path.join(APACHE, "htdocs", "play-" + st["instance"])


def set_scale(root, name, n):
    p = os.path.join(root, "logs", "scales.json")
    sc = read_json(p)
    if n == 1:
        sc.pop(name, None)  # 1 is the default
    else:
        sc[name] = n
    with open(p, "w", encoding="utf-8") as f:
        json.dump(sc, f)


def cmd_webclient(a):
    # play.<staging domain> + its relay: prod's engine with the domain swapped in its bytes (same length, nothing moves),
    # staging's own page (deploy/play/site after set-domain), the relay switched on
    need_prod("webclient")
    need_admin("webclient (it writes Apache's htdocs)")
    root = os.path.abspath(a.dir)
    st = need_instance(root)
    old, new = settings_of(PROD).get("domain", "rophix.lol").encode(), st["domain"].encode()
    if len(old) != len(new):
        raise SystemExit("the engine is patched in place: %s must be as long as %s" % (new.decode(), old.decode()))
    if not os.path.isdir(PLAY_SRC):
        raise SystemExit("no " + PLAY_SRC + " (prod's web client): run deploy/play/sync.sh in prod first")
    out = play_dir(st)
    tmp = out + ".new"
    shutil.rmtree(tmp, ignore_errors=True)
    say("copying prod's web client engine (about 500 MB)")
    site = os.path.join(root, "deploy", "play", "site")
    ours = set(os.listdir(site))
    total = 0
    for dp, dns, fns in os.walk(PLAY_SRC):
        rel = os.path.relpath(dp, PLAY_SRC)
        os.makedirs(os.path.join(tmp, rel), exist_ok=True)
        for fn in fns:
            if fn.endswith(".br") or (rel == "." and fn in ours):
                continue  # no brotli copies (loopback is fast; they would be stale), the page comes from staging
            data = open(os.path.join(dp, fn), "rb").read()
            n = data.count(old)
            if n:
                data = data.replace(old, new)
                total += n
                say("  %s: %d x %s -> %s" % (os.path.join(rel, fn), n, old.decode(), new.decode()))
            with open(os.path.join(tmp, rel, fn), "wb") as f:
                f.write(data)
    for fn in ours:
        shutil.copy2(os.path.join(site, fn), tmp)
    if not total:
        say("WARNING: the engine never mentions " + old.decode() + ": it may still point at prod")
    shutil.rmtree(out, ignore_errors=True)
    os.replace(tmp, out)
    set_scale(root, "relay", 1)
    say("web client in %s, relay on (staging's logs\\scales.json)" % out)
    r = subprocess.run([sys.executable, "-I", os.path.join(root, "deploy", "stack.py"), "status"], capture_output=True, text=True, cwd=root)
    if "nomad: UP" in r.stdout:
        subprocess.run([sys.executable, "-I", os.path.join(root, "deploy", "stack.py"), "deploy"], cwd=root)
    else:
        say("staging isn't running: the relay starts with it (py deploy\\stack.py start in " + root + ")")
    say("now the vhosts: py deploy\\instance.py apache --dir %s, then httpd -k restart" % root)


def webclient_vhosts(root, st, pt):
    # play.<domain>, relay.<domain> and the relay's PROXY ingress, taken from this instance's own copy of prod's
    # template (deploy/apache/rophix.conf, its domain already swapped), moved onto this instance's ports and files
    tpl = open(os.path.join(root, "deploy", "apache", "rophix.conf"), encoding="utf-8").read()
    dom, inst = re.escape(st["domain"]), st["instance"]
    blocks = []
    for name in ("play\\." + dom, "relay\\." + dom):
        m = re.search(r"<VirtualHost \*:443>\s*\n\s*ServerName " + name + r"\s*\n.*?</VirtualHost>", tpl, re.S)
        if not m:
            raise SystemExit("deploy/apache/rophix.conf has no vhost for " + name.replace("\\", ""))
        blocks.append(m.group(0))
    m = re.search(r"Listen 127\.0\.0\.1:\d+\s*\n<VirtualHost 127\.0\.0\.1:\d+>.*?</VirtualHost>", tpl, re.S)
    if not m:
        raise SystemExit("deploy/apache/rophix.conf has no relay ingress vhost")
    blocks.append(m.group(0))
    local = "    # this machine only, like the rest of %s\n    <Location />\n        Require ip 127.0.0.1 ::1\n    </Location>\n" % inst
    blocks[0] = blocks[0].replace("</VirtualHost>", local + "</VirtualHost>")
    blocks[1] = blocks[1].replace("</VirtualHost>", local + "</VirtualHost>")
    text = "\n\n".join(blocks)
    play = play_dir(st).replace("\\", "/")
    for a, b in (("C:/certs/rophix/", served_dir(st).replace("\\", "/") + "/"),
                 ("C:/Apache24/htdocs/play", play),
                 ("rophix-play-sizes.conf", "rophix-play-sizes-%s.conf" % inst),
                 ("127.0.0.1:6420", "127.0.0.1:%d" % pt["relay"]),
                 ("127.0.0.1:8443", "127.0.0.1:%d" % pt["relayIngress"]),
                 ("127.0.0.1:5000", "127.0.0.1:%d" % pt["gateway"]),
                 ('"logs/rophix-', '"logs/rophix-%s-' % inst)):
        text = text.replace(a, b)
    for bad in (":6420", ":8443", ":5000", "C:/certs/rophix/"):
        if bad in text:
            raise SystemExit("the web client vhosts still mention prod's " + bad + ": update webclient_vhosts")
    return ("# --- web client (deploy/instance.py webclient): play + relay + the relay's PROXY ingress, above the wildcard vhosts\n"
            + text + "\n\n")


def cmd_apache(a):
    root = os.path.abspath(a.dir)
    st = need_instance(root)
    domain, pt = st["domain"], cluster.ports(st)
    d = served_dir(st).replace("\\", "/")
    if not os.path.exists(os.path.join(served_dir(st), "fullchain.pem")):
        raise SystemExit("no certificate yet: py deploy\\instance.py ca --dir " + root)
    aliases = " ".join(sorted({"*." + h.split(".", 1)[1] for h in hostnames(root, domain) if h.count(".") > domain.count(".") + 1} | {"*." + domain}))
    web = webclient_vhosts(root, st, pt) if os.path.isdir(play_dir(st)) else ""
    conf = f'''# ROPHIX instance "{st["instance"]}" ({domain}): written by deploy/instance.py apache, rewrite it with that
# one vhost for every name, proxied to this instance's gateway on 127.0.0.1:{pt["gateway"]}. certificate from its local CA

{web}
<VirtualHost *:80>
    ServerName {domain}
    ServerAlias {aliases}
    RewriteEngine On
    RewriteRule ^/(.*)$ https://%{{HTTP_HOST}}/$1 [R=301,L]
</VirtualHost>

<VirtualHost *:443>
    ServerName {domain}
    ServerAlias {aliases}
    SSLEngine On
    SSLCertificateFile "{d}/fullchain.pem"
    SSLCertificateKeyFile "{d}/key.pem"
    SSLProtocol -all +TLSv1.2 +TLSv1.3
    TraceEnable Off
    ServerSignature Off
    Protocols h2 http/1.1
    Header always set X-Content-Type-Options "nosniff"
    # only this machine (add your lan here to reach it from other PCs): staging is not public
    <Location />
        Require ip 127.0.0.1 ::1
    </Location>
    # same as prod's vhost: service keys never come from outside, the gateway sees https
    RequestHeader unset X-Internal-Key early
    RequestHeader unset X-Arbiter-Key early
    RequestHeader set X-Forwarded-Proto "https"
    RequestHeader set X-Forwarded-Port "443"
    ProxyRequests Off
    ProxyPreserveHost On
    RewriteEngine On
    RewriteCond %{{HTTP:Upgrade}} websocket [NC]
    RewriteCond %{{HTTP:Connection}} upgrade [NC]
    RewriteRule ^/?(.*) ws://127.0.0.1:{pt["gateway"]}/$1 [P,L]
    ProxyPass        / http://127.0.0.1:{pt["gateway"]}/
    ProxyPassReverse / http://127.0.0.1:{pt["gateway"]}/
    ErrorLog "logs/rophix-{st["instance"]}-error.log"
    CustomLog "logs/rophix-{st["instance"]}-access.log" combined
</VirtualHost>
'''
    out = os.path.join(APACHE, "conf", "extra", "rophix-%s.conf" % st["instance"])
    if a.print:
        print(conf)
        return
    need_admin("apache")
    with open(out, "w", encoding="utf-8", newline="\n") as f:
        f.write(conf)
    httpd_conf = os.path.join(APACHE, "conf", "httpd.conf")
    inc = "Include conf/extra/rophix-%s.conf" % st["instance"]
    text = open(httpd_conf, encoding="utf-8", errors="replace").read()
    if inc not in text:
        shutil.copy2(httpd_conf, httpd_conf + ".bak-rophix-" + st["instance"])
        with open(httpd_conf, "a", encoding="utf-8") as f:
            f.write("\n# ROPHIX instance %s (deploy/instance.py apache)\n%s\n" % (st["instance"], inc))
    r = subprocess.run([os.path.join(APACHE, "bin", "httpd.exe"), "-t"], capture_output=True, text=True)
    if r.returncode:
        # leave prod's apache exactly as it was
        with open(httpd_conf, encoding="utf-8", errors="replace") as f:
            t = f.read()
        with open(httpd_conf, "w", encoding="utf-8") as f:
            f.write(t.replace("\n# ROPHIX instance %s (deploy/instance.py apache)\n%s\n" % (st["instance"], inc), ""))
        raise SystemExit("apache config test failed, include taken out again:\n" + (r.stdout + r.stderr).strip()[-1200:])
    say("written %s and included; config test OK. Load it with a graceful restart (prod keeps serving):" % out)
    print('    & "%s" -k restart' % os.path.join(APACHE, "bin", "httpd.exe"))


def patch_rcc(root, st, old):
    # every rcc build in this instance's arbiter\RCC: (1) the client's host allow-list ("Trust check failed") names prod's
    # domain inside RCCService.exe, swapped for this one's (same length, nothing moves); (2) rcc checks tls against its own
    # ssl\cacert.pem, not windows' store, so this instance's local CA goes in there too
    new = st["domain"].encode()
    old = old.encode()
    if len(old) != len(new):
        raise SystemExit("rcc is patched in place: %s must be as long as %s" % (new.decode(), old.decode()))
    ca = os.path.join(certs_dir(root), "ca.pem")
    ca_pem = open(ca, encoding="ascii").read().strip() if os.path.exists(ca) else None
    base = os.path.join(root, st.get("arbiterDir", "arbiter"), "RCC")
    done = 0
    for v in sorted(os.listdir(base)) if os.path.isdir(base) else []:
        d = os.path.join(base, v)
        exe = os.path.join(d, "RCCService.exe")
        if not os.path.exists(exe):
            continue
        b = open(exe, "rb").read()
        n = b.count(old)
        if n:
            tmp = exe + ".new"
            with open(tmp, "wb") as f:
                f.write(b.replace(old, new))
            for i in range(40):  # the arbiter keeps starting it (and it keeps quitting) until this lands: wait for a gap
                try:
                    os.replace(tmp, exe)
                    break
                except PermissionError:
                    if i == 39:
                        os.remove(tmp)
                        raise SystemExit(exe + " stays in use: stop the arbiter (py deploy\\stack.py scale remove arbiter in staging) and run this again")
                    __import__("time").sleep(0.5)
        say("  %s: RCCService.exe %s" % (v, ("%d x %s -> %s" % (n, old.decode(), new.decode())) if n else
                                          ("already " + new.decode() if new in b else "has neither domain (your own build? give it " + new.decode() + ")")))
        bundle = os.path.join(d, "ssl", "cacert.pem")
        if ca_pem and os.path.exists(bundle):
            text = open(bundle, encoding="ascii", errors="replace").read()
            if ca_pem not in text:
                with open(bundle, "a", encoding="ascii", newline="\n") as f:
                    f.write("\n# ROPHIX %s local CA (deploy/instance.py)\n%s\n" % (st["instance"], ca_pem))
                say("  %s: local CA added to ssl\\cacert.pem" % v)
        elif not ca_pem:
            say("  no local CA yet (instance.py ca): rcc won't trust %s until it's in ssl\\cacert.pem" % new.decode())
        done += 1
    return done


def cmd_rcc(a):
    need_prod("rcc")
    need_admin("rcc (the staging folder is admin-writable only)")
    root = os.path.abspath(a.dir)
    st = need_instance(root)
    n = patch_rcc(root, st, settings_of(PROD).get("domain", "rophix.lol"))
    say("%d rcc build(s) ready for %s; the arbiter picks them up on its next spawn" % (n, st["domain"]))


PRODUCTS = [("version", "RophixPlayerLauncher.exe"), ("versionQTStudio", "RophixStudioLauncherBeta.exe"),
            ("versionRCCService", "RophixRCCServiceBootstrapper.exe")]


def setup_dir(root, st):
    # this instance's setup.<domain> files, next to the repo like prod's rophix-setup (not inside it: a sync would purge it)
    return cluster.setup_dir(st, root)


OWNED = "instance-owned.json"  # in an instance's cdn: products it publishes itself (instance.py publish), not prod's mirror


def put_launcher(dst, ver, boot, boot_dir):
    # this channel's launcher for one version: the site download and the self update (.exe + .md5)
    import hashlib
    b = os.path.join(boot_dir, boot) if boot_dir else None
    if not (b and os.path.exists(b)):
        return
    data = open(b, "rb").read()
    for n in (ver + "-" + boot, boot):
        with open(os.path.join(dst, n), "wb") as f:
            f.write(data)
    with open(os.path.join(dst, ver + "-" + boot[:-4] + ".md5"), "w") as f:
        f.write(hashlib.md5(data).hexdigest())


def mirror_cdn(src, dst, old, new, ca_pem, boot_dir, skip=()):
    # prod's current version of each product, made this instance's: packages that mention the old domain (AppSettings.xml,
    # the studio and rcc exes) or hold a cacert.pem get rebuilt (domain swapped, same length; the local CA appended), the
    # rest are hard links to prod's. manifests rewritten to match, this channel's launchers as the self update exes.
    # skip: products this instance publishes itself, left as they are (only their launcher is refreshed)
    import hashlib
    import zipfile
    old, new = old.encode(), new.encode()
    olds, news = old.decode().encode("utf-16-le"), new.decode().encode("utf-16-le")
    os.makedirs(dst, exist_ok=True)
    md5 = lambda b: hashlib.md5(b).hexdigest()
    lines = lambda p: [l.strip() for l in open(p, encoding="utf-8", errors="replace").read().splitlines() if l.strip()]
    out = []
    for pointer, boot in PRODUCTS:
        if pointer in skip:
            if os.path.exists(os.path.join(dst, pointer)):
                ver = open(os.path.join(dst, pointer)).read().strip()
                put_launcher(dst, ver, boot, boot_dir)
                out.append((pointer, ver + " (its own, kept)"))
            continue
        if not os.path.exists(os.path.join(src, pointer)):
            continue
        ver = open(os.path.join(src, pointer)).read().strip()
        pkg = lines(os.path.join(src, ver + "-rbxPkgManifest.txt"))
        man = lines(os.path.join(src, ver + "-rbxManifest.txt"))
        sums = {man[i]: man[i + 1] for i in range(0, len(man) - 1, 2)}
        stamp = md5(("\n".join(pkg) + "|" + new.decode() + "|" + (ca_pem or "")).encode())
        stamp_file = os.path.join(dst, ver + "-instance.stamp")
        if not (os.path.exists(stamp_file) and open(stamp_file).read() == stamp):
            new_pkg = [pkg[0]]
            for i in range(1, len(pkg) - 3, 4):
                name = pkg[i]
                zs, zd = os.path.join(src, ver + "-" + name), os.path.join(dst, ver + "-" + name)
                with zipfile.ZipFile(zs) as z:
                    infos = z.infolist()
                    touched = any(x.filename.lower().endswith("cacert.pem") for x in infos)
                    if not touched:
                        for x in infos:
                            d = z.read(x)
                            if old in d or olds in d:
                                touched = True
                                break
                    if not touched:
                        if os.path.exists(zd):
                            os.remove(zd)
                        try:
                            os.link(zs, zd)  # same volume: no copy (needs write access to prod's file: elevated)
                        except OSError:
                            shutil.copyfile(zs, zd)
                        new_pkg += pkg[i:i + 4]
                        continue
                    raw = 0
                    with zipfile.ZipFile(zd + ".tmp", "w", zipfile.ZIP_DEFLATED, compresslevel=6) as w:
                        for x in infos:
                            d = z.read(x).replace(old, new).replace(olds, news)
                            if x.filename.lower().endswith("cacert.pem") and ca_pem and ca_pem.encode() not in d:
                                d = d.rstrip(b"\r\n") + b"\n\n" + ca_pem.encode() + b"\n"
                            zi = zipfile.ZipInfo(x.filename, date_time=x.date_time)
                            zi.compress_type, zi.external_attr = zipfile.ZIP_DEFLATED, x.external_attr
                            with w.open(zi, "w", force_zip64=True) as f:
                                f.write(d)
                            raw += len(d)
                            if x.filename in sums:
                                sums[x.filename] = md5(d)
                    os.replace(zd + ".tmp", zd)
                    new_pkg += [name, md5(open(zd, "rb").read()), str(os.path.getsize(zd)), str(raw)]
                    say("  %s %s rebuilt for %s" % (pointer, name, new.decode()))
            with open(os.path.join(dst, ver + "-rbxPkgManifest.txt"), "w", newline="\r\n") as f:
                f.write("\n".join(new_pkg) + "\n")
            with open(os.path.join(dst, ver + "-rbxManifest.txt"), "w", newline="\r\n") as f:
                f.write("".join(k + "\n" + v + "\n" for k, v in sums.items()))
            with open(stamp_file, "w") as f:
                f.write(stamp)
        put_launcher(dst, ver, boot, boot_dir)
        with open(os.path.join(dst, pointer + ".tmp"), "w") as f:
            f.write(ver)
        os.replace(os.path.join(dst, pointer + ".tmp"), os.path.join(dst, pointer))  # last: clients see it once it's whole
        out.append((pointer, ver))
    return out


def build_channel_bootstrappers(root, st, out_dir):
    src = os.path.join(root, "bootstrapper")
    if not os.path.exists(os.path.join(src, "src", "common", "Channel.h")):
        raise SystemExit("staging's bootstrapper source predates channels: py deploy\\instance.py sync --dir " + root + " first")
    build = os.path.join(out_dir, "bootbuild")
    # no ROPHIX_SIGNER (staging builds aren't signed, so they don't demand signed downloads) and no ROPHIX_AC_SECRET
    # (channel builds skip the anticheat)
    for cmd in (["cmake", "-S", src, "-B", build, "-A", "x64", "-DROPHIX_CHANNEL=" + st["instance"], "-DROPHIX_SIGNER=", "-DROPHIX_AC_SECRET="],
                ["cmake", "--build", build, "--config", "Release", "--", "-m:2", "-v:q", "-nologo"]):
        r = subprocess.run(cmd, capture_output=True, text=True, creationflags=0x00004000)
        if r.returncode:
            raise SystemExit("bootstrapper build failed:\n" + (r.stdout + r.stderr)[-1500:])
    return os.path.join(build, "Release")


def cmd_bootstrapper(a):
    need_prod("bootstrapper")
    need_admin("bootstrapper (it writes next to the repo and grants the service account)")
    root = os.path.abspath(a.dir)
    st = need_instance(root)
    sd = setup_dir(root, st)
    prod_cdn = os.path.join(os.path.dirname(PROD), "rophix-setup", "cdn")
    old = settings_of(PROD).get("domain", "rophix.lol")
    if len(old) != len(st["domain"]):
        raise SystemExit("the client is patched in place: %s must be as long as %s" % (st["domain"], old))
    ca = os.path.join(certs_dir(root), "ca.pem")
    ca_pem = open(ca, encoding="ascii").read().strip() if os.path.exists(ca) else None
    if not ca_pem:
        say("WARNING: no local CA yet (instance.py ca): the client won't trust " + st["domain"])
    say("building the %s bootstrappers (Rophix Player - %s, Rophix Studio - %s)" % (st["instance"], st["instance"], st["instance"]))
    boot = build_channel_bootstrappers(root, st, sd)
    say("mirroring prod's current client versions into " + os.path.join(sd, "cdn"))
    owned = read_json(os.path.join(sd, "cdn", OWNED))
    for pointer, ver in mirror_cdn(prod_cdn, os.path.join(sd, "cdn"), old, st["domain"], ca_pem, boot, skip=set(owned)):
        say("  %s = %s" % (pointer, ver))
    acct = st.get("serviceAccount")
    if acct:
        subprocess.run(["icacls", sd, "/grant", acct + ":(OI)(CI)RX", "/T", "/Q"], capture_output=True)
    say("done. Restart staging's clientsettings and admin so they serve it (py deploy\\stack.py restart clientsettings / admin "
        "in %s), then download from https://setup.%s/RophixPlayerLauncher.exe" % (root, st["domain"]))
    say("after prod publishes a new client: run this again")


PUBLISH_PRODUCTS = {"player": "version", "studio": "versionQTStudio", "rcc": "versionRCCService"}


def load_publish_py():
    # prod's rophix-setup\publish.py, as a module: same packaging, pointed at other folders
    import importlib.util
    p = os.path.join(os.path.dirname(PROD), "rophix-setup", "publish.py")
    if not os.path.exists(p):
        raise SystemExit("no " + p)
    spec = importlib.util.spec_from_file_location("rophix_publish", p)
    mod = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(mod)
    return mod


def publish_to_instance(sd, st, product, src, old, ca_pem, boot):
    # publish.py packs src into a scratch cdn (with this channel's launcher), mirror_cdn makes it this instance's (domain,
    # local CA, manifests) into its cdn, and the product is marked as its own so the prod mirror leaves it alone
    pub = load_publish_py()
    cdn = os.path.join(sd, "cdn")
    tmp = os.path.join(sd, "publish-tmp")
    shutil.rmtree(tmp, ignore_errors=True)
    os.makedirs(tmp)
    pub.CDN, pub.BOOT = tmp, boot or tmp
    pub.SRC[product] = src
    try:
        ver = pub.publish(product, force=True)
        pointer = PUBLISH_PRODUCTS[product]
        for p, _ in PRODUCTS:  # only this product: mirror_cdn walks every pointer it finds in tmp
            if p != pointer and os.path.exists(os.path.join(tmp, p)):
                os.remove(os.path.join(tmp, p))
        mirror_cdn(tmp, cdn, old, st["domain"], ca_pem, boot)
    finally:
        shutil.rmtree(tmp, ignore_errors=True)
    owned = read_json(os.path.join(cdn, OWNED))
    owned[pointer] = ver
    with open(os.path.join(cdn, OWNED), "w", encoding="utf-8") as f:
        json.dump(owned, f, indent=1)
    pub.CDN = cdn  # DeployHistory.txt for this instance's setup site
    pub.write_history()
    return ver


def cmd_publish(a):
    # a build of this instance's own (the 2023 client, your rcc) onto its setup site only. prod's cdn is never touched
    need_prod("publish")
    need_admin("publish (it writes next to the repo)")
    root = os.path.abspath(a.dir)
    st = need_instance(root)
    sd = setup_dir(root, st)
    cdn = os.path.join(sd, "cdn")
    if a.release:
        owned = read_json(os.path.join(cdn, OWNED))
        if owned.pop(PUBLISH_PRODUCTS[a.product], None) is None:
            raise SystemExit(a.product + " isn't one of %s's own: it already follows prod" % st["instance"])
        with open(os.path.join(cdn, OWNED), "w", encoding="utf-8") as f:
            json.dump(owned, f, indent=1)
        say("%s follows prod again: py deploy\\instance.py bootstrapper --dir %s puts prod's back" % (a.product, root))
        return
    if not a.src or not os.path.isdir(a.src):
        raise SystemExit("--src <folder with the unpacked build> (tools\\fetch_client.py --out ...)")
    old = settings_of(PROD).get("domain", "rophix.lol")
    if len(old) != len(st["domain"]):
        raise SystemExit("the client is patched in place: %s must be as long as %s" % (st["domain"], old))
    ca = os.path.join(certs_dir(root), "ca.pem")
    ca_pem = open(ca, encoding="ascii").read().strip() if os.path.exists(ca) else None
    boot = os.path.join(sd, "bootbuild", "Release")
    if not os.path.exists(os.path.join(boot, "RophixPlayerLauncher.exe")):
        say("no %s launchers built yet, building them" % st["instance"])
        boot = build_channel_bootstrappers(root, st, sd)
    say("publishing %s from %s to %s's setup site (packing takes a while for studio)" % (a.product, a.src, st["instance"]))
    ver = publish_to_instance(sd, st, a.product, os.path.abspath(a.src), old, ca_pem, boot)
    acct = st.get("serviceAccount")
    if acct:
        subprocess.run(["icacls", sd, "/grant", acct + ":(OI)(CI)RX", "/T", "/Q"], capture_output=True)
    say("%s = %s on https://setup.%s (its own now: instance.py bootstrapper won't replace it; --release gives it back to prod)"
        % (a.product, ver, st["domain"]))


def cmd_sqlgrant(a):
    # the service account into every database of this instance (<prefix>*), as install.ps1 does for prod's. needed when
    # the instance ran as someone else first (its databases are theirs then). SQL decides who may: an owner or sysadmin
    root = os.path.abspath(a.dir)
    st = need_instance(root)
    acct, prefix = st.get("serviceAccount") or "", st.get("sqlDatabasePrefix") or ""
    if not acct or not re.fullmatch(r"[\w.-]+\\[\w.-]+", acct) or not re.fullmatch(r"[a-z][a-z0-9_-]*_", prefix):
        raise SystemExit("needs serviceAccount (MACHINE\\name) and sqlDatabasePrefix in the instance's config")
    ps = r'''$ErrorActionPreference = "Stop"
$cn = New-Object System.Data.SqlClient.SqlConnection "Server=.\SQLEXPRESS;Integrated Security=true;TrustServerCertificate=true"; $cn.Open()
function Q($q) { $c = $cn.CreateCommand(); $c.CommandText = $q; [void]$c.ExecuteNonQuery() }
$a = '%s'
Q "IF SUSER_ID(N'$a') IS NULL CREATE LOGIN [$a] FROM WINDOWS"
$c = $cn.CreateCommand(); $c.CommandText = "SELECT name FROM sys.databases WHERE name LIKE '%s%%'"; $r = $c.ExecuteReader(); $dbs = @(); while ($r.Read()) { $dbs += $r[0] }; $r.Close()
foreach ($d in $dbs) { Q "USE [$d]; IF USER_ID(N'$a') IS NULL CREATE USER [$a] FOR LOGIN [$a]; ALTER ROLE db_owner ADD MEMBER [$a];"; "  $d" }
$cn.Close()''' % (acct, prefix.replace("_", "[_]"))
    r = subprocess.run(["powershell", "-NoProfile", "-Command", ps], capture_output=True, text=True)
    print(r.stdout.rstrip())
    if r.returncode:
        raise SystemExit("sql: " + r.stderr.strip()[-600:])
    say("%s is db_owner of the %s databases above" % (acct, st["instance"]))


def cmd_ports(a):
    root = os.path.abspath(a.dir)
    st = need_instance(root)
    pt = cluster.ports(st)
    for k, v in sorted(all_ports(pt).items(), key=lambda x: x[1]):
        print("  %-20s %5d%s" % (k, v, "  (in use)" if port_busy(v) else ""))
    print("  %-20s %5d-%d (udp)" % ("game servers", pt["gameUdpBase"], pt["gameUdpBase"] + 20))
    check_ports(pt, "check")


def main():
    p = argparse.ArgumentParser(prog="instance.py", description="a second ROPHIX stack (staging) on this machine")
    sub = p.add_subparsers(dest="cmd", required=True)
    c = sub.add_parser("create")
    c.add_argument("name")
    c.add_argument("--dir", required=True)
    c.add_argument("--domain", required=True, help="its own domain, e.g. rophx.test (same length as prod's for the patched client)")
    c.add_argument("--port", action="append", help="override one port, e.g. --port gateway=25001")
    pb = sub.add_parser("publish")
    pb.add_argument("product", choices=["player", "studio", "rcc"])
    pb.add_argument("--dir", required=True)
    pb.add_argument("--src", help="the unpacked build (tools\\fetch_client.py --out)")
    pb.add_argument("--release", action="store_true", help="stop owning this product: prod's mirror takes over again")
    for n in ("sync", "build", "ca", "hosts", "apache", "ports", "webclient", "sqlgrant", "rcc", "bootstrapper"):
        x = sub.add_parser(n)
        x.add_argument("--dir", required=True)
        if n == "build":
            x.add_argument("service", nargs="?")
        if n in ("hosts", "apache"):
            x.add_argument("--print", action="store_true", help="only print it")
    a = p.parse_args()
    {"create": cmd_create, "sync": cmd_sync, "build": cmd_build, "ca": cmd_ca, "hosts": cmd_hosts, "apache": cmd_apache,
     "ports": cmd_ports, "webclient": cmd_webclient, "sqlgrant": cmd_sqlgrant, "rcc": cmd_rcc, "bootstrapper": cmd_bootstrapper, "publish": cmd_publish}[a.cmd](a)


if __name__ == "__main__":
    main()
