<#
ROPHIX deploy-from-zero. run once, as Administrator, from a fresh clone:

git clone --recurse-submodules <repo> rophix
cd rophix
powershell -ExecutionPolicy Bypass -File deploy\install.ps1 -Domain example.com

what it does (every step is safe to re-run):
1. checks prerequisites, installs the .NET SDKs if missing (SQL Server Express, Memurai/Redis, Node, Python
and the web server are checked and linked, install them first)
2. downloads consul, vault, seaweedfs and nomad at pinned versions and checks their SHA-256
3. creates the low-privilege account the whole stack runs as (-ServiceAccount, default rophix-svc):
no admin rights, read-only on the code, write only on logs/data, its own SQL login with dbcreator
4. blocks the internal ports in the firewall (defense in depth, they only listen on 127.0.0.1 anyway)
5. rophix.py init: fresh random secrets in Vault (unseal shares are printed ONCE, save them)
6. puts the RCC access key in the registry, builds everything (and the web client relay, and play.<domain>'s files)
7. registers the "ROPHIX" startup task: the Nomad agent as the service account, at boot and checked every 5 minutes
   (deploy\boot-task.ps1); submits the job that runs every service (py deploy\stack.py deploy); daily secret rotation
-HardenApache also moves Apache from LocalSystem to LocalService

not done for you (and not in this repository): the 2021 client / Studio / RCCService binaries, TLS certificates,
DNS. see deploy\README.md
#>
param(
	[string]$Domain = "rophix.lol",
	[string]$ServiceAccount = "rophix-svc",
	[switch]$NoServiceAccount,
	[switch]$HardenApache,
	[switch]$SkipBuild,
	[ValidateSet("vault", "file")][string]$Secrets = "vault",
	# another machine of a cluster: the three values `rophix.py add-node` printed on the vault machine
	[string]$JoinVault,
	[string]$JoinCaSha256,
	[string]$JoinToken
)
$Joining = [bool]$JoinVault
$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"
$Root = Split-Path -Parent $PSScriptRoot
Set-Location $Root

function Step($m) { Write-Host "`n== $m" -ForegroundColor Cyan }
function Warn($m) { Write-Host "   ! $m" -ForegroundColor Yellow }
function Ok($m) { Write-Host "   $m" -ForegroundColor Green }

if (-not ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
	throw "Run this from an elevated (Administrator) PowerShell."
}

# ---------------------------------------------------------------- 1. prerequisites
Step "prerequisites"
$missing = @()
if (-not (Get-Command py -ErrorAction SilentlyContinue)) { $missing += "Python 3.10+ with the py launcher: https://www.python.org/downloads/windows/" }
if (-not (Get-Command node -ErrorAction SilentlyContinue)) { $missing += "Node.js 20 LTS (builds the website and panel): https://nodejs.org/" }
if (-not $Joining -and -not (Get-Service 'MSSQL$SQLEXPRESS' -ErrorAction SilentlyContinue)) { $missing += "SQL Server Express (instance name SQLEXPRESS): https://www.microsoft.com/sql-server/sql-server-downloads" }
if (-not $Joining -and -not (Get-Service Memurai, Redis -ErrorAction SilentlyContinue)) { $missing += "Memurai (Redis for Windows), listening on 127.0.0.1:6379: https://www.memurai.com/get-memurai" }
if ($missing.Count) { $missing | ForEach-Object { Warn "missing: $_" }; throw "install the missing prerequisites, then run this again" }

$sdks = (& dotnet --list-sdks 2>$null) -join "`n"
foreach ($ch in "8.0", "10.0") {
	if ($sdks -notmatch "(?m)^$([regex]::Escape($ch.Split('.')[0]))\.") {
		Write-Host "   installing .NET SDK $ch"
		$inst = Join-Path $env:TEMP "dotnet-install.ps1"
		Invoke-WebRequest -UseBasicParsing https://dot.net/v1/dotnet-install.ps1 -OutFile $inst
		& $inst -Channel $ch -InstallDir "$env:ProgramFiles\dotnet"
	}
}
Ok "python, node, sql express, redis, .net 8 + 10"

# ---------------------------------------------------------------- 2. third-party servers
Step "consul, vault, seaweedfs, nomad (pinned, sha256 checked)"
$bins = @(
	@{ name = "vault";   url = "https://releases.hashicorp.com/vault/2.2.1/vault_2.2.1_windows_amd64.zip";   sha = "EC0544B354ADF70E11DB5247B9FA5E7046F70BF0C654944E0095780B5F056342"; exe = "vault.exe" },
	@{ name = "consul";  url = "https://releases.hashicorp.com/consul/2.0.3/consul_2.0.3_windows_amd64.zip"; sha = "B7C642E81FD2724F207E4CF2AEC3D145302556BE31B0B24BD17D3D5507033BCA"; exe = "consul.exe" },
	@{ name = "seaweed"; url = "https://github.com/seaweedfs/seaweedfs/releases/download/4.46/windows_amd64.zip"; sha = "D89D62FB56595F9AD2F5E62FC76943CDED478CF40D0FE69868B52488A8D1D339"; exe = "weed.exe" },
	# runs every service (deploy\stack.py, deploy\nomad.py)
	@{ name = "nomad";   url = "https://releases.hashicorp.com/nomad/2.1.1/nomad_2.1.1_windows_amd64.zip";   sha = "B15FABB13A86A270B6E673EF93DD47E368463D516B958FEA86D571227B27D8F2"; exe = "nomad.exe" }
)
foreach ($b in $bins) {
	$dir = Join-Path $Root "bins\$($b.name)"
	if (Test-Path (Join-Path $dir $b.exe)) { Ok "$($b.name) present"; continue }
	New-Item -ItemType Directory -Force $dir | Out-Null
	$zip = Join-Path $env:TEMP "$($b.name)-rophix.zip"
	Invoke-WebRequest -UseBasicParsing $b.url -OutFile $zip
	$h = (Get-FileHash $zip -Algorithm SHA256).Hash
	if ($h -ne $b.sha) { Remove-Item $zip; throw "$($b.name): sha256 mismatch ($h), refusing to use it" }
	Expand-Archive $zip -DestinationPath $dir -Force
	Remove-Item $zip
	Ok "$($b.name) installed"
}

# ---------------------------------------------------------------- 3. service account
New-Item -ItemType Directory -Force (Join-Path $Root "config"), (Join-Path $Root "logs") | Out-Null
$settingsFile = Join-Path $Root "config\rophix.json"
$settings = if (Test-Path $settingsFile) { Get-Content $settingsFile -Raw | ConvertFrom-Json } else { [pscustomobject]@{} }
$account = $null
if (-not $NoServiceAccount) {
	Step "service account $ServiceAccount"
	$account = "$env:COMPUTERNAME\$ServiceAccount"
	Add-Type -AssemblyName System.Web
	$password = [System.Web.Security.Membership]::GeneratePassword(40, 8)  # never shown or stored: only the scheduled task holds it
	$secure = ConvertTo-SecureString $password -AsPlainText -Force
	if (Get-LocalUser $ServiceAccount -ErrorAction SilentlyContinue) {
		Set-LocalUser $ServiceAccount -Password $secure
		Ok "exists, password reset for the task"
	} else {
		New-LocalUser $ServiceAccount -Password $secure -PasswordNeverExpires -UserMayNotChangePassword -Description "ROPHIX services (no admin)" | Out-Null
		Ok "created (member of no admin group)"
	}
	# stored password tasks need "log on as a batch job", server only gives it to admins by default
	$sid = (New-Object Security.Principal.NTAccount $account).Translate([Security.Principal.SecurityIdentifier]).Value
	$cfg = Join-Path $env:TEMP "rophix-rights.inf"; $db = Join-Path $env:TEMP "rophix-rights.sdb"
	secedit /export /cfg $cfg /areas USER_RIGHTS | Out-Null
	$lines = Get-Content $cfg
	$line = $lines | Where-Object { $_ -match '^SeBatchLogonRight' }
	if (-not ($line -and $line -match [regex]::Escape($sid))) {
		if ($line) { $lines = $lines -replace '^(SeBatchLogonRight\s*=.*)$', "`$1,*$sid" }
		else { $lines = $lines -replace '^\[Privilege Rights\]$', "[Privilege Rights]`r`nSeBatchLogonRight = *$sid" }
		$lines | Set-Content $cfg -Encoding Unicode
		secedit /configure /db $db /cfg $cfg /areas USER_RIGHTS | Out-Null
		Ok "log on as a batch job granted"
	}
	Remove-Item $cfg, $db -ErrorAction SilentlyContinue

	# code: read + run only. logs, config, data folders: modify. nothing else on the box
	icacls $Root /grant "${account}:(OI)(CI)RX" /T /Q | Out-Null
	foreach ($w in "logs", "config", "bins\seaweed", "bins\consul", "bins\vault", "bins\nomad", "Roblox\src\services\Roblox.ClientSettings\Data", "Roblox\src\services\Roblox.Admin\wwwroot") {
		$p = Join-Path $Root $w
		if (Test-Path $p) { icacls $p /grant "${account}:(OI)(CI)M" /T /Q | Out-Null }
	}
	$arb = if ($settings.arbiterDir) { Join-Path $Root $settings.arbiterDir } else { Join-Path $Root "arbiter" }
	if (Test-Path $arb) { icacls $arb /grant "${account}:(OI)(CI)M" /T /Q | Out-Null } # rcc writes job files and logs next to itself

	# sql: its own login, can create the service databases (it owns what it creates) and use the existing ones
	$dbs = "admin", "users", "auth", "accountinfo", "accountsettings", "assetdelivery", "avatar", "badges", "catalog", "chat", "economy",
		"followings", "friends", "games", "groups", "inventory", "notifications", "premiumfeatures", "privatemessages", "thumbnails",
		"usermoderation", "apiproxy"
	$hasSql = [bool](Get-Service 'MSSQL$SQLEXPRESS' -ErrorAction SilentlyContinue)  # cluster machines without sql use their own sql logins
	if ($hasSql) {
	$cn = New-Object System.Data.SqlClient.SqlConnection "Server=.\SQLEXPRESS;Integrated Security=true;TrustServerCertificate=true"
	$cn.Open()
	function Sql($q) { $c = $cn.CreateCommand(); $c.CommandText = $q; [void]$c.ExecuteNonQuery() }
	Sql "IF SUSER_ID(N'$account') IS NULL CREATE LOGIN [$account] FROM WINDOWS"
	Sql "ALTER SERVER ROLE dbcreator ADD MEMBER [$account]"
	foreach ($db in $dbs) {
		Sql "IF DB_ID(N'$db') IS NOT NULL EXEC(N'USE [$db]; IF USER_ID(N''$account'') IS NULL CREATE USER [$account] FOR LOGIN [$account]; ALTER ROLE db_owner ADD MEMBER [$account];')"
	}
	$cn.Close()
	}
	Ok "file + sql rights set"
	$settings | Add-Member -Force serviceAccount $account
}
$settings | Add-Member -Force domain $Domain
$settings | ConvertTo-Json | Set-Content $settingsFile -Encoding UTF8

# redis rewrites its own config when rophix.py sets the password
$memConf = "$env:ProgramFiles\Memurai\memurai.conf"
if (Test-Path $memConf) { icacls $memConf /grant "*S-1-5-20:M" /Q | Out-Null } # NETWORK SERVICE

# ---------------------------------------------------------------- 4. firewall
Step "firewall"
$internal = "5000,8200,8300-8302,8500,8600,6379,9333,8080,8888,8333,18080,18333,18888,19333,9101,64000-64100,64989-65010,4646-4648,6420,8443"
if (-not (Get-NetFirewallRule -DisplayName "ROPHIX internal ports" -ErrorAction SilentlyContinue)) {
	New-NetFirewallRule -DisplayName "ROPHIX internal ports" -Direction Inbound -Action Block -Protocol TCP -LocalPort $internal.Split(",") | Out-Null
}
if (-not (Get-NetFirewallRule -DisplayName "ROPHIX web" -ErrorAction SilentlyContinue)) {
	New-NetFirewallRule -DisplayName "ROPHIX web" -Direction Inbound -Action Allow -Protocol TCP -LocalPort 80, 443 | Out-Null
}
if (-not (Get-NetFirewallRule -DisplayName "ROPHIX game servers" -ErrorAction SilentlyContinue)) {
	New-NetFirewallRule -DisplayName "ROPHIX game servers" -Direction Inbound -Action Allow -Protocol UDP -LocalPort 53640-53660 | Out-Null
}
Ok "internal ports blocked inbound, 80/443 + game udp open"

# ---------------------------------------------------------------- 5. secrets
Step "secrets ($Secrets)"
if ((Test-Path (Join-Path $Root "config\vault-approle.json")) -or (Test-Path (Join-Path $Root "config\secrets.json"))) {
	Ok "already initialized (rotate with: py deploy\rophix.py rotate all)"
} elseif ($Joining) {
	& py -I deploy\rophix.py join --vault $JoinVault --ca-sha256 $JoinCaSha256 --token $JoinToken
	if ($LASTEXITCODE) { throw "join failed" }
	& powershell -NoProfile -ExecutionPolicy Bypass -File deploy\cluster-firewall.ps1
} else {
	& py -I deploy\rophix.py init --backend $Secrets --domain $Domain
	if ($LASTEXITCODE) { throw "rophix.py init failed" }
}
$roles = @((Get-Content $settingsFile -Raw | ConvertFrom-Json).roles)
if (-not $Joining -or $roles -contains "arbiter") {
	& powershell -NoProfile -ExecutionPolicy Bypass -File tools\set-rcc-key.ps1
	# rcc sends this key, every game server call 403s without it
	if ($LASTEXITCODE) { Warn "rcc key not set: start the stack, then run tools\set-rcc-key.ps1 and rphx restart arbiter" }
}
if ($roles -contains "data") { & powershell -NoProfile -ExecutionPolicy Bypass -File deploy\data-node.ps1 }

# ---------------------------------------------------------------- 6. build
if (-not $SkipBuild) {
	Step "build"
	if ($Domain -ne "rophix.lol" -and -not (Select-String -Quiet -Path Roblox\src\services\Roblox.Gateway\appsettings.json -Pattern ([regex]::Escape($Domain)))) {
		& py -I deploy\rophix.py set-domain $Domain
	}
	dotnet build Roblox\Roblox.sln -c Debug --nologo -v q -clp:ErrorsOnly; if ($LASTEXITCODE) { throw "backend build failed" }
	dotnet build arbiter\rophix-arbiter.csproj -c Debug --nologo -v q -clp:ErrorsOnly; if ($LASTEXITCODE) { throw "arbiter build failed" }
	Push-Location admin-panel; npm ci --no-audit --no-fund; npm run build; Pop-Location
	if (Test-Path frontend\package.json) { Push-Location frontend; npm ci --no-audit --no-fund; npm run build; Pop-Location }
	else { Warn "frontend submodule is empty: git submodule update --init, then build it (npm ci; npm run build)" }
	# the web client's relay (relay.<domain>): node under its own name, so it shows up as itself in the process list
	New-Item -ItemType Directory -Force bins\relay | Out-Null
	Copy-Item (Get-Command node).Source bins\relay\rophix-relay.exe -Force
	Push-Location relay; npm ci --no-audit --no-fund --omit=dev; Pop-Location
	Ok "built"
}

# play.<domain>: the web client's files into apache's htdocs\play (deploy\play\sync.sh, needs git bash for curl + brotli)
$apacheSvc = Get-CimInstance Win32_Service | Where-Object { $_.PathName -match 'httpd\.exe' } | Select-Object -First 1
$bash = Join-Path $env:ProgramFiles "Git\bin\bash.exe"
$apacheRoot = if ($apacheSvc) { Split-Path (Split-Path ($apacheSvc.PathName -replace '^"([^"]+)".*$', '$1')) } else { $null }
if (-not $apacheRoot) { Warn "no Apache service found: play.$Domain's files not installed (later: sh deploy/play/sync.sh)" }
elseif (-not (Test-Path $bash)) { Warn "no Git Bash: play.$Domain's files not installed (later, from git bash: sh deploy/play/sync.sh)" }
elseif (Test-Path (Join-Path $apacheRoot "htdocs\play\g\rophix2021\roblox.wasm")) { Ok "play.$Domain files present (update: sh deploy/play/sync.sh)" }
else {
	Step "play.$Domain files"
	$env:WEB = ($apacheRoot -replace '\\', '/') + "/htdocs"
	$env:SIZES = ($apacheRoot -replace '\\', '/') + "/conf/extra/rophix-play-sizes.conf"
	& $bash -lc ("cd '" + ($Root -replace '\\', '/') + "' && sh deploy/play/sync.sh")
	if ($LASTEXITCODE) { Warn "sync.sh failed: play.$Domain won't work until it runs" } else { Ok "play.$Domain files installed" }
}

# ---------------------------------------------------------------- 7. run as the service account
Step "startup task + job"
# the nomad agent starts at boot as the service account, logged on or not (and is checked every minute); it runs every
# service. boot-task.ps1 also turns on crash recovery for apache, sql server and postgres
$password = $null   # (boot-task.ps1 sets its own: only the task keeps it)
if ($account) { & powershell -NoProfile -ExecutionPolicy Bypass -File deploy\boot-task.ps1 -Account $account }
else { & powershell -NoProfile -ExecutionPolicy Bypass -File deploy\boot-task.ps1; Warn "no service account: the stack runs as the user who registered the task" }
if ($LASTEXITCODE) { throw "startup task failed" }
schtasks /Run /TN ROPHIX | Out-Null
& py -I deploy\stack.py deploy
if ($LASTEXITCODE) { Warn "job not submitted yet: once nomad answers, run py deploy\stack.py deploy" } else { Ok "nomad runs the stack (py deploy\stack.py status)" }
& py -I deploy\rophix.py schedule

# ---------------------------------------------------------------- apache (optional)
if ($HardenApache) {
	Step "apache off LocalSystem"
	$svc = Get-CimInstance Win32_Service | Where-Object { $_.PathName -match 'httpd\.exe' } | Select-Object -First 1
	if (-not $svc) { Warn "no Apache service found" } else {
		$apacheRoot = Split-Path (Split-Path ($svc.PathName -replace '^"([^"]+)".*$', '$1'))
		icacls (Join-Path $apacheRoot "logs") /grant "*S-1-5-19:(OI)(CI)M" /T /Q | Out-Null   # LOCAL SERVICE
		icacls $apacheRoot /grant "*S-1-5-19:(OI)(CI)RX" /T /Q | Out-Null
		Select-String -Path (Join-Path $apacheRoot "conf\extra\*.conf"), (Join-Path $apacheRoot "conf\*.conf") -Pattern 'SSLCertificate(Key)?File\s+"?([^"\s]+)' |
			ForEach-Object { $_.Matches[0].Groups[2].Value } | Sort-Object -Unique | ForEach-Object { if (Test-Path $_) { icacls (Split-Path $_) /grant "*S-1-5-19:(OI)(CI)R" /T /Q | Out-Null } }
		sc.exe config $svc.Name obj= "NT AUTHORITY\LocalService" password= "" | Out-Null
		Restart-Service $svc.Name
		Ok "$($svc.Name) now runs as LocalService"
	}
}

Write-Host "`nDone. Next:" -ForegroundColor Green
Write-Host "  - web server: deploy\apache\rophix.conf (copy into your Apache conf, set the certificate paths; needs mod_ssl, mod_proxy,"
Write-Host "    mod_proxy_http, mod_proxy_wstunnel, mod_rewrite, mod_headers and mod_remoteip for the relay)"
Write-Host "  - RCC + client binaries: deploy\README.md section 'Game binaries'"
Write-Host "  - running already: py deploy\stack.py status   (stop / start / restart <name> / logs <name> / scale)"
Write-Host "  - admin panel: sign up on the site (first account = user 1 = owner), open admin.$Domain, set up 2FA"
