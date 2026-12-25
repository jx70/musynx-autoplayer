$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$gui = Join-Path $root 'bin\MusynxLauncher'
$plugin = Join-Path $root 'bin\MusynxAutoPlayer\MusynxAutoPlayer.dll'
$bepZip = Join-Path $root 'tools\BepInEx_x64_5.4.22.0.zip'
$stage = Join-Path $root 'tools\_installer_stage'
$payloadZip = Join-Path $stage 'payload.zip'
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$outExe = Join-Path $root 'bin\MUSYNX-AutoPlayer-Setup.exe'

if (!(Test-Path $plugin)) { throw "Missing plugin DLL: $plugin (run build.ps1 first)" }
if (!(Test-Path (Join-Path $gui 'MusynxLauncher.exe'))) { throw "Missing GUI: $gui" }
if (!(Test-Path $bepZip)) { throw "Missing BepInEx zip: $bepZip" }
if (!(Test-Path $csc)) { throw "csc.exe not found: $csc" }

# ---- prepare payload ----
Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue
$payload = Join-Path $stage 'payload'
New-Item -ItemType Directory -Force $payload | Out-Null

Add-Type -AssemblyName System.IO.Compression.FileSystem
$bepStage = Join-Path $stage 'bep'
[System.IO.Compression.ZipFile]::ExtractToDirectory($bepZip, $bepStage)
$bepDest = Join-Path $payload 'bepinex'
New-Item -ItemType Directory -Force $bepDest | Out-Null
Copy-Item (Join-Path $bepStage 'winhttp.dll') $bepDest -Force
Copy-Item (Join-Path $bepStage 'doorstop_config.ini') $bepDest -Force
Copy-Item (Join-Path $bepStage 'BepInEx') $bepDest -Recurse -Force

$pluginDest = Join-Path $payload 'plugin'
New-Item -ItemType Directory -Force $pluginDest | Out-Null
Copy-Item $plugin $pluginDest -Force

# GUI: keep win-x64 runtime only
$guiDest = Join-Path $payload 'gui'
New-Item -ItemType Directory -Force $guiDest | Out-Null
Get-ChildItem $gui -File | Where-Object { $_.Name -ne 'launcher.json' } | Copy-Item -Destination $guiDest -Force
$runtimes = Join-Path $gui 'runtimes\win-x64'
if (Test-Path $runtimes) {
    $rtDest = Join-Path $guiDest 'runtimes\win-x64'
    New-Item -ItemType Directory -Force (Split-Path $rtDest) | Out-Null
    Copy-Item $runtimes $rtDest -Recurse -Force
}

# ---- zip payload ----
Compress-Archive -Path (Join-Path $payload '*') -DestinationPath $payloadZip -CompressionLevel Optimal
Write-Host "payload.zip: $([math]::Round((Get-Item $payloadZip).Length/1MB,1)) MB"

# ---- compile installer exe ----
$refs = @('System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll',
          'System.IO.Compression.dll', 'System.IO.Compression.FileSystem.dll')
$refArgs = $refs | ForEach-Object { "/r:$_" }
& $csc /nologo /target:winexe /codepage:65001 /out:$outExe /resource:"$payloadZip,Payload" `
    "/win32manifest:$(Join-Path $PSScriptRoot 'app.manifest')" $refArgs `
    (Join-Path $PSScriptRoot 'Installer.cs') 2>&1
if ($LASTEXITCODE -ne 0) { throw "Installer compile failed" }

Write-Host "Installer generated: $outExe ($([math]::Round((Get-Item $outExe).Length/1MB,1)) MB)"
