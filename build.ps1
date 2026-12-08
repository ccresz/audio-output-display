# Builds the plugin with the C# compiler that ships with Windows, packages it, and optionally installs it.
#   .\build.ps1            -> build (.\out) + installer file (.\dist\com.ccresz.audio-output-display.streamDeckPlugin)
#   .\build.ps1 -Install   -> same, then copy into Stream Deck's plugin folder and restart Stream Deck
#   .\build.ps1 -PackageOnly -> only re-zip the existing .\out folder (used by CI after code signing)
param([switch]$Install, [switch]$PackageOnly)
$ErrorActionPreference = 'Stop'

$root   = $PSScriptRoot
$uuid   = 'com.ccresz.audio-output-display'
$name   = "$uuid.sdPlugin"
$out    = Join-Path $root 'out'   # kept short: csc.exe fails on long paths
$dist   = Join-Path $root 'dist'
$fw     = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"

if (-not $PackageOnly) {
    if (Test-Path $out) { Remove-Item -Recurse -Force $out }
    New-Item -ItemType Directory -Force "$out\imgs" | Out-Null

    & "$fw\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ `
        "/out:$out\AudioOutputDisplay.exe" `
        /r:System.Drawing.dll "/r:$fw\System.Web.Extensions.dll" `
        "$root\src\Plugin.cs"
    if ($LASTEXITCODE -ne 0) { throw "compile failed" }

    $p = Start-Process "$out\AudioOutputDisplay.exe" -ArgumentList '--gen-icons', "`"$out\imgs`"" -Wait -PassThru
    if ($p.ExitCode -ne 0) { throw "icon generation failed" }
    Copy-Item "$root\src\manifest.json", "$root\src\pi.html" $out
    Write-Host "Built $out"
}

# Package: a .streamDeckPlugin file is a zip with the <uuid>.sdPlugin folder at its root.
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
New-Item -ItemType Directory -Force $dist | Out-Null
$pkg = Join-Path $dist "$uuid.streamDeckPlugin"
if (Test-Path $pkg) { Remove-Item -Force $pkg }
$zip = [System.IO.Compression.ZipFile]::Open($pkg, 'Create')
try {
    Get-ChildItem $out -Recurse -File | Where-Object { $_.Name -ne 'plugin.log' } | ForEach-Object {
        $rel = $_.FullName.Substring($out.Length + 1).Replace('\', '/')
        [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $_.FullName, "$name/$rel") | Out-Null
    }
} finally { $zip.Dispose() }
Write-Host "Packaged $pkg"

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
