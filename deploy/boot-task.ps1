# Registers the "ROPHIX" startup task: the Nomad agent (bins\nomad\nomad.exe agent -config=config\nomad.hcl), which runs
# every service of the stack (deploy\stack.py). It starts at boot whether or not anyone is logged on, and every minute the
# task makes sure it is still running (an agent that died is back within a minute; the services keep running meanwhile
# and it picks them up again; nomad itself restarts any service that stops).
# With -Account the task runs as that local account: its password is reset to a new random one that only the task keeps
# (secrets are DPAPI machine-scoped, so nothing else depends on it). Without it the task runs as whoever registers it, as
# an S4U logon (no password kept, still runs logged out). Also sets crash recovery on the Windows services the stack sits
# on (deploy\service-recovery.ps1). Run as admin. install.ps1 runs this.
# A second stack on this machine (config\rophix.json "instance", deploy\instance.py) gets its own task, "ROPHIX <instance>".
# Both tasks run as the same account with a stored password: a reset here stores the new password in every other
# ROPHIX task that runs as that account too (prod's agent keeps running, only the task's saved logon changes), so
# neither stack's task is left with an old password. -S4U registers without a password instead, where Windows allows it.
#   powershell -File deploy\boot-task.ps1 -Account rophix-svc
#   powershell -File deploy\boot-task.ps1 -Account rophix-svc -Root C:\ROPHIX\rophix-staging      (staging)
param(
	[string]$Account = "",
	[string]$Root = (Split-Path -Parent $PSScriptRoot),
	[switch]$S4U
)
$ErrorActionPreference = "Stop"

$settingsFile = Join-Path $Root "config\rophix.json"
$instance = if (Test-Path $settingsFile) { (Get-Content $settingsFile -Raw | ConvertFrom-Json).instance } else { "" }
$taskName = if ($instance) { "ROPHIX $instance" } else { "ROPHIX" }

$nomad = Join-Path $Root "bins\nomad\nomad.exe"
if (-not (Test-Path $nomad)) { throw "no $nomad (install.ps1 downloads it)" }
& py -I (Join-Path $Root "deploy\nomad.py") agent-config | Out-Null
if ($LASTEXITCODE) { throw "could not write config\nomad.hcl" }
$conf = Join-Path $Root "config\nomad.hcl"

$action = New-ScheduledTaskAction -Execute $nomad -Argument "agent -config=`"$conf`"" -WorkingDirectory (Split-Path $nomad)
$boot = New-ScheduledTaskTrigger -AtStartup
# the watchdog: fires every minute forever; with IgnoreNew it does nothing while the agent runs
$check = New-ScheduledTaskTrigger -Once -At (Get-Date).AddMinutes(1) -RepetitionInterval (New-TimeSpan -Minutes 1)
# priority 6 = normal (the task default, 7, puts the agent and every service it starts below normal)
$set = New-ScheduledTaskSettingsSet -ExecutionTimeLimit 0 -RestartCount 999 -RestartInterval (New-TimeSpan -Minutes 1) `
	-MultipleInstances IgnoreNew -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -StartWhenAvailable -DontStopOnIdleEnd -Priority 6

if ($Account -and $S4U) {
	# no password kept or changed: S4U as the service account (it already has log on as a batch job from install.ps1)
	$full = if ($Account -match '\\') { $Account } else { "$env:COMPUTERNAME\$Account" }
	icacls (Join-Path $Root "bins\nomad") /grant "${full}:(OI)(CI)M" /Q | Out-Null
	$principal = New-ScheduledTaskPrincipal -UserId $full -LogonType S4U -RunLevel Limited
	Register-ScheduledTask -TaskName $taskName -Action $action -Trigger $boot, $check -Settings $set -Principal $principal -Force | Out-Null
	Write-Host "$taskName task: the nomad agent as $full (S4U), at boot (logged on or not) and checked every minute"
} elseif ($Account) {
	$full = if ($Account -match '\\') { $Account } else { "$env:COMPUTERNAME\$Account" }
	$name = $full.Split('\')[-1]
	# the other stacks' tasks that log on as this account with a stored password: found before anything changes
	$others = @(Get-ScheduledTask -TaskName "ROPHIX*" | Where-Object {
		$_.TaskName -ne $taskName -and $_.Principal.LogonType -eq "Password" -and $_.Principal.UserId -and $_.Principal.UserId.Split('\')[-1] -eq $name })
	Add-Type -AssemblyName System.Web
	$password = [System.Web.Security.Membership]::GeneratePassword(40, 8)  # never shown or stored: only the tasks hold it
	Set-LocalUser $name -Password (ConvertTo-SecureString $password -AsPlainText -Force) -PasswordNeverExpires $true
	$failed = @()
	foreach ($t in $others) {
		try {
			Set-ScheduledTask -TaskName $t.TaskName -TaskPath $t.TaskPath -User $full -Password $password -ErrorAction Stop | Out-Null
			Write-Host "$($t.TaskName) task: new password stored (it keeps running)"
		} catch { $failed += $t.TaskName }
	}
	icacls (Join-Path $Root "bins\nomad") /grant "${full}:(OI)(CI)M" /Q | Out-Null  # its data folder
	# -Password = "run whether user is logged on or not" (a stored-password batch logon)
	Register-ScheduledTask -TaskName $taskName -Action $action -Trigger $boot, $check -Settings $set -User $full -Password $password -RunLevel Limited -Force | Out-Null
	$password = $null
	Write-Host "$taskName task: the nomad agent as $full, at boot (logged on or not) and checked every minute"
	if ($failed) { Write-Warning ("could not store the new password in: " + ($failed -join ", ") + ". Run this script for that stack too (its -Root), or that task fails at the next boot.") }
} else {
	# S4U: runs logged out too, without keeping a password (no network credentials, which the stack doesn't use)
	$principal = New-ScheduledTaskPrincipal -UserId "$env:USERDOMAIN\$env:USERNAME" -LogonType S4U -RunLevel Limited
	Register-ScheduledTask -TaskName $taskName -Action $action -Trigger $boot, $check -Settings $set -Principal $principal -Force | Out-Null
	Write-Host "$taskName task: the nomad agent as $env:USERNAME (no service account), at boot (logged on or not) and checked every minute"
}

& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot "service-recovery.ps1")
