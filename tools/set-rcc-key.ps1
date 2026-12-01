# puts the rcc access key (from vault, or the dev secrets.json) into the registry value rcc reads (run as admin)
# rcc sends it as the "accesskey" header; game server only endpoints (apiproxy, games, badges, assetdelivery) require it
$ErrorActionPreference = "Stop"
& py -I (Join-Path $PSScriptRoot "..\deploy\rophix.py") rcc-registry
if ($LASTEXITCODE) { throw "could not set the rcc key" }
