# points every rophix host at 100.64.0.1 on a loopback adapter (run as admin)
# the 2021 engine drops lua app requests (HttpService/RequestInternal) to 127/8 10/8 172.16/12 192.168/16 169.254/16,
# so with rophix.lol on 127.0.0.1 the pc --app hangs on locale and login does nothing. 100.64/10 isnt blocked
# undo: set-lua-ip.ps1 -Remove
param([switch]$Remove)
$ErrorActionPreference = "Stop"
$ip = "100.64.0.1"
$name = "rophix-loop"
$hostsFile = "$env:SystemRoot\System32\drivers\etc\hosts"
$begin = "# rophix-loop begin"
$end = "# rophix-loop end"

# old block out
$lines = Get-Content $hostsFile
$keep = @(); $skip = $false
foreach ($l in $lines) {
	if ($l -eq $begin) { $skip = $true; continue }
	if ($l -eq $end) { $skip = $false; continue }
	if (-not $skip) { $keep += $l }
}

# defender / dns client hold the hosts file for a moment sometimes ("Stream was not readable")
function WriteHosts($content) {
	for ($i = 0; $i -lt 20; $i++) {
		try { [System.IO.File]::WriteAllLines($hostsFile, [string[]]$content, [System.Text.Encoding]::ASCII); return }
		catch { Start-Sleep -Milliseconds 250 }
	}
	throw "couldnt write $hostsFile"
}

if ($Remove) {
	WriteHosts $keep
	$a = Get-NetAdapter -Name $name -ErrorAction SilentlyContinue
	if ($a) {
		$dev = Get-PnpDevice | Where-Object { $_.FriendlyName -eq $a.InterfaceDescription }
		if ($dev) { pnputil /remove-device $dev.InstanceId | Out-Null }
	}
	ipconfig /flushdns | Out-Null
	Write-Host "removed"
	return
}

if (-not (Get-NetAdapter -Name $name -ErrorAction SilentlyContinue)) {
	# no devcon here, make the *MSLOOP device through setupapi like devcon install does
	Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class RophixLoop {
	[StructLayout(LayoutKind.Sequential)]
	struct SP_DEVINFO_DATA { public uint cbSize; public Guid ClassGuid; public uint DevInst; public IntPtr Reserved; }
	[DllImport("setupapi.dll", SetLastError = true)]
	static extern IntPtr SetupDiCreateDeviceInfoList(ref Guid g, IntPtr hwnd);
	[DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
	static extern bool SetupDiCreateDeviceInfoW(IntPtr set, string name, ref Guid g, string desc, IntPtr hwnd, uint flags, ref SP_DEVINFO_DATA d);
	[DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
	static extern bool SetupDiSetDeviceRegistryPropertyW(IntPtr set, ref SP_DEVINFO_DATA d, uint prop, byte[] buf, uint size);
	[DllImport("setupapi.dll", SetLastError = true)]
	static extern bool SetupDiCallClassInstaller(uint fn, IntPtr set, ref SP_DEVINFO_DATA d);
	[DllImport("setupapi.dll", SetLastError = true)]
	static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
	[DllImport("newdev.dll", SetLastError = true, CharSet = CharSet.Unicode)]
	static extern bool UpdateDriverForPlugAndPlayDevicesW(IntPtr hwnd, string hwid, string inf, uint flags, out bool reboot);

	public static void Add(string inf) {
		var net = new Guid("4d36e972-e325-11ce-bfc1-08002be10318");
		var set = SetupDiCreateDeviceInfoList(ref net, IntPtr.Zero);
		var d = new SP_DEVINFO_DATA();
		d.cbSize = (uint)Marshal.SizeOf(d);
		// DICD_GENERATE_ID
		if (!SetupDiCreateDeviceInfoW(set, "NET", ref net, null, IntPtr.Zero, 1, ref d)) throw new System.ComponentModel.Win32Exception();
		var hw = System.Text.Encoding.Unicode.GetBytes("*MSLOOP\0\0");
		// SPDRP_HARDWAREID
		if (!SetupDiSetDeviceRegistryPropertyW(set, ref d, 1, hw, (uint)hw.Length)) throw new System.ComponentModel.Win32Exception();
		// DIF_REGISTERDEVICE
		if (!SetupDiCallClassInstaller(0x19, set, ref d)) throw new System.ComponentModel.Win32Exception();
		SetupDiDestroyDeviceInfoList(set);
		bool reboot;
		// INSTALLFLAG_FORCE
		if (!UpdateDriverForPlugAndPlayDevicesW(IntPtr.Zero, "*MSLOOP", inf, 1, out reboot)) throw new System.ComponentModel.Win32Exception();
	}
}
"@
	$before = @(Get-NetAdapter -IncludeHidden | ForEach-Object { $_.InterfaceGuid })
	[RophixLoop]::Add("$env:SystemRoot\INF\netloop.inf")
	$a = $null
	for ($i = 0; $i -lt 30 -and -not $a; $i++) {
		Start-Sleep -Milliseconds 500
		$a = Get-NetAdapter | Where-Object { $_.InterfaceDescription -like "*KM-TEST*" -and $before -notcontains $_.InterfaceGuid } | Select-Object -First 1
	}
	if (-not $a) { throw "loopback adapter didnt show up" }
	Rename-NetAdapter -Name $a.Name -NewName $name
	Write-Host "made adapter $name"
}

Set-NetIPInterface -InterfaceAlias $name -AddressFamily IPv4 -Dhcp Disabled
# no skipassource: with it windows has no source for 100.64.0.1 and getaddrinfo drops the hosts entry (DnsResolve)
if (-not (Get-NetIPAddress -InterfaceAlias $name -IPAddress $ip -ErrorAction SilentlyContinue)) {
	New-NetIPAddress -InterfaceAlias $name -IPAddress $ip -PrefixLength 32 | Out-Null
}
Set-NetIPAddress -InterfaceAlias $name -IPAddress $ip -SkipAsSource $false

# hosts file has no wildcards, so: every host the gateway routes + every 2021 service host (spec repo)
# + *.api / *.api.w / cdn / telemetry ones seen in the gateway log and client strings
$settings = Join-Path $PSScriptRoot "..\Roblox\src\services\Roblox.Gateway\appsettings.json"
$hosts = @((Get-Content $settings -Raw | ConvertFrom-Json).Routes | ForEach-Object { $_.Hosts } | Where-Object { $_ -and $_ -notlike '*`**' })
$subs = "abtesting accountinformation accountsettings adconfiguration admin ads api api.w apis apis.rcs assetdelivery assetgame auth avatar badges billing " +
	"c0 c1 c2 c3 c4 c5 c6 c7 catalog cdn cdnproviders chat chatmoderation client-telemetry clientsettings clientsettings.api clientsettingscdn contacts " +
	"contentstore create css data develop discussions economy economycreatorstats ecsv2 engagementpayouts ephemeralcounters ephemeralcounters.api " +
	"followings friends gameinstances.api gameinternationalization gamejoin gamepersistence games games.api gamesearchuitreatments.api groups " +
	"groupsmoderation gscdn images inventory itemconfiguration js lms locale localizationtables m marketplace metrics notification notifications " +
	"points premiumfeatures presence privatemessages publish realtime search sessions setup share static t0 t1 t2 t3 t4 t5 t6 t7 textfilter " +
	"thumbnails thumbnailsresizer tr tracing trades translationroles translations twostepverification updates usermoderation users " +
	"versioncompatibility.api versioncompatibility.api.w voice web www"
$hosts += $subs.Split(" ") | ForEach-Object { "$_.rophix.lol" }
$hosts += "rophix.lol"
$hosts = $hosts | Where-Object { $_ -like "*rophix.lol" } | Sort-Object -Unique

$block = @($begin) + ($hosts | ForEach-Object { "$ip $_" }) + @($end)
WriteHosts ($keep + $block)
ipconfig /flushdns | Out-Null
Write-Host "$($hosts.Count) hosts -> $ip"
