param(
    [string]$OutName = "TianzhengNativePlugin.dll",
    [string]$AcadDir = ""
)
# Build TianzhengNativePlugin DLL against AutoCAD 2019-2025 (.NET Framework 4.8)
$ErrorActionPreference = "Stop"

$Root = Split-Path -Parent $MyInvocation.MyCommand.Path
$SrcDir = Join-Path $Root "TianzhengNativePlugin"
$OutDir = Join-Path $Root "bin"
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
$OutDll = Join-Path $OutDir $OutName

# Auto-detect AutoCAD installation directory if -AcadDir is not specified
if ([string]::IsNullOrWhiteSpace($AcadDir)) {
    if ($env:AUTOCAD_DIR -and (Test-Path (Join-Path $env:AUTOCAD_DIR "accoremgd.dll"))) {
        $AcadDir = $env:AUTOCAD_DIR
    } else {
        $candidates = @(
            "C:\Program Files\Autodesk\AutoCAD 2025",
            "C:\Program Files\Autodesk\AutoCAD 2024",
            "C:\Program Files\Autodesk\AutoCAD 2023",
            "C:\Program Files\Autodesk\AutoCAD 2022",
            "C:\Program Files\Autodesk\AutoCAD 2021",
            "C:\Program Files\Autodesk\AutoCAD 2020",
            "D:\cad\AutoCAD 2024",
            "D:\AutoCAD 2024"
        )
        foreach ($c in $candidates) {
            if (Test-Path (Join-Path $c "accoremgd.dll")) {
                $AcadDir = $c
                break
            }
        }
    }
}
if ([string]::IsNullOrWhiteSpace($AcadDir) -or -not (Test-Path (Join-Path $AcadDir "accoremgd.dll"))) {
    throw "AutoCAD installation not found. Pass -AcadDir 'C:\Program Files\Autodesk\AutoCAD 2024' or set `$env:AUTOCAD_DIR."
}

$FwDir = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
$Csc = Join-Path $FwDir "csc.exe"

$SrcFiles = @(
    (Join-Path $SrcDir "JsonHelper.cs"),
    (Join-Path $SrcDir "CadDispatcher.cs"),
    (Join-Path $SrcDir "TianzhengApi.cs"),
    (Join-Path $SrcDir "SideDbEngine.cs"),
    (Join-Path $SrcDir "PlotEngineApi.cs"),
    (Join-Path $SrcDir "BackgroundWorker.cs"),
    (Join-Path $SrcDir "HttpMcpServer.cs"),
    (Join-Path $SrcDir "PluginEntry.cs")
)

$ArgsList = @(
    "/nologo",
    "/target:library",
    "/platform:x64",
    "/optimize+",
    "/out:$OutDll",
    "/reference:$AcadDir\accoremgd.dll",
    "/reference:$AcadDir\acdbmgd.dll",
    "/reference:$AcadDir\acmgd.dll",
    "/reference:$FwDir\System.dll",
    "/reference:$FwDir\System.Core.dll",
    "/reference:$FwDir\System.Drawing.dll",
    "/reference:$FwDir\System.Web.Extensions.dll",
    "/reference:$FwDir\Microsoft.CSharp.dll",
    "/reference:$FwDir\WPF\PresentationCore.dll",
    "/reference:$FwDir\WPF\WindowsBase.dll"
) + $SrcFiles

Write-Host "Using AutoCAD SDK: $AcadDir"
Write-Host "Compiling $OutDll ..."
& $Csc @ArgsList
if ($LASTEXITCODE -ne 0) {
    throw "csc.exe failed with exit code $LASTEXITCODE"
}
$info = Get-Item $OutDll
Write-Host "SUCCESS! Built $($info.FullName) ($($info.Length) bytes)"
