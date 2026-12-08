param(
    [string]$AcadDir = ""
)
# Build and install TianzhengNativeAI.bundle into %APPDATA%\Autodesk\ApplicationPlugins\
$ErrorActionPreference = "Stop"

$Root = Split-Path -Parent $MyInvocation.MyCommand.Path
& (Join-Path $Root "build.ps1") -OutName "TianzhengNativePlugin.dll" -AcadDir $AcadDir

$BundleDir = Join-Path $env:APPDATA "Autodesk\ApplicationPlugins\TianzhengNativeAI.bundle"
$Win64Dir = Join-Path $BundleDir "Contents\Win64"
New-Item -ItemType Directory -Force -Path $Win64Dir | Out-Null

Copy-Item (Join-Path $Root "bin\TianzhengNativePlugin.dll") (Join-Path $Win64Dir "TianzhengNativePlugin.dll") -Force
Copy-Item (Join-Path $Root "assets\unit_wall.dwg") (Join-Path $Win64Dir "unit_wall.dwg") -Force
Copy-Item (Join-Path $Root "PackageContents.xml") (Join-Path $BundleDir "PackageContents.xml") -Force

Write-Host "Installed autoloader bundle -> $BundleDir"
Write-Host "Restart Tianzheng / AutoCAD and verify with: curl http://127.0.0.1:18924/health"
