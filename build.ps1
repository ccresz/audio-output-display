# Builds the plugin with the C# compiler that ships with Windows, and optionally installs it.
#   .\build.ps1            -> build only (output in .\out)
#   .\build.ps1 -Install   -> build, copy into Stream Deck's plugin folder, restart Stream Deck
param([switch]$Install)
$ErrorActionPreference = 'Stop'

$root   = $PSScriptRoot
$name   = 'com.local.audiooutputdisplay.sdPlugin'
$out    = Join-Path $root 'out'   # kept short: csc.exe fails on long paths
$fw     = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"

if (Test-Path $out) { Remove-Item -Recurse -Force $out }
New-Item -ItemType Directory -Force "$out\imgs" | Out-Null

& "$fw\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ `
    "/out:$out\AudioOutputDisplay.exe" `
    /r:System.Drawing.dll "/r:$fw\System.Web.Extensions.dll" `
    "$root\src\Plugin.cs"
if ($LASTEXITCODE -ne 0) { throw "compile failed" }

& "$out\AudioOutputDisplay.exe" --gen-icons "$out\imgs" | Out-Null
Start-Sleep -Milliseconds 500
Copy-Item "$root\src\manifest.json", "$root\src\pi.html" $out
Write-Host "Built $out"

if ($Install) {
    $plugins = Join-Path $env:APPDATA 'Elgato\StreamDeck\Plugins'
    $sd = 'C:\Program Files\Elgato\StreamDeck\StreamDeck.exe'
    Get-Process StreamDeck -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Seconds 2
    Get-Process AudioOutputDisplay -ErrorAction SilentlyContinue | Stop-Process -Force
    $dest = Join-Path $plugins $name
    if (Test-Path $dest) { Remove-Item -Recurse -Force $dest }
    Copy-Item -Recurse $out $dest
    Start-Process $sd
    Write-Host "Installed to $dest and restarted Stream Deck"
}
