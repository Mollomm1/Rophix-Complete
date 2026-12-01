# what runs where, and what each service gets. shared by stack.py (starting services) and rophix.py (vault projections)
#
# one box: everything on 127.0.0.1, plain http, secrets read straight from the vault doc
# cluster: config/rophix.json "cluster" + "node" + "roles". services bind the node address on fixed ports with mutual tls
# (certs from vault pki), a node only reads the per-service secrets of what it runs (rophix/data/svc/<name>)
import json
import os

SERVICES = ["accountinformation", "accountsettings", "admin", "apiproxy", "assetdelivery", "auth", "avatar", "badges",
            "catalog", "chat", "clientsettings", "economy", "followings", "friends", "games", "gateway", "groups",
            "inventory", "notifications", "premiumfeatures", "presence", "privatemessages", "realtime", "textfilter",
            "thumbnails", "usermoderation", "users", "web",
            "discord"]  # appended, not sorted in: cluster ports come from list positions (PORTS below)

# role -> what nomad runs on that machine. a node can have several. "all" = the one box setup
ROLES = {
    "vault": ["vault"],
    "consul-server": [],                      # consul agent runs everywhere, this makes it a server
    "edge": ["gateway"],                      # next to apache
    "core": [s for s in SERVICES if s not in ("gateway", "admin", "assetdelivery")],
    "admin": ["admin"],
    "storage": ["seaweed", "assetdelivery"],  # together: s3 stays on loopback
    "arbiter": ["arbiter"],                   # rcc + game servers
    "data": [],                               # sql server + redis live here (windows services, not supervised)
}
ROLES["all"] = sorted({s for v in ROLES.values() for s in v} | {"consul"})

# fixed ports in cluster mode so firewall rules can name them (one box keeps random loopback ports)
PORTS = {s: 7001 + i for i, s in enumerate(SERVICES)}
PORTS["gateway"] = 5000

# ---- instances: more than one stack on one machine (prod + staging). Each is its own folder (deploy/instance.py makes
# one) whose config/rophix.json names it ("instance") and gives it its own fixed ports ("ports"), database prefix
# ("sqlDatabasePrefix"), redis ("ports.redis", run by its own nomad) and startup task. Prod has none of these keys and
# keeps the values below, so nothing about it changes.
DEFAULT_PORTS = {
    "nomad": 4646,            # http; rpc and serf are the next two
    "consul": 8500,           # http
    "consulDns": 8600, "consulServer": 8300, "consulSerfLan": 8301, "consulSerfWan": 8302, "consulGrpc": 8502, "consulGrpcTls": 8503,
    "vault": 8200,
    "gateway": 5000,
    "seaweedMaster": 9333, "seaweedVolume": 8080, "seaweedFiler": 8888, "seaweedS3": 8333,  # (grpc: each + 10000)
    "redis": 6379,
    "arbiter": 64990, "rccBase": 64989, "gameSoapBase": 64000, "gameUdpBase": 53640,
    "relay": 6420, "relayIngress": 8443,
}


def instance(settings):
    return (settings or {}).get("instance") or ""


def ports(settings):
    out = dict(DEFAULT_PORTS)
    out.update({k: int(v) for k, v in ((settings or {}).get("ports") or {}).items() if k in DEFAULT_PORTS})
    return out


def port(settings, name):
    return ports(settings)[name]


def task_name(settings, base="ROPHIX"):
    # the windows scheduled tasks: "ROPHIX" for prod, "ROPHIX staging" for an instance named staging
    return base + (" " + instance(settings) if instance(settings) else "")


def consul_url(settings):
    return "http://127.0.0.1:%d" % port(settings, "consul")


def setup_dir(settings, root=None):
    # an instance's setup.<domain> files: config "setupDir", else rophix-setup-<instance> next to its folder (prod's
    # rophix-setup sits next to prod the same way). deploy/instance.py bootstrapper fills it
    if settings.get("setupDir"):
        return settings["setupDir"]
    root = root or os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    return os.path.join(os.path.dirname(root), "rophix-setup-" + instance(settings))


def runs_redis(settings):
    # an instance runs its own redis (memurai) under its nomad: one redis has one password, and staging must not be
    # able to rotate (or read) prod's
    return bool(instance(settings)) and not (settings or {}).get("cluster")


def db_name(sid, settings):
    base = DB.get(sid)
    return ((settings or {}).get("sqlDatabasePrefix") or "") + base if base else None


# databases (ConnectionStrings:Default Database=)
DB = {s: s for s in SERVICES}
DB.update({"accountinformation": "accountinfo", "gateway": None, "web": None, "admin": None, "realtime": None,
           "textfilter": None, "presence": None, "clientsettings": None, "discord": None})

# which secrets a service gets besides its own internal key (least privilege: nobody gets all of them)
NEEDS = {
    "rcc": {"gateway", "apiproxy", "assetdelivery", "badges", "games"},
    "arbiter": {"admin", "thumbnails", "games", "arbiter"},
    "redis": {"auth", "chat", "friends", "notifications", "presence", "realtime", "usermoderation", "users"},
    "s3": {"assetdelivery"},
    "admin": {"admin"},
}


def svc_id(name):
    # stack.py service name -> consul/acl service name (what Program.cs registers)
    n = name.lower().replace("roblox.", "")
    return {"authentication": "auth"}.get(n, n)


def node_services(settings):
    # stack.py service names this machine runs
    roles = settings.get("roles") or ["all"]
    out = set()
    for r in roles:
        out |= set(ROLES.get(r, [r]))  # unknown role = a service name
    if settings.get("cluster"):
        out.add("consul")  # every node runs a local agent
    return out


def secret_env(sid, doc, acl, cluster=None, settings=None):
    # the secret part of a service's environment. this is what gets projected to rophix/data/svc/<sid>
    env = {}
    keys = doc.get("internalKeys", {})
    if sid in keys:
        env["Internal__AccessKey"] = keys[sid]
        prev = doc.get("previousInternalKeys", {})
        for caller in acl.get("callers", {}).get(sid, []):
            if caller in keys:
                env["Internal__Callers__" + caller] = keys[caller]
            if prev.get(caller):  # rotation grace: callers still on their old key keep working until they restart
                env["Internal__Callers__" + caller + "_prev"] = prev[caller]
    if sid in NEEDS["rcc"] and doc.get("rccKey"):
        env["Rcc__AccessKey"] = doc["rccKey"]
    if sid in NEEDS["arbiter"] and doc.get("arbiterKey"):
        env["Arbiter__Key"] = doc["arbiterKey"]
        if cluster and cluster.get("arbiter"):
            env["Arbiter__BaseUrl"] = env["GameServers__ArbiterUrl"] = cluster["arbiter"]
    if sid in NEEDS["redis"]:
        host = (cluster or {}).get("redis", "127.0.0.1:%d" % port(settings, "redis"))
        r = host + (",password=" + doc["redisPassword"] if doc.get("redisPassword") else "")
        if cluster and cluster.get("redisTls", True) and not host.startswith("127."):
            r += ",ssl=true,sslHost=" + host.split(":")[0]
        env["Redis__Configuration"] = r
    if sid in NEEDS["s3"] and doc.get("s3"):
        env["Storage__AccessKey"] = doc["s3"].get("accessKey", "")
        env["Storage__SecretKey"] = doc["s3"].get("secretKey", "")
    if sid in NEEDS["admin"]:
        if doc.get("adminMfaKey"): env["Admin__MfaKey"] = doc["adminMfaKey"]
        if doc.get("adminMfaKeyOld"): env["Admin__MfaKeyOld"] = doc["adminMfaKeyOld"]
        if doc.get("importerRobloSecurity"): env["Importer__RobloSecurity"] = doc["importerRobloSecurity"]
    if sid == "economy" and doc.get("stripe"):
        env["Stripe__SecretKey"] = doc["stripe"].get("secretKey", "")
        env["Stripe__WebhookSecret"] = doc["stripe"].get("webhookSecret", "")
        if doc["stripe"].get("live"):
            env["Stripe__AllowLive"] = "true"
    if sid == "games" and doc.get("anticheat", {}).get("launcherSecret"):
        # player launcher anticheat heartbeat signatures (rophix.py set-anticheat)
        env["Anticheat__LauncherSecret"] = doc["anticheat"]["launcherSecret"]
        if doc["anticheat"].get("previousSecret"):
            env["Anticheat__PreviousLauncherSecret"] = doc["anticheat"]["previousSecret"]
    if sid == "economy" and doc.get("nowpayments"):
        env["NowPayments__ApiKey"] = doc["nowpayments"].get("apiKey", "")
        env["NowPayments__IpnSecret"] = doc["nowpayments"].get("ipnSecret", "")
        if doc["nowpayments"].get("sandbox"):
            env["NowPayments__Sandbox"] = "true"
    if sid == "discord" and doc.get("discord"):
        # the discord oauth app + bot (rophix.py set-discord). only this service talks to discord.com
        d = doc["discord"]
        if d.get("applicationId"): env["Discord__ApplicationId"] = d["applicationId"]
        if d.get("clientSecret"): env["Discord__ClientSecret"] = d["clientSecret"]
        if d.get("botToken"): env["Discord__BotToken"] = d["botToken"]
    if doc.get("consulServiceToken"):
        env["CONSUL_HTTP_TOKEN"] = doc["consulServiceToken"]
    if cluster and cluster.get("sql") and doc.get("sqlPasswords", {}).get(sid):
        # its own sql login, encrypted to a server cert from our ca
        base = "Server=%s;User Id=rophix_%s;Password=%s;Encrypt=True;TrustServerCertificate=False;" % (cluster["sql"], sid, doc["sqlPasswords"][sid])
        env["Sql__Base"] = base
        if DB.get(sid):
            env["ConnectionStrings__Default"] = base + "Database=" + DB[sid] + ";"
    return env


def instance_env(sid, settings):
    # where this instance's pieces are, for a service that would otherwise assume prod's fixed ports and names. empty for
    # prod (every value is the built-in default), so prod's services see exactly what they always did
    if not instance(settings) or settings.get("cluster"):
        return {}
    pt = ports(settings)
    env = {"CONSUL_HTTP_ADDR": "127.0.0.1:%d" % pt["consul"], "Consul__Url": consul_url(settings)}
    arbiter = "http://127.0.0.1:%d" % pt["arbiter"]
    prefix = settings.get("sqlDatabasePrefix") or ""
    if prefix:
        env["Sql__DatabasePrefix"] = prefix
        if db_name(sid, settings):
            env["ConnectionStrings__Default"] = ("Server=.\\SQLEXPRESS;Database=%s;Trusted_Connection=True;TrustServerCertificate=True;"
                                                 % db_name(sid, settings))
    if sid == "gateway":
        env["Gateway__Listen"] = "http://127.0.0.1:%d" % pt["gateway"]
    if sid in ("web", "apiproxy", "arbiter"):
        env["Gateway__Url"] = "http://127.0.0.1:%d" % pt["gateway"]  # their calls back into the gateway
    if sid == "clientsettings":
        # its own setup cdn (not prod's rophix-setup), and the site's launcher protocol: rophix-player-<instance>:
        env["Setup__Root"] = os.path.join(setup_dir(settings), "cdn")
        env["Site__Channel"] = instance(settings)
    if sid == "admin":
        env["Deploy__SetupDir"] = setup_dir(settings)  # its deploy page must never publish into prod's cdn
    if sid == "assetdelivery":
        env["Storage__Endpoint"] = "http://127.0.0.1:%d" % pt["seaweedS3"]
    if sid in ("admin", "thumbnails", "games"):
        env["Arbiter__BaseUrl"] = env["GameServers__ArbiterUrl"] = arbiter
    if sid == "arbiter" and settings.get("rccDir"):
        # this instance's own rcc build, relative to the arbiter folder: config/rophix.json "rccDir" (and "rccExe")
        env["Arbiter__RccDir"] = settings["rccDir"]
        env["Arbiter__RccExe"] = settings.get("rccExe") or settings["rccDir"].rstrip("/\\") + "/RCCService.exe"
    if sid == "arbiter":
        env.update({"Arbiter__ListenPort": str(pt["arbiter"]), "Arbiter__RccBasePort": str(pt["rccBase"]),
                    "GameServers__SoapBasePort": str(pt["gameSoapBase"]), "GameServers__UdpBasePort": str(pt["gameUdpBase"])})
    if sid == "relay":
        env.update({"RELAY_PORT": str(pt["relay"]), "RELAY_INGRESS_PORT": str(pt["relayIngress"]), "RELAY_GATEWAY_PORT": str(pt["gateway"]),
                    "RELAY_UDP_RANGE": "%d-%d" % (pt["gameUdpBase"], pt["gameUdpBase"] + 20)})
    # config/rophix.json "env": {"<service id>": {"Key__Name": "value"}}: anything else this instance changes, e.g. a
    # leaner arbiter (deploy/instance.py create writes that one)
    env.update({k: str(v) for k, v in ((settings.get("env") or {}).get(sid) or {}).items()})
    return env


def local_env(sid, settings, tls_dir):
    # the non-secret, per machine part: where to listen, which certs, local agent
    env = {"ASPNETCORE_ENVIRONMENT": settings.get("environment", "Production")}
    env.update(instance_env(sid, settings))
    if sid == "admin":
        for i, n in enumerate(settings.get("adminAllowedNetworks") or []):
            env["Admin__AllowedNetworks__" + str(i)] = n
        for i, n in enumerate(settings.get("ownerUserIds") or []):
            env["Admin__UserIds__" + str(i)] = str(n)
    node = settings.get("node") or {}
    if settings.get("cluster") and node.get("address"):
        cert, key, ca = (os.path.join(tls_dir, f) for f in ("node.pem", "node.key", "ca.pem"))
        if sid == "arbiter":
            env.update({"Arbiter__ListenAddress": node["address"], "Arbiter__Tls__Cert": cert, "Arbiter__Tls__Key": key, "Arbiter__Tls__Ca": ca})
        else:
            # gateway stays on loopback for apache, but still dials services with the node cert
            env.update({"Service__Bind": "127.0.0.1" if sid == "gateway" else node["address"],
                        "Service__Advertise": node["address"], "Service__Port": str(PORTS.get(sid, 0)),
                        "Internal__Tls__Cert": cert, "Internal__Tls__Key": key, "Internal__Tls__Ca": ca})
            if sid == "gateway":
                env["Gateway__Listen"] = "http://127.0.0.1:5000"
                env.pop("Service__Bind")
    return env


def consul_hcl(settings, doc, data_dir, tls_dir):
    # one box: dev agent. cluster: persistent agent, gossip encryption, mtls rpc, default deny acls
    if not settings.get("cluster"):
        out = ('acl {\n  enabled = true\n  default_policy = "deny"\n  enable_token_persistence = false\n'
               '  tokens {\n    initial_management = "%s"\n    agent = "%s"\n  }\n}\n') % (doc["consulManagementToken"], doc["consulManagementToken"])
        if instance(settings):
            # its own dev agent next to prod's: every port moved (dev mode binds them all on loopback)
            pt = ports(settings)
            out += ("ports {\n  http = %d\n  dns = %d\n  server = %d\n  serf_lan = %d\n  serf_wan = %d\n  grpc = %d\n  grpc_tls = %d\n}\n"
                    % (pt["consul"], pt["consulDns"], pt["consulServer"], pt["consulSerfLan"], pt["consulSerfWan"], pt["consulGrpc"],
                       pt["consulGrpcTls"]))
        return out
    c, node = settings["cluster"], settings["node"]
    servers = c.get("consulServers") or [node["address"]]
    is_server = "consul-server" in (settings.get("roles") or []) or node["address"] in servers
    p = lambda x: x.replace("\\", "/")
    tokens = 'initial_management = "%s"\n    agent = "%s"' % (doc["consulManagementToken"], doc["consulAgentToken"]) if is_server \
        else 'agent = "%s"' % doc["consulAgentToken"]
    return f'''datacenter = "rophix"
node_name = "{node.get("name", node["address"])}"
data_dir = "{p(data_dir)}"
server = {str(is_server).lower()}
{"bootstrap_expect = %d" % len(servers) if is_server else ""}
bind_addr = "{node["address"]}"
advertise_addr = "{node["address"]}"
client_addr = "127.0.0.1"
retry_join = {json.dumps([s for s in servers if s != node["address"]] or servers)}
encrypt = "{doc["consulGossipKey"]}"
tls {{
  defaults {{
    ca_file = "{p(os.path.join(tls_dir, "ca.pem"))}"
    cert_file = "{p(os.path.join(tls_dir, "node.pem"))}"
    key_file = "{p(os.path.join(tls_dir, "node.key"))}"
    verify_incoming = true
    verify_outgoing = true
  }}
  internal_rpc {{ verify_server_hostname = false }}
}}
ports {{
  grpc = -1
  dns = -1
}}
acl {{
  enabled = true
  default_policy = "deny"
  enable_token_persistence = true
  tokens {{
    {tokens}
  }}
}}
'''


def vault_hcl(data_dir, settings, tls_dir):
    p = lambda x: x.replace("\\", "/")
    s = ('# generated by deploy/rophix.py\nstorage "file" { path = "%s" }\n'
         'listener "tcp" {\n  address = "127.0.0.1:%d"\n  tls_disable = true\n}\n') % (p(data_dir), port(settings, "vault"))
    node = settings.get("node") or {}
    if settings.get("cluster") and node.get("address") and os.path.exists(os.path.join(tls_dir, "node.pem")):
        # other machines come in here, tls only, cert from our own pki
        s += ('listener "tcp" {\n  address = "%s:8200"\n  tls_cert_file = "%s"\n  tls_key_file = "%s"\n  tls_min_version = "tls12"\n}\n'
              % (node["address"], p(os.path.join(tls_dir, "node.pem")), p(os.path.join(tls_dir, "node.key"))))
    s += 'api_addr = "http://127.0.0.1:%d"\ndisable_mlock = true\nui = false\n' % port(settings, "vault")
    return s
