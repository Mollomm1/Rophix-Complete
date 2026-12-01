# Nomad runs the ROPHIX stack. One agent on this machine (server and client in one, loopback, ACLs on) that the ROPHIX
# startup task starts at boot. The job "rophix" has one group per service of deploy/stack.py SERVICES; its task runs
# deploy/nomad_task.py, which starts the service with its secrets. deploy/stack.py builds and submits the job (stack.py
# deploy); this file is the agent config, the job text and the api.
import hashlib
import json
import os
import subprocess
import sys
import time
import urllib.request

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
EXE = os.path.join(ROOT, "bins", "nomad", "nomad.exe")
DATA = os.path.join(ROOT, "bins", "nomad", "data")
AGENT_HCL = os.path.join(ROOT, "config", "nomad.hcl")
TOKEN_FILE = os.path.join(ROOT, "config", "nomad.token")      # management token from the acl bootstrap (config is admins + rophix-svc only)
AUTOSCALE_TOKEN_FILE = os.path.join(ROOT, "config", "nomad-autoscale.token")  # read + scale the job, nothing else
SUBMITTED = os.path.join(ROOT, "logs", "nomad.job.sha256")    # what was last submitted
def _settings():
    try:
        with open(os.path.join(ROOT, "config", "rophix.json"), encoding="utf-8-sig") as f:
            return json.load(f)
    except (OSError, ValueError):
        return {}


# an instance (staging) runs its own agent on its own ports (deploy/cluster.py ports, nomad = http, +1 rpc, +2 serf)
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import cluster  # noqa: E402
HTTP_PORT = cluster.port(_settings(), "nomad")
ADDR = "http://127.0.0.1:%d" % HTTP_PORT
SHIM = os.path.join(ROOT, "deploy", "nomad_task.py")


def hcl_path(p):
    return p.replace("\\", "/")


def agent_config():
    return f'''# written by deploy/nomad.py
datacenter = "rophix"
data_dir   = "{hcl_path(DATA)}"
bind_addr  = "127.0.0.1"
log_file   = "{hcl_path(os.path.join(ROOT, "logs", "nomad.log"))}"
log_rotate_max_files = 5
disable_update_check = true

ports {{
  http = {HTTP_PORT}
  rpc  = {HTTP_PORT + 1}
  serf = {HTTP_PORT + 2}
}}

advertise {{
  http = "127.0.0.1"
  rpc  = "127.0.0.1"
  serf = "127.0.0.1"
}}

server {{
  enabled          = true
  bootstrap_expect = 1
  # one machine, server and client together: a heartbeat that comes in late on a busy box must not mark the node lost
  # (that kills and replaces every task)
  heartbeat_grace   = "10m"
  min_heartbeat_ttl = "30s"
}}

client {{
  enabled = true
  gc_disk_usage_threshold = 98
}}

plugin "raw_exec" {{
  config {{
    enabled = true
  }}
}}

acl {{
  enabled = true
}}
'''


def write_agent_config():
    text = agent_config()
    old = open(AGENT_HCL, encoding="utf-8").read() if os.path.exists(AGENT_HCL) else None
    if old != text:
        with open(AGENT_HCL, "w", encoding="utf-8", newline="\n") as f:
            f.write(text)


def group_name(svc_name):
    return svc_name.lower().replace("roblox.", "").replace(".", "-")


def python():
    return sys.executable.replace("pythonw.exe", "python.exe")


def job_hcl(services, counts, internal=()):
    # one group per service, count = what runs here (0 = another machine's role, or scaled away); internal = the stack's
    # own helpers as (group, python args, count)
    entries = [(group_name(s["name"]), [SHIM, s["name"]], int(counts.get(s["name"], 0))) for s in services]
    entries += [(g, a, int(n)) for g, a, n in internal]
    groups = []
    for name, args, count in entries:
        argv = ", ".join('"' + hcl_path(a) + '"' for a in ["-I"] + list(args))
        groups.append(f'''
  group "{name}" {{
    count = {count}

    restart {{
      attempts = 600
      interval = "1h"
      delay    = "5s"
      mode     = "delay"
    }}

    reschedule {{
      attempts  = 0
      unlimited = false
    }}

    # and if the node is ever marked lost anyway: keep what runs, don't replace it
    disconnect {{
      lost_after = "1h"
      replace    = false
      reconcile  = "keep_original"
    }}

    task "run" {{
      driver       = "raw_exec"
      kill_timeout = "15s"

      config {{
        command = "{hcl_path(python())}"
        args    = [{argv}]
      }}

      # every task writes its own logs/<name>.log. nomad's collector is a ~64MB logmon process per task on top of
      # the executor, 2GB+ for the stack on a box that pages
      logs {{
        disabled = true
      }}

      resources {{
        cpu    = 20
        memory = 32
      }}
    }}
  }}''')
    return '# written by deploy/stack.py (stack.py job prints it)\njob "rophix" {\n  datacenters = ["rophix"]\n  type        = "service"\n' + "".join(groups) + "\n}\n"


# ---- api

def token():
    try:
        return open(TOKEN_FILE, encoding="utf-8").read().strip()
    except OSError:
        return ""


def call(method, path, body=None, timeout=5, auth=True):
    headers = {"Content-Type": "application/json"}
    if auth and token():
        headers["X-Nomad-Token"] = token()
    req = urllib.request.Request(ADDR + path, method=method, headers=headers,
                                 data=None if body is None else json.dumps(body).encode())
    with urllib.request.urlopen(req, timeout=timeout) as r:
        raw = r.read()
        return json.loads(raw) if raw else None


def up():
    try:
        return bool(call("GET", "/v1/status/leader", auth=False, timeout=5))
    except Exception:
        return False


def ensure_token(log):
    # first start: bootstrap the acl system and keep the management token
    if token():
        return True
    try:
        r = call("POST", "/v1/acl/bootstrap", auth=False)
    except Exception as e:
        log("nomad acl bootstrap failed: " + str(e))
        return False
    with open(TOKEN_FILE, "w", encoding="utf-8") as f:
        f.write(r["SecretID"])
    log("nomad acl bootstrapped, token in config\\nomad.token")
    return True


AUTOSCALE_POLICY = '''namespace "default" {
  capabilities = ["list-jobs", "read-job", "scale-job"]
}
'''


def ensure_autoscale_token(log):
    # deploy/autoscale.py may read the job and change its counts, nothing else
    try:
        if open(AUTOSCALE_TOKEN_FILE, encoding="utf-8").read().strip():
            return True
    except OSError:
        pass
    call("POST", "/v1/acl/policy/rophix-autoscale", {"Name": "rophix-autoscale", "Description": "deploy/autoscale.py", "Rules": AUTOSCALE_POLICY})
    t = call("POST", "/v1/acl/token", {"Name": "rophix autoscale", "Type": "client", "Policies": ["rophix-autoscale"]})
    with open(AUTOSCALE_TOKEN_FILE, "w", encoding="utf-8") as f:
        f.write(t["SecretID"])
    log("nomad autoscale token made (config\\nomad-autoscale.token)")
    return True


def submit(hcl, log, force=False):
    sha = hashlib.sha256(hcl.encode()).hexdigest()
    try:
        if not force and open(SUBMITTED).read().strip() == sha:
            return False
    except OSError:
        pass
    job = call("POST", "/v1/jobs/parse", {"JobHCL": hcl, "Canonicalize": True})
    call("POST", "/v1/jobs", {"Job": job})
    with open(SUBMITTED, "w") as f:
        f.write(sha)
    log("nomad job rophix submitted")
    return True


def start_agent(log):
    os.makedirs(DATA, exist_ok=True)
    write_agent_config()
    out = open(os.path.join(ROOT, "logs", "nomad.out.log"), "ab")
    # its own hidden console (CREATE_NO_WINDOW), in its own process group: a closed console or ctrl+c can't take the agent
    # (or the services under it) down. not DETACHED_PROCESS: with no console at all, every task it starts (nomad executors,
    # python) opens a visible console window of its own on the desktop of whoever ran this
    p = subprocess.Popen([EXE, "agent", "-config=" + AGENT_HCL], cwd=os.path.dirname(EXE), stdout=out, stderr=out,
                         creationflags=0x08000000 | 0x00000200, close_fds=True)
    log("started nomad agent pid " + str(p.pid))
    return p


def allocations():
    return call("GET", "/v1/job/rophix/allocations") or []


if __name__ == "__main__":
    # the agent config for the installer: py deploy\nomad.py agent-config
    if (sys.argv[1:] or [""])[0] == "agent-config":
        os.makedirs(DATA, exist_ok=True)
        write_agent_config()
        print(AGENT_HCL)
    else:
        print("a library: py deploy\\stack.py status | deploy | job ...  (py deploy\\nomad.py agent-config writes config\\nomad.hcl)")
