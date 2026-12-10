param(
    [ValidateSet("Auto", "R23", "R24", "All")]
    [string]$Target = "Auto",
    [string]$OutName = "TianzhengNativePlugin.dll",
    [string]$AcadDir = ""
)
# Build TianzhengNativePlugin v0.6.0 against AutoCAD R23 (2019-2020, T20 Baseline) and/or R24 (2021-2024, T20 V8-V10 & T30)
$ErrorActionPreference = "Stop"

$Root = Split-Path -Parent $MyInvocation.MyCommand.Path
$SrcDir = Join-Path $Root "TianzhengNativePlugin"
$BinRoot = Join-Path $Root "bin"
$FwDir = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
$Csc = Join-Path $FwDir "csc.exe"

if (-not (Test-Path $Csc)) {
    throw ".NET Framework 4.x compiler not found at $Csc"
}

$R23Candidates = @(
    "C:\Program Files\Autodesk\AutoCAD 2020",
    "C:\Program Files\Autodesk\AutoCAD 2019",
    "D:\cad\AutoCAD 2020",
    "D:\AutoCAD 2020",
    "D:\Autodesk\AutoCAD 2020"
)

$R24Candidates = @(
    "C:\Program Files\Autodesk\AutoCAD 2024",
    "C:\Program Files\Autodesk\AutoCAD 2023",
    "C:\Program Files\Autodesk\AutoCAD 2022",
    "C:\Program Files\Autodesk\AutoCAD 2021",
    "D:\cad\AutoCAD 2024",
    "D:\AutoCAD 2024",
    "D:\Autodesk\AutoCAD 2024"
)

function Find-FirstAcad([string[]]$Candidates) {
    foreach ($c in $Candidates) {
        if ($c -and (Test-Path (Join-Path $c "accoremgd.dll"))) {
            return $c
        }
    }
    return ""
}

function Detect-Series([string]$Dir) {
    $dll = Join-Path $Dir "accoremgd.dll"
    if (-not (Test-Path $dll)) { return "" }
    $ver = (Get-Item $dll).VersionInfo.FileMajorPart
    if ($ver -eq 23) { return "R23" }
    if ($ver -eq 24) { return "R24" }
    if ($Dir -match "2019|2020") { return "R23" }
    return "R24"
}

$SrcFiles = @(
    (Join-Path $SrcDir "JsonHelper.cs"),
    (Join-Path $SrcDir "CadDispatcher.cs"),
    (Join-Path $SrcDir "TianzhengApi.cs"),
    (Join-Path $SrcDir "SideDbEngine.cs"),
    (Join-Path $SrcDir "TianzhengNativeResolver.cs"),
    (Join-Path $SrcDir "NativeTianzhengOps.cs"),
    (Join-Path $SrcDir "WallOpeningBinder.cs"),
    (Join-Path $SrcDir "PlotEngineApi.cs"),
    (Join-Path $SrcDir "BackgroundWorker.cs"),
    (Join-Path $SrcDir "HttpMcpServer.cs"),
    (Join-Path $SrcDir "PluginEntry.cs")
)

function Invoke-BuildForSeries([string]$Series, [string]$SdkDir) {
    if (-not (Test-Path (Join-Path $SdkDir "accoremgd.dll"))) {
        throw "AutoCAD $Series SDK not valid at: $SdkDir"
    }
    $OutDir = Join-Path $BinRoot ("Win64_" + $Series)
    New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
    $OutDll = Join-Path $OutDir $OutName

    $ArgsList = @(
        "/nologo",
        "/target:library",
        "/platform:x64",
        "/optimize+",
        "/define:ACAD_$Series",
        "/out:$OutDll",
        "/reference:$SdkDir\accoremgd.dll",
        "/reference:$SdkDir\acdbmgd.dll",
        "/reference:$SdkDir\acmgd.dll",
        "/reference:$FwDir\System.dll",
        "/reference:$FwDir\System.Core.dll",
        "/reference:$FwDir\System.Drawing.dll",
        "/reference:$FwDir\System.Web.Extensions.dll",
        "/reference:$FwDir\Microsoft.CSharp.dll",
        "/reference:$FwDir\WPF\PresentationCore.dll",
        "/reference:$FwDir\WPF\WindowsBase.dll"
    ) + $SrcFiles

    Write-Host "[$Series] AutoCAD SDK: $SdkDir"
    Write-Host "[$Series] Compiling $OutDll ..."
    & $Csc @ArgsList
    if ($LASTEXITCODE -ne 0) {
        throw "[$Series] csc.exe failed with exit code $LASTEXITCODE"
    }
    $info = Get-Item $OutDll
    Write-Host "[$Series] SUCCESS! Built $($info.FullName) ($($info.Length) bytes)"
}

$BuildJobs = @()

if (-not [string]::IsNullOrWhiteSpace($AcadDir)) {
    $series = if ($Target -in @("R23", "R24")) { $Target } else { Detect-Series $AcadDir }
    $BuildJobs += @{ Series = $series; Dir = $AcadDir }
} else {
    $envDir = if ($env:AUTOCAD_DIR -and (Test-Path (Join-Path $env:AUTOCAD_DIR "accoremgd.dll"))) { $env:AUTOCAD_DIR } else { "" }
    $r23Dir = Find-FirstAcad $R23Candidates
    $r24Dir = Find-FirstAcad $R24Candidates

    if ($envDir) {
        $envSeries = Detect-Series $envDir
        if ($envSeries -eq "R23" -and -not $r23Dir) { $r23Dir = $envDir }
        if ($envSeries -eq "R24" -and -not $r24Dir) { $r24Dir = $envDir }
    }

    switch ($Target) {
        "R23" {
            if (-not $r23Dir) { throw "AutoCAD 2019-2020 (R23, T20 baseline) not found. Pass -AcadDir 'C:\Program Files\Autodesk\AutoCAD 2020'." }
            $BuildJobs += @{ Series = "R23"; Dir = $r23Dir }
        }
        "R24" {
            if (-not $r24Dir) { throw "AutoCAD 2021-2024 (R24) not found. Pass -AcadDir 'C:\Program Files\Autodesk\AutoCAD 2024'." }
            $BuildJobs += @{ Series = "R24"; Dir = $r24Dir }
        }
        "All" {
            if ($r23Dir) { $BuildJobs += @{ Series = "R23"; Dir = $r23Dir } }
            if ($r24Dir) { $BuildJobs += @{ Series = "R24"; Dir = $r24Dir } }
        }
        "Auto" {
            # T20-First: prefer R23 (AutoCAD 2020) when present, else R24 (AutoCAD 2021-2024)
            if ($envDir) {
                $BuildJobs += @{ Series = (Detect-Series $envDir); Dir = $envDir }
            } elseif ($r23Dir) {
                $BuildJobs += @{ Series = "R23"; Dir = $r23Dir }
            } elseif ($r24Dir) {
                $BuildJobs += @{ Series = "R24"; Dir = $r24Dir }
            }
        }
    }
}

if ($BuildJobs.Count -eq 0) {
    throw "No supported AutoCAD installation found (2019-2024). Pass -AcadDir 'C:\Program Files\Autodesk\AutoCAD 2020' or set `$env:AUTOCAD_DIR."
}

foreach ($job in $BuildJobs) {
    Invoke-BuildForSeries -Series $job.Series -SdkDir $job.Dir
}
