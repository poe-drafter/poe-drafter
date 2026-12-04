<#
.SYNOPSIS
    Records a smooth continuous 20 FPS live video of PoE Drafter from initial startup ->
    clicking Refresh Prices -> clicking Draft Builds -> exploring drafted builds, then encodes
    a crisp GitHub-ready looping GIF at docs/demo.gif via FFmpeg 2-pass palettegen/paletteuse.

.EXAMPLE
    .\scripts\capture-demo-gif.ps1
    .\scripts\capture-demo-gif.ps1 -NoBuild -OutputWidth 1088 -Fps 20
#>
param(
    [string]$Output = "docs\demo.gif",
    [string]$Mp4Output = "",
    [ValidateSet("dark", "light")]
    [string]$Theme = "dark",
    [int]$Width = 1360,
    [int]$Height = 860,
    [int]$OutputWidth = 1088,
    [int]$Fps = 20,
    [switch]$NoBuild,
    [switch]$KeepVideo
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

$tmpMp4 = Join-Path ([System.IO.Path]::GetTempPath()) ("poe-drafter-demo-" + [Guid]::NewGuid().ToString("N") + ".mp4")

try {
    $argsList = @(
        "--record-demo", $tmpMp4,
        "--demo-fps", $Fps.ToString(),
        "--screenshot-theme", $Theme,
        "--screenshot-width", $Width.ToString(),
        "--screenshot-height", $Height.ToString(),
        "--screenshot-scale", "1.0"
    )

    Write-Host "Recording live $Fps FPS session -> $tmpMp4" -ForegroundColor Cyan
    $proc = Start-Process -FilePath $ExePath -ArgumentList $argsList -WorkingDirectory (Split-Path $ExePath) -PassThru -Wait
    if ($proc.ExitCode -ne 0) {
        throw "PoEDrafter live demo capture exited with code $($proc.ExitCode)"
    }

    if (-not (Test-Path $tmpMp4)) {
        throw "Expected intermediate video was not created at $tmpMp4"
    }

    $mp4Info = Get-Item $tmpMp4
    Write-Host ("Recorded raw session ({0:N2} MB). Encoding {1}px @ {2} FPS GIF..." -f ($mp4Info.Length / 1MB), $OutputWidth, $Fps) -ForegroundColor Cyan

    $outDir = Split-Path -Parent $Output
    if ($outDir -and -not (Test-Path $outDir)) {
        New-Item -ItemType Directory -Force -Path $outDir | Out-Null
    }

    $vf = "fps=$Fps,scale=${OutputWidth}:-1:flags=lanczos,split[s0][s1];[s0]palettegen=max_colors=256:stats_mode=diff[p];[s1][p]paletteuse=dither=sierra2_4a:diff_mode=rectangle"
    & $ffmpeg -y -v warning -i $tmpMp4 -vf $vf -loop 0 $Output
    if ($LASTEXITCODE -ne 0) {
        throw "ffmpeg GIF encoding failed with exit code $LASTEXITCODE"
    }

    $gifInfo = Get-Item $Output
    Write-Host ("Saved {0} ({1:N2} MB)" -f $gifInfo.FullName, ($gifInfo.Length / 1MB)) -ForegroundColor Green

    if (-not [string]::IsNullOrWhiteSpace($Mp4Output)) {
        if (-not [System.IO.Path]::IsPathRooted($Mp4Output)) {
            $Mp4Output = Join-Path $RepoRoot $Mp4Output
        }
        $mp4Dir = Split-Path -Parent $Mp4Output
        if ($mp4Dir -and -not (Test-Path $mp4Dir)) {
            New-Item -ItemType Directory -Force -Path $mp4Dir | Out-Null
        }
        Write-Host "Encoding social-ready H.264 MP4 -> $Mp4Output" -ForegroundColor Cyan
        & $ffmpeg -y -v warning -i $tmpMp4 -c:v libx264 -profile:v high -level 4.1 -pix_fmt yuv420p -crf 18 -preset slow -movflags +faststart $Mp4Output
        if ($LASTEXITCODE -ne 0) {
            throw "ffmpeg MP4 encoding failed with exit code $LASTEXITCODE"
        }
        $mp4OutInfo = Get-Item $Mp4Output
        Write-Host ("Saved {0} ({1:N2} MB)" -f $mp4OutInfo.FullName, ($mp4OutInfo.Length / 1MB)) -ForegroundColor Green
    }
}
finally {
    if (-not $KeepVideo -and (Test-Path $tmpMp4)) {
        Remove-Item -Force $tmpMp4 -ErrorAction SilentlyContinue
    }
}
