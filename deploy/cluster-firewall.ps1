# cluster firewall for this machine, run elevated after cluster-init / join and again whenever a machine is added.
# only the other cluster machines get in, only on the ports this machine's roles actually serve. everything else stays
# default deny (the one box "ROPHIX internal ports" block rule goes away: a block rule would beat these allows)
$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $PSScriptRoot
$s = Get-Content (Join-Path $Root "config\rophix.json") -Raw | ConvertFrom-Json
if (-not $s.cluster) { throw "not a cluster machine (run rophix.py cluster-init or join first)" }
$me = $s.node.address
$peers = @($s.cluster.nodes | Where-Object { $_ -and $_ -ne $me })
if (-not $peers.Count) { Write-Host "no other machines yet, nothing to open"; return }
$roles = @($s.roles)

Set-NetFirewallProfile -Profile Domain, Private, Public -DefaultInboundAction Block
Get-NetFirewallRule -DisplayName "ROPHIX internal ports" -ErrorAction SilentlyContinue | Remove-NetFirewallRule
Get-NetFirewallRule -DisplayName "ROPHIX cluster *" -ErrorAction SilentlyContinue | Remove-NetFirewallRule

function Allow($name, $proto, $ports) {
	New-NetFirewallRule -DisplayName "ROPHIX cluster $name" -Direction Inbound -Action Allow -Protocol $proto -LocalPort $ports -RemoteAddress $peers | Out-Null
	Write-Host "  $name $proto $($ports -join ',') from $($peers -join ', ')"
}

# consul gossip + rpc, every machine
Allow "consul" TCP @("8300", "8301", "8302")
Allow "consul-udp" UDP @("8301", "8302")
if ($roles -contains "core" -or $roles -contains "admin" -or $roles -contains "storage" -or $roles -contains "all") { Allow "services" TCP @("7001-7030") }
if ($roles -contains "vault" -or $roles -contains "all") { Allow "vault" TCP @("8200") }
if ($roles -contains "arbiter" -or $roles -contains "all") { Allow "arbiter" TCP @("64990") }
if ($roles -contains "data") { Allow "sql" TCP @("1433"); Allow "redis" TCP @("6380") }
Write-Host "done"
