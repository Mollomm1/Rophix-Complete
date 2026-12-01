# Crash recovery for the Windows services the stack sits on (Apache, SQL Server, Postgres, Redis if it's a service):
# automatic start at boot, and restarted by the service control manager when they crash or exit with an error
# (5s, 15s, then every 60s; the count resets after a day up). Nomad, Vault, Consul and the Roblox services aren't Windows
# services: the ROPHIX task (boot-task.ps1) and nomad's restart policy look after those. Run as admin; boot-task.ps1 runs it.
$ErrorActionPreference = "Continue"
$patterns = 'httpd\.exe', 'sqlservr\.exe', 'pg_ctl\.exe|postgres\.exe', 'redis-server\.exe|memurai\.exe'
$found = Get-CimInstance Win32_Service | Where-Object { $p = $_.PathName; $patterns | Where-Object { $p -match $_ } }
if (-not $found) { Write-Host "service recovery: no Apache/SQL Server/Postgres/Redis services found"; exit 0 }
foreach ($s in $found) {
	if ($s.StartMode -eq "Disabled") { Write-Host "service recovery: $($s.Name) is disabled, left alone"; continue }
	if ($s.StartMode -ne "Auto") { sc.exe config $s.Name start= auto | Out-Null }
	sc.exe failure $s.Name reset= 86400 actions= restart/5000/restart/15000/restart/60000 | Out-Null
	sc.exe failureflag $s.Name 1 | Out-Null   # also when it stops itself with an error, not only on a crash
	if ($LASTEXITCODE) { Write-Warning "service recovery: couldn't set $($s.Name) (run as admin)" }
	else { Write-Host "service recovery: $($s.Name) restarts on failure" }
}
