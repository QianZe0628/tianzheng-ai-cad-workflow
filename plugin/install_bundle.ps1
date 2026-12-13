param(
    [ValidateSet("Auto", "R23", "R24", "All")]
    [string]$Target = "All",
    [string]$AcadDir = ""
)
# Build and install TianzhengNativeAI.bundle v0.9.0 (T20 & T30 unified R23/R24 autoloader, 100% Zero-Prototype + Auto T8 Save)
$ErrorActionPreference = "Stop"

$Root = Split-Path -Parent $MyInvocation.MyCommand.Path
& (Join-Path $Root "build.ps1") -Target $Target -OutName "TianzhengNativePlugin.dll" -AcadDir $AcadDir

$BundleDir = Join-Path $env:APPDATA "Autodesk\ApplicationPlugins\TianzhengNativeAI.bundle"
New-Item -ItemType Directory -Force -Path $BundleDir | Out-Null
Copy-Item (Join-Path $Root "PackageContents.xml") (Join-Path $BundleDir "PackageContents.xml") -Force

$installedSeries = @()
foreach ($series in @("R23", "R24")) {
    $srcDll = Join-Path $Root "bin\Win64_$series\TianzhengNativePlugin.dll"
    if (Test-Path $srcDll) {
        $dstDir = Join-Path $BundleDir "Contents\Win64_$series"
        $protoDir = Join-Path $dstDir "prototypes"
        New-Item -ItemType Directory -Force -Path $dstDir | Out-Null
        New-Item -ItemType Directory -Force -Path $protoDir | Out-Null

        Copy-Item $srcDll (Join-Path $dstDir "TianzhengNativePlugin.dll") -Force
        $wallSeed = Join-Path $Root "assets\unit_wall.dwg"
        if (Test-Path $wallSeed) {
            Copy-Item $wallSeed (Join-Path $dstDir "unit_wall.dwg") -Force
            Copy-Item $wallSeed (Join-Path $protoDir "unit_wall.dwg") -Force
        }
        $installedSeries += $series
    }
}

if ($installedSeries.Count -eq 0) {
    throw "No compiled DLLs found under plugin\bin\Win64_R23 or plugin\bin\Win64_R24."
}

Write-Host ""
Write-Host "Installed TianzhengNativeAI.bundle v0.9.0 -> $BundleDir"
Write-Host "Active target series: $($installedSeries -join ', ')"
Write-Host ""
Write-Host "Next steps (Tianzheng T20 Primary / T30 Upward Compatible):"
Write-Host "  1. Restart Tianzheng T20 (or T30 / AutoCAD)."
Write-Host "  2. Verify MCP server: curl http://127.0.0.1:18924/health"
Write-Host "  3. (Recommended once in T20) Open any T20 drawing containing a wall, door/window, column, stair, balcony, slab, and roof, then run command: TZAIGENPROTO"
Write-Host "     This extracts clean native T20 prototypes (unit_*.dwg) for zero-dialog off-screen bg_clone_objects generation!"
