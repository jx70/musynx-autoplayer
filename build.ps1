param(
    [string]$GameDir = "E:\SteamLibrary\steamapps\common\MUSYNX",
    [switch]$NoDeploy
)
# 一键构建：测试 -> 编译插件(net471) -> 编译 GUI -> 部署插件到 BepInEx\plugins
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$dotnet = Join-Path $root "tools\dotnet-sdk\dotnet.exe"
if (!(Test-Path $dotnet)) { $dotnet = "dotnet" }
$env:DOTNET_CLI_HOME = Join-Path $root "tools\dotnet-cli-home"
$env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"
$env:DOTNET_NOLOGO = "1"

Write-Host "== 调度核心测试 =="
& $dotnet run --project "$root\src\MusynxAutoPlayer.Tests" -c Release --nologo
if ($LASTEXITCODE -ne 0) { throw "测试失败" }

Write-Host "== 编译插件 =="
& $dotnet build "$root\src\MusynxAutoPlayer" -c Release "-p:GameDir=$GameDir" -nologo -v q
if ($LASTEXITCODE -ne 0) { throw "插件编译失败" }

Write-Host "== 编译 GUI =="
& $dotnet build "$root\src\MusynxLauncher" -c Release -nologo -v q
if ($LASTEXITCODE -ne 0) { throw "GUI 编译失败" }

if (!$NoDeploy) {
    $plugins = Join-Path $GameDir "BepInEx\plugins"
    New-Item -ItemType Directory -Force $plugins | Out-Null
    try {
        Copy-Item "$root\bin\MusynxAutoPlayer\MusynxAutoPlayer.dll" $plugins -Force
        Write-Host "插件已部署到 $plugins"
    } catch {
        Write-Warning "插件 dll 被占用（游戏运行中）。关闭游戏后重新运行本脚本，或手动复制 bin\MusynxAutoPlayer\MusynxAutoPlayer.dll 到 $plugins"
    }
}

Write-Host ""
Write-Host "完成。"
Write-Host "  GUI:  $root\bin\MusynxLauncher\MusynxLauncher.exe"
Write-Host "  插件: $root\bin\MusynxAutoPlayer\MusynxAutoPlayer.dll"
