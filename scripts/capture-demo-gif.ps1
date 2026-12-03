<#
.SYNOPSIS
    Captures live storyboard PNG frames from PoE Drafter (Build Finder -> Boss Rusher -> Refine ->
    Unlock Slots -> Optimize Build -> Applied Before/After Diff) and encodes a crisp, looping
    GitHub-ready GIF at docs/demo.gif using FFmpeg 2-pass palettegen/paletteuse.

.EXAMPLE
    .\scripts\capture-demo-gif.ps1
    .\scripts\capture-demo-gif.ps1 -NoBuild -Output docs\demo.gif
#>
param(
    [string]$Output = "docs\demo.gif",
    [ValidateSet("dark", "light")]
    [string]$Theme = "dark",
    [int]$Width = 1440,
    [int]$Height = 900,
    [double]$Scale = 1.0,
    [switch]$NoBuild,
    [switch]$KeepFrames
)

$ErrorActionPreference = "Stop"
$RepoRoot = Resolve-Path (Join-Path $PSScriptRoot "..")
$AppProj  = Join-Path $RepoRoot "src\PoESlotOptimizer.App\PoESlotOptimizer.App.csproj"
$ExePath  = Join-Path $RepoRoot "src\PoESlotOptimizer.App\bin\Release\net8.0\PoEDrafter.exe"

if (-not [System.IO.Path]::IsPathRooted($Output)) {
    $Output = Join-Path $RepoRoot $Output
}

$ffmpeg = Get-Command ffmpeg -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source
if (-not $ffmpeg) {
    throw "ffmpeg was not found on PATH. Install ffmpeg (e.g. winget install Gyan.FFmpeg) and retry."
}

if (-not $NoBuild) {
    Write-Host "Building PoEDrafter (Release)..." -ForegroundColor Cyan
    dotnet build $AppProj -c Release -v minimal
    if ($LASTEXITCODE -ne 0) { throw "Release build failed with exit code $LASTEXITCODE" }
}

if (-not (Test-Path $ExePath)) {
    throw "PoEDrafter.exe not found at $ExePath"
}

$tmpDir = Join-Path ([System.IO.Path]::GetTempPath()) ("poe-drafter-demo-" + [Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Force -Path $tmpDir | Out-Null

try {
    $argsList = @(
        "--demo-frames", $tmpDir,
        "--screenshot-theme", $Theme,
        "--screenshot-width", $Width.ToString(),
        "--screenshot-height", $Height.ToString(),
        "--screenshot-scale", $Scale.ToString([System.Globalization.CultureInfo]::InvariantCulture)
    )

    Write-Host "Capturing live storyboard frames -> $tmpDir" -ForegroundColor Cyan
    $proc = Start-Process -FilePath $ExePath -ArgumentList $argsList -WorkingDirectory (Split-Path $ExePath) -PassThru -Wait
    if ($proc.ExitCode -ne 0) {
        throw "PoEDrafter demo capture exited with code $($proc.ExitCode)"
    }

    $frames = Get-ChildItem -Path $tmpDir -Filter "*.png" | Sort-Object Name
    if ($frames.Count -lt 2) {
        throw "Expected at least 2 storyboard frames, found $($frames.Count)"
    }
    Write-Host "Captured $($frames.Count) frames:" -ForegroundColor Green
    $frames | ForEach-Object { Write-Host ("  {0} ({1:N1} KB)" -f $_.Name, ($_.Length / 1KB)) }

    # Per-frame readable hold durations (seconds)
    $durations = @{
        "01_finder_draft.png"       = 2.8
        "02_finder_boss.png"        = 2.4
        "03_optimizer_loaded.png"   = 2.0
        "04_optimizer_unlocked.png" = 1.8
        "05_optimizer_results.png"  = 3.0
        "06_optimizer_applied.png"  = 3.4
    }

    $fadeSec = 0.25
    $fps = 12
    $ffInputs = @()
    $filterParts = @()
    $offsets = @()
    $cumTime = 0.0

    for ($i = 0; $i -lt $frames.Count; $i++) {
        $f = $frames[$i]
        $dur = if ($durations.ContainsKey($f.Name)) { [double]$durations[$f.Name] } else { 2.4 }
        $segDur = $dur + $fadeSec
        $ffInputs += @("-loop", "1", "-t", $segDur.ToString("0.###", [System.Globalization.CultureInfo]::InvariantCulture), "-i", $f.FullName)
        $filterParts += "[$i`:v]fps=$fps,format=rgba,setsar=1[v$i]"
        if ($i -gt 0) {
            $offsets += $cumTime
        }
        $cumTime += $dur
    }

    # Chain smooth short crossfades across all captured frames
    $prev = "v0"
    for ($i = 1; $i -lt $frames.Count; $i++) {
        $nextOut = if ($i -eq $frames.Count - 1) { "xfinal" } else { "x$i" }
        $offStr = $offsets[$i - 1].ToString("0.###", [System.Globalization.CultureInfo]::InvariantCulture)
        $fadeStr = $fadeSec.ToString("0.###", [System.Globalization.CultureInfo]::InvariantCulture)
        $filterParts += "[$prev][v$i]xfade=transition=fade:duration=$fadeStr`:offset=$offStr[$nextOut]"
        $prev = $nextOut
    }

    # 2-pass high-fidelity palettegen + paletteuse for crisp dark-theme text & compact file size
    $filterParts += "[$prev]split[s0][s1]"
    $filterParts += "[s0]palettegen=max_colors=256:stats_mode=diff[p]"
    $filterParts += "[s1][p]paletteuse=dither=sierra2_4a:diff_mode=rectangle"
    $filterGraph = $filterParts -join ";"

    $outDir = Split-Path -Parent $Output
    if ($outDir -and -not (Test-Path $outDir)) {
        New-Item -ItemType Directory -Force -Path $outDir | Out-Null
    }

    Write-Host "Encoding optimized GIF -> $Output" -ForegroundColor Cyan
    $ffArgs = @("-y", "-v", "warning") + $ffInputs + @("-filter_complex", $filterGraph, "-loop", "0", $Output)
    & $ffmpeg @ffArgs
    if ($LASTEXITCODE -ne 0) {
        throw "ffmpeg GIF encoding failed with exit code $LASTEXITCODE"
    }

    $gifInfo = Get-Item $Output
    Write-Host ("Saved {0} ({1:N2} MB)" -f $gifInfo.FullName, ($gifInfo.Length / 1MB)) -ForegroundColor Green
}
finally {
    if (-not $KeepFrames -and (Test-Path $tmpDir)) {
        Remove-Item -Recurse -Force $tmpDir -ErrorAction SilentlyContinue
    }
}
