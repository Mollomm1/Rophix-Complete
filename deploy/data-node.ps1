<#
the sql server + redis machine of a cluster (role "data"), run elevated after `rophix.py join` (or on the vault machine
if it is also the data machine). safe to re-run; -CertOnly just re-binds a renewed cert (rotate tls runs that).

  sql server: tls with this machine's cluster cert (forced), mixed auth, tcp 1433, one login per service that only
              owns its own database (admin: all of them). passwords come from vault, never shown
  redis:      tls on 6380 with the same cert, password from vault, plain 6379 stays loopback only
#>
param([switch]$CertOnly, [string]$Instance = "SQLEXPRESS")
$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $PSScriptRoot
$tls = Join-Path $Root "config\tls"

# --- cert into the machine store (sql server only takes certs from there)
$pem = [System.Security.Cryptography.X509Certificates.X509Certificate2]::CreateFromPemFile("$tls\node.pem", "$tls\node.key")
$pfxPass = [Guid]::NewGuid().ToString("N")
$pfx = Join-Path $env:TEMP ("rophix-" + [Guid]::NewGuid().ToString("N") + ".pfx")
[IO.File]::WriteAllBytes($pfx, $pem.Export("Pfx", $pfxPass))
$cert = Import-PfxCertificate -FilePath $pfx -CertStoreLocation Cert:\LocalMachine\My -Password (ConvertTo-SecureString $pfxPass -AsPlainText -Force)
Remove-Item $pfx
Write-Host "cert $($cert.Thumbprint) in LocalMachine\My"

# --- sql server
$inst = (Get-ItemProperty "HKLM:\SOFTWARE\Microsoft\Microsoft SQL Server\Instance Names\SQL").$Instance
if (-not $inst) { throw "no sql instance $Instance" }
$reg = "HKLM:\SOFTWARE\Microsoft\Microsoft SQL Server\$inst\MSSQLServer"
Set-ItemProperty "$reg\SuperSocketNetLib" -Name Certificate -Value $cert.Thumbprint.ToLower()
Set-ItemProperty "$reg\SuperSocketNetLib" -Name ForceEncryption -Value 1
# the sql service account must read the private key
$svc = Get-CimInstance Win32_Service -Filter "Name='MSSQL`$$Instance'"
$keyName = [System.Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPrivateKey($cert).Key.UniqueName
$keyFile = Get-ChildItem "$env:ProgramData\Microsoft\Crypto\Keys", "$env:ProgramData\Microsoft\Crypto\RSA\MachineKeys" -Recurse -ErrorAction SilentlyContinue | Where-Object Name -eq $keyName | Select-Object -First 1
if ($keyFile) { icacls $keyFile.FullName /grant "$($svc.StartName):R" /Q | Out-Null }
# old cluster certs out of the store
Get-ChildItem Cert:\LocalMachine\My | Where-Object { $_.Subject -like "*.node.rophix*" -and $_.Thumbprint -ne $cert.Thumbprint } | Remove-Item

if (-not $CertOnly) {
	Set-ItemProperty $reg -Name LoginMode -Value 2   # sql logins for the services, windows auth for you
	$tcp = "$reg\SuperSocketNetLib\Tcp"
	Set-ItemProperty $tcp -Name Enabled -Value 1
	Set-ItemProperty "$tcp\IPAll" -Name TcpPort -Value "1433"
	Set-ItemProperty "$tcp\IPAll" -Name TcpDynamicPorts -Value ""
}
Restart-Service "MSSQL`$$Instance" -Force
Write-Host "sql server: tls forced, restarted"

if (-not $CertOnly) {
	$sqlFile = Join-Path $env:TEMP ("rophix-" + [Guid]::NewGuid().ToString("N") + ".sql")
	& py -I (Join-Path $Root "deploy\rophix.py") sql-script $sqlFile
	if ($LASTEXITCODE) { throw "sql-script failed" }
	try {
		$cn = New-Object System.Data.SqlClient.SqlConnection "Server=.\$Instance;Integrated Security=true;TrustServerCertificate=true"
		$cn.Open()
		$cmd = $cn.CreateCommand(); $cmd.CommandText = Get-Content $sqlFile -Raw; [void]$cmd.ExecuteNonQuery()
		$cn.Close()
	} finally { Remove-Item $sqlFile -Force }
	Write-Host "sql logins: one per service"
}

# --- redis (memurai) tls
$conf = "$env:ProgramFiles\Memurai\memurai.conf"
if (Test-Path $conf) {
	& py -I (Join-Path $Root "deploy\rophix.py") redis-conf $conf
	if ($LASTEXITCODE) { throw "redis-conf failed" }
	Restart-Service Memurai -Force
	Write-Host "redis: tls on 6380"
} else { Write-Host "! memurai.conf not found, set up redis tls by hand (tls-port 6380 with config\tls\node.pem/node.key/ca.pem)" }
