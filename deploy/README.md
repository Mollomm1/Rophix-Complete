# Deploying ROPHIX from zero

One Windows machine (Server 2022 or Windows 10/11 x64) runs everything: the website and API services, SQL Server
Express, Memurai (Redis), Consul, Vault, SeaweedFS, the RCC arbiter and the game servers.

## 1. Before you start

Install these yourself (the installer checks for them):

| What | Why |
|---|---|
| Python 3.10+ with the `py` launcher | deploy tool, supervisor |
| Node.js 20 LTS | builds the website and the admin panel |
| SQL Server Express, instance `SQLEXPRESS` | every service's database |
| Memurai (Redis for Windows) on `127.0.0.1:6379` | sessions, presence, realtime |
| Apache 2.4 (Apache Lounge build) | TLS + reverse proxy to the gateway |
| A domain with wildcard DNS | `example.com`, `*.example.com`, `*.api.example.com`, `*.apis.example.com` |
| TLS certificates for those names | DNS-01 ACME (e.g. win-acme, Posh-ACME) |

The .NET 8 and .NET 10 SDKs are installed for you if missing.

## 2. Install

From an elevated PowerShell in a fresh clone:

```powershell
git clone --recurse-submodules <this repo> rophix
cd rophix
powershell -ExecutionPolicy Bypass -File deploy\install.ps1 -Domain example.com -HardenApache
```

The installer:

- downloads Consul, Vault and SeaweedFS at pinned versions and checks their SHA-256
- creates `rophix-svc`, a normal user account the whole stack runs as. It can read the code, write only to logs and data, and has its own SQL login
- generates every secret fresh in Vault and **prints the Vault unseal shares once**. Store them offline.
- builds everything
- registers two scheduled tasks: `ROPHIX`, which starts the Nomad agent at boot (and checks on it every 5 minutes),
  and `ROPHIX secret rotation`, daily; then submits the Nomad job that runs every service (section 6)
- installs the web client relay and `play.<domain>`'s files (section 8)
- with `-HardenApache`, moves Apache from LocalSystem to LocalService

Then:

1. Copy `deploy\apache\rophix.conf` into Apache's `conf\extra\`, include it, and set the certificate paths.
2. Put the game binaries in place (section 5).
3. The stack is already running: `py deploy\stack.py status`.
4. Sign up on the site. The first account (user id 1) is the panel owner. Open `https://admin.example.com`,
   scan the 2FA secret into an authenticator app, and confirm.

## 3. Secrets

All secrets live in **Vault** (`127.0.0.1:8200`, file storage in `config\vault\data`, audit log in
`config\vault\audit.log`). Nothing secret is in the repository or in any `appsettings.json`.

| Secret | Who gets it |
|---|---|
| one internal key per service | that service, plus the services allowed to call it (`deploy\internal-acl.json`) |
| RCC access key | gateway, apiproxy, assetdelivery, badges, games, and RCC (via the registry) |
| arbiter key | arbiter, admin, thumbnails, games |
| Redis password | the 8 services that use Redis |
| Consul tokens | management: supervisor only; services: register/lookup only (default deny) |
| S3 keys | SeaweedFS, assetdelivery |
| admin 2FA encryption key | admin |
| Roblox importer cookie (optional) | admin |

Each service's Nomad task (`deploy\nomad_task.py`) hands it only the secrets in its row, as environment variables.

How Vault is protected:

- It listens on 127.0.0.1 only.
- **Unseal:** 3 shares, any 2 unseal it. Two shares are stored DPAPI-encrypted (machine scope) in
  `config\vault-unseal.dpapi`, so Vault's task can unseal it after a reboot. `config\` is readable only by the
  service account, SYSTEM and Administrators. If you'd rather unseal by hand after every boot, delete that file.
- **Root token:** revoked as soon as setup is done. To get one again, run `vault operator generate-root` with 2 shares.
- **AppRoles:** the services' tasks log in as `watchdog` (the name from before Nomad), which can read only. Rotation logs in as `rotator`, which can
  read and write the secrets and roll AppRole credentials, and nothing else. Both are bound to 127.0.0.1 with 1-hour tokens.
- **Dev boxes:** `install.ps1 -Secrets file` keeps everything in `config\secrets.json` instead. Never use it on a server.

## 4. Rotation

```powershell
py deploy\rophix.py status              # age of every secret, DUE marks
py deploy\rophix.py rotate internal     # or rcc, arbiter, redis, consul, s3, mfa, vault, all
py deploy\rophix.py rotate --due        # what the daily task runs
```

| Kind | Policy | How it rotates without breaking things |
|---|---|---|
| internal | 30 days | New keys for every service. The old keys stay accepted during one rolling restart, then a second pass removes them. |
| arbiter | 30 days | New key, then restarts the arbiter and its three callers. |
| consul | 30 days | New service token is created, services restart, the old token is deleted. |
| vault | 30 days | Vault's encryption key (`sys/rotate`) and both AppRole secret IDs. Old secret IDs are destroyed. |
| redis | 90 days | `CONFIG SET requirepass`, saved with `CONFIG REWRITE`, then the 8 Redis users restart. |
| s3 | 90 days | New SeaweedFS identity, then SeaweedFS and assetdelivery restart. |
| rcc | 90 days | Needs an admin prompt (registry). The daily task only reports it as due; run `rotate rcc` yourself. |
| mfa | 180 days | New key. The old one still decrypts, and each admin's 2FA secret is re-encrypted on their next code. |

## 5. Game binaries

This repository has no Roblox client, Studio or RCCService binaries. Bring your own 2021 builds:

- **RCCService:** run `RophixRCCServiceBootstrapper.exe -arbiter <repo>\arbiter`. It deploys RCC into
  `arbiter\RCC\version-x` and points the arbiter at it. The RCC key goes into the registry via `tools\set-rcc-key.ps1`
  (the installer already ran it).
- **Client and Studio:** publish your builds to your setup host. The bootstrapper (`bootstrapper\`) installs and patches
  them. The client is patched in place, so the domain inside the client must keep the length of the original string.
  `rophix.py set-domain` warns you about that.
- **Player launcher anticheat:** key, build, publish and enforcement are in [ANTICHEAT.md](ANTICHEAT.md).

## 6. Day to day

| Command | What it does |
|---|---|
| `py deploy\stack.py status \| start \| stop \| restart <name> \| logs <name> [n]` | the stack (`rphx <command>` is the same). `start` runs the ROPHIX task and submits the job |
| `py deploy\stack.py scale add <name> <n> \| remove <name> \| auto` | copies of a service (the autoscaler keeps at least that many) |
| `py deploy\stack.py deploy` | resubmit the job after changing `SERVICES`, `config\rophix.json` or the scales |
| `py deploy\stack.py rebuild <name>` | deploy a code change to **one** service: builds at low priority into `build-staging\<name>` while the old copy keeps serving, then stops it, swaps the files in, starts it and waits until Consul lists the new copy (seconds of downtime). One service at a time, never in a loop over all of them |
| `py deploy\rophix.py set-domain <domain>` | rewrites the domain across the source, then rebuild |
| `Admin:AllowedNetworks` | `config\rophix.json` → `adminAllowedNetworks`, e.g. `["100.64.0.0/10"]` keeps the panel on your VPN |

## 7. More than one machine

Everything above is one machine. To spread the services out, give each machine **roles**:

| Role | Runs | Notes |
|---|---|---|
| `vault` | Vault | Exactly one machine, the one you ran `init` on. Keeps the secrets and the cluster CA. |
| `consul-server` | Consul server | 1 or 3 machines. Every machine runs a Consul agent anyway. |
| `edge` | gateway | Next to Apache, which still proxies to `127.0.0.1:5000`. |
| `core` | the 25 API services | Add more `core` machines to scale out; the gateway spreads requests across them through Consul. |
| `admin` | admin panel | |
| `storage` | SeaweedFS + assetdelivery | Kept together so S3 stays on loopback. |
| `arbiter` | RCC + game servers | Your game machine(s). Needs the RCC binaries. |
| `data` | SQL Server + Redis | Windows services you install; `data-node.ps1` sets them up. |

**On the first machine** (already installed with `install.ps1`):

```powershell
py deploy\rophix.py cluster-init --address 10.0.0.11 --sql 10.0.0.12\SQLEXPRESS --redis 10.0.0.12:6380 --arbiter https://10.0.0.13:64990
py deploy\stack.py stop; py deploy\stack.py start      # consul + vault come back in cluster mode
py deploy\rophix.py add-node data1 --address 10.0.0.12 --roles data,core
py deploy\rophix.py add-node game1 --address 10.0.0.13 --roles arbiter
powershell -File deploy\cluster-firewall.ps1   # again after each add-node
```

**On each new machine** (fresh clone, elevated), with the three values `add-node` printed:

```powershell
powershell -ExecutionPolicy Bypass -File deploy\install.ps1 -JoinVault https://10.0.0.11:8200 -JoinCaSha256 <fingerprint> -JoinToken <token>
schtasks /Run /TN ROPHIX
```

What you get:

- **Discovery:** services listen on the machine's address on fixed ports (`deploy/cluster.py` `PORTS`, 7001 to 7030) and
  register that address in Consul. Callers pick any healthy copy.
- **Mutual TLS between services.** Every service, the gateway and the arbiter present a 30-day certificate from the
  cluster CA (`rotate tls`, daily task) and only accept peers from that CA. Without a cluster certificate a service
  answers nothing but `/internal/health`. The service keys and caller allowlist still apply on top.
- **Consul:** a real cluster with gossip encryption, TLS on RPC and default-deny ACLs. Servers hold the management
  token, agents only an agent token.
- **Vault:** the TLS listener on the LAN uses its own CA.
  - **Joining:** a new machine pins the CA by fingerprint. Its join token is wrapped, single use and valid for one hour.
  - **Access:** each machine logs in with its own AppRole, bound to its IP, and can read only the secrets of the
    services its roles run. Rotation on the vault machine writes those per-service copies, and each machine restarts
    the affected services by itself within a minute.
- **SQL Server and Redis:** TLS with the data machine's cluster certificate. Every service has its own SQL login,
  which owns only its own database.
- **Firewall:** each port is open only to the other cluster machines (`cluster-firewall.ps1`).

## Security model in one paragraph

Only Apache listens on the network. Every service listens on 127.0.0.1. The gateway never forwards service keys and
never routes `/i1` or `/internal`. Each service checks *who* is calling with a per-service key and a caller allowlist.
The arbiter, Consul, Redis and Vault all require their own credentials, even from the same machine, because
game scripts run on this box too. The stack runs as an account without admin rights. The admin panel needs the site
login **and** a TOTP code, uses a host-only `SameSite=Strict` session, can be limited to your networks, and logs every
change with the real client IP.

## 8. How the stack runs (Nomad)

- **Boot:** the `ROPHIX` task runs `bins\nomad\nomad.exe agent -config=config\nomad.hcl` as the service account. It starts
  at boot and checks every 5 minutes that the agent is still up. `deploy\boot-task.ps1` (re)creates it.
- **The agent:** one Nomad server + client on this machine, on 127.0.0.1:4646 with ACLs. The management token is in
  `config\nomad.token`; make yourself a token with `nomad acl token create -type=management`. UI: `http://127.0.0.1:4646/ui`.
  A heartbeat that comes in late on a busy box doesn't take tasks down (`heartbeat_grace`, and `disconnect` keeps them).
- **The job `rophix`:** one group per service of `deploy\stack.py` `SERVICES` (`py deploy\stack.py job` prints it). Each
  task runs `deploy\nomad_task.py <service>`, which waits for Vault, starts the service with its secrets and lives as long
  as it does, so Nomad restarts it 5 seconds after it stops. After Vault it unseals it, after Consul it sets up the ACLs.
- **Autoscaling:** the `autoscaler` group (`deploy\autoscale.py`) measures each service's CPU (Nomad can't measure
  Windows tasks) and moves its copy count: up when the last minute needs more than 0.5 core per copy, down one copy
  after 5 calm minutes. `stack.py` `AUTOSCALE` lists the services that can run several copies (1 to 3 each); not Games
  (join state in memory), RealTime (SignalR connections), the gateway and relay (fixed ports) or the singletons.
  Tune in `config\rophix.json`: `"autoscaleTarget": 0.5`, `"autoscale": {"Roblox.Thumbnails": {"max": 5}}`, or
  `"autoscale": false`. Its token (`config\nomad-autoscale.token`) can only read the job and change counts.
- **Consul registration:** the gateway finds services through Consul, so a service Consul doesn't list answers
  "No Service Found" while Nomad still shows it healthy. Consul drops a service whose health check fails for a minute
  (a busy box). Two things put it back: every service checks every 15s that it's still listed and registers again if
  not (`Roblox.ServiceDiscovery` `RunService`, logs "consul had dropped ..."), and the autoscaler restarts a service
  that runs but has been missing for over 75s (logs "consul backstop: ..." in `logs\stack.log`; one box only).
- **Cluster:** each machine runs its own agent with the services of its roles; the `secrets-watch` group restarts a
  service when a rotation on the vault machine changes its secrets.
- **Web client:** `play.<domain>/<placeId>` is the browser client (files from `deploy\play\sync.sh`, page in
  `deploy\play\site`). Its TCP/UDP goes through `relay.<domain>` (`relay\relay.js`, the `relay` group), which reaches only
  this site over HTTPS (never the admin panel) and the game server UDP ports, and passes the player's own address on
  (PROXY protocol to Apache on 127.0.0.1:8443), so the backend never sees relayed players as this machine.

## 9. A second stack on one machine (staging)

Staging runs next to prod on the same machine, both live at once. It is its own folder with its own copy of the
code, domain, ports, Nomad agent, Consul, Vault, SeaweedFS, Redis, SQL databases (`staging_users`, ...) and startup
task (`ROPHIX staging`). It shares only SQL Server Express, Apache and the service account, so breaking it (or its RCC)
doesn't touch prod. `deploy\instance.py` sets it up. Every deploy tool reads `config\rophix.json` from the folder it
runs in: `"instance"`, `"ports"`, `"sqlDatabasePrefix"`, `"env"` and `"rccDir"` are what make a folder staging. Prod has
none of these keys and keeps its built-in ports and names.

The domain is local: pick one the same length as prod's (`rophix.lol` is 10 characters, e.g. `rophx.test`) so the
patched client works. It resolves through the hosts file and gets its certificate from a local CA that only this
machine trusts. Nothing public changes.

**Make it** (elevated, from the prod folder):

```powershell
py deploy\instance.py create staging --dir C:\ROPHIX\rophix-staging --domain rophx.test
py deploy\instance.py ca     --dir C:\ROPHIX\rophix-staging   # local CA (trusted here) + wildcard cert in C:\certs\rophix-staging
py deploy\instance.py hosts  --dir C:\ROPHIX\rophix-staging   # every staging hostname -> 127.0.0.1
py deploy\instance.py apache --dir C:\ROPHIX\rophix-staging   # conf\extra\rophix-staging.conf, included, config tested
& C:\Apache24\bin\httpd.exe -k restart                         # graceful: prod keeps serving
py deploy\instance.py build  --dir C:\ROPHIX\rophix-staging   # services, website, panel (low priority, one at a time)
```

`create` copies the code (no `bin`, `obj`, `config`, `logs`, `bins` data or `node_modules`; those are junctions to
prod's), copies the programs from `bins` and Memurai's exe into `bins\redis`, writes `config\rophix.json` and swaps the
domain with `set-domain`. It also gives the service account rights on the folder. It never resets that account's
password (that would break prod's task). The Discord bot is scaled to 0, since one bot token can have only one
connection and that's prod's. The web client relay stays off until `webclient` (below). The arbiter keeps no RCC
warm (`"env"` in its config).

**Then in the staging folder** (elevated):

```powershell
cd C:\ROPHIX\rophix-staging
py deploy\rophix.py init                                   # its own vault (port 28200) and secrets, redis config
powershell -File deploy\boot-task.ps1 -Account rophix-svc   # "ROPHIX staging" task; the new password is stored in prod's task too
py deploy\stack.py start
py deploy\rophix.py rcc-key-from-registry                  # RCC reads one machine-wide key: prod's
py deploy\stack.py restart gateway                         # (and apiproxy, assetdelivery, badges, games, arbiter)
```

Open `https://www.rophx.test`. The first account made there owns staging's admin panel (`https://admin.rophx.test`).

**Web client on staging** (elevated, from prod): `play.rophx.test/<placeId>` and its relay.

```powershell
py deploy\instance.py webclient --dir C:\ROPHIX\rophix-staging   # engine copy in htdocs\play-staging, relay on
py deploy\instance.py apache --dir C:\ROPHIX\rophix-staging      # adds play, relay and the relay ingress (127.0.0.1:28443)
& C:\Apache24\bin\httpd.exe -k restart
```

`webclient` copies prod's engine (`htdocs\play`, from `deploy\play\sync.sh`) and swaps the domain inside its bytes
(same length, so nothing moves), takes the page from staging's `deploy\play\site` and serves it uncompressed, which
is fine over loopback. Run it again after prod's engine changes. The staging relay reaches only `*.rophx.test`
through its own ingress and staging's game server ports, never prod.

**Client and Studio on staging** (elevated, from prod): `Rophix Player - staging` and `Rophix Studio - staging`.

```powershell
py deploy\instance.py bootstrapper --dir C:\ROPHIX\rophix-staging
```

This builds the bootstrappers with `-DROPHIX_CHANNEL=staging`. A channel build installs next to prod's on the same
Windows account and touches nothing of prod's. It uses `%LocalAppData%\Rophix - staging`, `HKCU\Software\Rophix - staging`,
the `rophix-player-staging:` and `rophix-studio-staging:` protocols, its own shortcuts and uninstall entries, and no
`.rbxl` associations. It has no anticheat and isn't signed. The command then fills `C:\ROPHIX\rophix-setup-staging\cdn`
with prod's current Player, Studio and RCC versions. Packages that mention prod's domain, or hold a `cacert.pem`, are
rebuilt with `rophx.test` and the local CA. The rest are hard links to prod's files. Staging's ClientSettings serves
from there and tells the site its channel, so staging's Play and Edit buttons fire the staging protocols. Staging's
admin deploy page points there too, never at prod's CDN. Run it again after prod publishes a new client. Install from
`https://setup.rophx.test/RophixPlayerLauncher.exe`.

**Staging's own builds** (a newer client, your RCC), from prod, elevated:

```powershell
py tools\fetch_client.py version-5529de7258194b8f --out C:\ROPHIX\rophix-client-2023\Player
py deploy\instance.py publish player --dir C:\ROPHIX\rophix-staging --src C:\ROPHIX\rophix-client-2023\Player
```

`publish` packs the folder with prod's `rophix-setup\publish.py` into a scratch folder and makes it staging's (domain,
local CA, staging launcher, manifests) in `rophix-setup-staging\cdn`. Prod's CDN isn't touched. The product is then
staging's own (`instance-owned.json` in that CDN), so `instance.py bootstrapper` keeps it and goes on mirroring prod
for the rest. `publish player --release` gives it back to prod's mirror. `studio` and `rcc` work the same way.

**Day to day:**

| What | How |
|---|---|
| prod's current code (committed or not) to staging | from prod: `py deploy\instance.py sync --dir C:\ROPHIX\rophix-staging`, then `py deploy\stack.py rebuild <service>` in staging |
| RCC quits at start ("Trust check failed" / SslVerificationFail) | from prod (elevated): `py deploy\instance.py rcc --dir C:\ROPHIX\rophix-staging`. It swaps the domain in each `RCCService.exe` (its host allow-list) and adds the local CA to its own `ssl\cacert.pem`. `ca` runs it too |
| staging's own RCC build | put it in staging's `arbiter\RCC\<folder>`, set `"rccDir": "RCC/<folder>"` in its `config\rophix.json` (`"rccExe"` if the exe isn't `RCCService.exe`), `py deploy\stack.py restart arbiter` |
| what it listens on | `py deploy\instance.py ports --dir C:\ROPHIX\rophix-staging` |
| it ran as you once (no task yet) and now the service account can't open its databases | `py deploy\instance.py sqlgrant --dir C:\ROPHIX\rophix-staging` |
| Discord signup/login on staging | in staging: `py deploy\rophix.py set-discord` with prod's application id + secret and no bot token, add the redirect it prints in the Discord developer portal, then `py deploy\stack.py scale add discord 1` |
| stop it when not in use | `py deploy\stack.py stop` in staging (frees its memory: prod's stack alone uses about 5 GB) |
| promote a change | it's the same code: `py deploy\stack.py rebuild <service>` in prod |

Sync never touches staging's `config`, `logs`, `bins`, its flag data (`Roblox.ClientSettings\Data`) or its
`arbiter\RCC`. RCC rotation is skipped in staging (the registry key is prod's): after prod rotates it, run
`rcc-key-from-registry` there again. Other PCs can reach staging only if you add the hosts lines
(`instance.py hosts --print`), trust `config\certs\ca.pem` there and widen `Require ip` in `rophix-staging.conf`.
Memurai's developer edition stops after a while; Nomad starts staging's Redis again, and only sessions are lost.
