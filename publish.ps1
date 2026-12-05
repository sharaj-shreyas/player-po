# Builds the portable package: PlayerPo.exe + libmpv-2.dll, zipped into publish\PlayerPo-portable.zip
# Run from this folder:  powershell -ExecutionPolicy Bypass -File publish.ps1
$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot

if (-not (Test-Path "native\libmpv-2.dll")) {
    throw "Put the 64-bit libmpv-2.dll in the native folder first."
}

if (Test-Path "publish") { Remove-Item "publish" -Recurse -Force }
$out = "publish\PlayerPo"

dotnet publish -c Release -o $out
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }

Write-Host ""
Write-Host "Files in the package:"
Get-ChildItem $out | Format-Table Name, @{ Name = "Size (MB)"; Expression = { [math]::Round($_.Length / 1MB, 1) } } -AutoSize

Compress-Archive -Path "$out\*" -DestinationPath "publish\PlayerPo-portable.zip" -Force
Write-Host "Done: publish\PlayerPo-portable.zip"
Write-Host "Unzip it anywhere and run PlayerPo.exe. The Vault folder is created next to it."
