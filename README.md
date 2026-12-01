# ROPHIX

A self-hosted 2021-era game platform backend: website and API services (ASP.NET Core, one service per API area),
an admin panel, an RCC arbiter that runs game servers and renders thumbnails, and a bootstrapper for the client.

> Work in progress. Not affiliated with or endorsed by Roblox Corporation. No Roblox binaries are included.

| Folder | What |
|---|---|
| `Roblox/src/services` | 28 services behind `Roblox.Gateway` (Consul service discovery, SQL Server, Redis) |
| `Roblox/src/shared` | service discovery, service-to-service trust (`InternalTrust`), arbiter auth |
| `frontend` | website (git submodule) |
| `admin-panel` | admin panel source, built into `Roblox.Admin/wwwroot` |
| `arbiter` | RCC pool + game server manager |
| `bootstrapper` | client / Studio / RCC installers (C++) |
| `deploy` | deploy-from-zero: installer, secrets (Vault), rotation, Apache config |
| `deploy\stack.py` | the stack: what runs, with which secrets; HashiCorp Nomad runs it (`deploy\nomad.py`, autoscaling `deploy\autoscale.py`) |
| `relay` | Wisp relay for the browser client at play.<domain> (`deploy\play`) |

**Deploying:** see [deploy/README.md](deploy/README.md).

**Developing:** `git clone --recurse-submodules`, then `powershell -File deploy\install.ps1 -Secrets file -NoServiceAccount`
for a throwaway local box, then `py deploy\stack.py start`.
