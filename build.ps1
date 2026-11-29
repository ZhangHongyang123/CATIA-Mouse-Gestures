param(
    [ValidateSet("x86", "x64", "both")]
    [string]$Platform = "x86"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path

function Invoke-Build([string]$arch, [string]$outName) {
    $csc = if ($arch -eq "x64") {
        "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
    } else {
        "C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe"
    }
    if (-not (Test-Path $csc)) {
        $csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
    }

    $outExe = Join-Path $root $outName
    $sources = @(
        (Join-Path $root "src\Config.cs"),
        (Join-Path $root "src\IconCache.cs"),
        (Join-Path $root "src\CatiaBridge.cs"),
        (Join-Path $root "src\WheelOverlay.cs"),
        (Join-Path $root "src\MouseHook.cs"),
        (Join-Path $root "src\CatiaCatalogBrowser.cs"),
        (Join-Path $root "src\SettingsForm.cs"),
        (Join-Path $root "src\Program.cs")
    )

    $argsList = @(
        "/nologo",
        "/target:winexe",
        "/platform:$arch",
        "/optimize+",
        "/utf8output",
        "/out:$outExe",
        "/r:System.dll",
        "/r:System.Core.dll",
        "/r:System.Drawing.dll",
        "/r:System.Windows.Forms.dll",
        "/r:System.Web.Extensions.dll"
    ) + $sources

    Write-Host "Compiling $outName ($arch WinExe)..."
    & $csc @argsList
    if ($LASTEXITCODE -ne 0) {
        throw "Compilation failed ($arch) with exit code $LASTEXITCODE"
    }
    Write-Host "Build succeeded: $outExe ($((Get-Item $outExe).Length) bytes)"
}

if ($Platform -eq "both") {
    Invoke-Build "x86" "CatiaGestures.exe"
    Invoke-Build "x64" "CatiaGestures-x64.exe"
} elseif ($Platform -eq "x64") {
    Invoke-Build "x64" "CatiaGestures-x64.exe"
} else {
    Invoke-Build "x86" "CatiaGestures.exe"
}
