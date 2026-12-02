<#
.SYNOPSIS
    Launches PoE Drafter in automated release-screenshot mode, runs a real Draft Builds pass,
    and saves a crisp high-DPI PNG to docs/screenshot-build-finder.png.

.EXAMPLE
    .\scripts\capture-release-screenshot.ps1
    .\scripts\capture-release-screenshot.ps1 -NoBuild -Theme light -Output docs\screenshot-light.png
#>
param(
    [string]$Output = "docs\screenshot-build-finder.png",
    [ValidateSet("dark", "light")]
    [string]$Theme = "dark",
    [int]$Width = 1440,
    [int]$Height = 900,
    [double]$Scale = 1.25,
    [int]$MaxSkills = 0,
    [switch]$NoDraft,
    [switch]$NoBuild
)

$ErrorActionPreference = "Stop"
$RepoRoot = Resolve-Path (Join-Path $PSScriptRoot "..")
$AppProj  = Join-Path $RepoRoot "src\PoESlotOptimizer.App\PoESlotOptimizer.App.csproj"
$ExePath  = Join-Path $RepoRoot "src\PoESlotOptimizer.App\bin\Release\net8.0\PoEDrafter.exe"

if (-not [System.IO.Path]::IsPathRooted($Output)) {
    $Output = Join-Path $RepoRoot $Output
}

if (-not $NoBuild) {
    Write-Host "Building PoEDrafter (Release)..." -ForegroundColor Cyan
    dotnet build $AppProj -c Release -v minimal
    if ($LASTEXITCODE -ne 0) { throw "Release build failed with exit code $LASTEXITCODE" }
}

if (-not (Test-Path $ExePath)) {
    throw "PoEDrafter.exe not found at $ExePath"
}

$argsList = @(
    "--screenshot", $Output,
    "--screenshot-theme", $Theme,
    "--screenshot-width", $Width.ToString(),
    "--screenshot-height", $Height.ToString(),
    "--screenshot-scale", $Scale.ToString([System.Globalization.CultureInfo]::InvariantCulture)
)
if (-not $NoDraft) { $argsList += "--screenshot-draft" }
if ($MaxSkills -gt 0) { $argsList += @("--screenshot-skills", $MaxSkills.ToString()) }

Write-Host "Capturing live release screenshot -> $Output" -ForegroundColor Cyan
$proc = Start-Process -FilePath $ExePath -ArgumentList $argsList -WorkingDirectory (Split-Path $ExePath) -PassThru -Wait
if ($proc.ExitCode -ne 0) {
    throw "PoEDrafter screenshot capture exited with code $($proc.ExitCode)"
}

if (-not (Test-Path $Output)) {
    throw "Expected screenshot was not created at $Output"
}

$info = Get-Item $Output
Write-Host ("Saved {0} ({1:N1} KB)" -f $info.FullName, ($info.Length / 1KB)) -ForegroundColor Green
