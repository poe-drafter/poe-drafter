<#
.SYNOPSIS
    Builds a self-contained Windows x64 .NET 8 app bundle + branded Windows Installer Wizard
    (Inno Setup 6: configurable install directory, per-user or all-users, optional shortcuts,
    custom PoE Drafter icon, clean Add/Remove Programs uninstaller) + Portable ZIP.
#>
param(
    [string]$Version = "0.37.1",
    [switch]$SkipInstaller,
    [switch]$NoRestore
)

$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot
$PublishDir = Join-Path $RepoRoot "dist\publish"
$ReleasesDir = Join-Path $RepoRoot "dist\releases"
$PobRepo = Join-Path $RepoRoot "data\pob-repo"
$IssScript = Join-Path $PSScriptRoot "poe-drafter.iss"

Write-Host "==> Cleaning previous publish output..." -ForegroundColor Cyan
if (Test-Path $PublishDir) { Remove-Item -Recurse -Force $PublishDir }
New-Item -ItemType Directory -Force -Path $PublishDir | Out-Null

Write-Host "==> Publishing self-contained .NET 8 win-x64 app (PoEDrafter.exe)..." -ForegroundColor Cyan
$pubArgs = @(
    "publish", (Join-Path $RepoRoot "src\PoESlotOptimizer.App\PoESlotOptimizer.App.csproj"),
    "-c", "Release",
    "-r", "win-x64",
    "--self-contained", "true",
    "-p:Version=$Version",
    "-o", $PublishDir
)
if ($NoRestore) { $pubArgs += "--no-restore" }
& dotnet @pubArgs

if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed." }

Write-Host "==> Bundling trimmed PoB Community headless runtime (src + lua51.dll, TreeData 3_30 + legion + 3_19/Assets)..." -ForegroundColor Cyan
$DstPob = Join-Path $PublishDir "pob"
$DstSrc = Join-Path $DstPob "src"
$DstRt = Join-Path $DstPob "runtime"
New-Item -ItemType Directory -Force -Path $DstSrc, $DstRt | Out-Null

robocopy (Join-Path $PobRepo "src") $DstSrc /E /XD Assets Export TreeData /XF *.dds *.zst *.png *.jpg *.webp *.tga *.bin *.zip *.part* /NFL /NDL /NJH /NJS /NC /NS | Out-Null
if ($LASTEXITCODE -ge 8) { throw "robocopy src failed with exit code $LASTEXITCODE" }

# Keep only active PoB 3.30 tree + legion + 3_19/Assets.lua (required by PassiveTree.lua:260) — trims ~150 MB of legacy trees!
$DstTree = Join-Path $DstSrc "TreeData"
New-Item -ItemType Directory -Force -Path (Join-Path $DstTree "3_30"), (Join-Path $DstTree "legion"), (Join-Path $DstTree "3_19") | Out-Null
robocopy (Join-Path $PobRepo "src\TreeData\3_30") (Join-Path $DstTree "3_30") /E /XF *.dds *.zst *.png *.jpg *.webp *.tga /NFL /NDL /NJH /NJS /NC /NS | Out-Null
if ($LASTEXITCODE -ge 8) { throw "robocopy TreeData/3_30 failed with exit code $LASTEXITCODE" }
robocopy (Join-Path $PobRepo "src\TreeData\legion") (Join-Path $DstTree "legion") /E /NFL /NDL /NJH /NJS /NC /NS | Out-Null
if ($LASTEXITCODE -ge 8) { throw "robocopy TreeData/legion failed with exit code $LASTEXITCODE" }
Copy-Item (Join-Path $PobRepo "src\TreeData\3_19\Assets.lua") (Join-Path $DstTree "3_19\Assets.lua") -Force
Get-ChildItem -Path $PublishDir -Filter *.pdb -File | Remove-Item -Force -ErrorAction SilentlyContinue

$RuntimeDlls = @("lua51.dll", "lua-utf8.dll", "zlib1.dll", "z.dll", "lzip.dll", "re2.dll", "vcruntime140.dll", "vcruntime140_1.dll", "msvcp140.dll")
foreach ($dll in $RuntimeDlls) {
    $srcDll = Join-Path $PobRepo "runtime\$dll"
    if (Test-Path $srcDll) { Copy-Item $srcDll $DstRt }
}
robocopy (Join-Path $PobRepo "runtime\lua") (Join-Path $DstRt "lua") /E /NFL /NDL /NJH /NJS /NC /NS | Out-Null
if ($LASTEXITCODE -ge 8) { throw "robocopy runtime/lua failed with exit code $LASTEXITCODE" }

$sizeMb = [Math]::Round(((Get-ChildItem -Recurse -File $PublishDir | Measure-Object Length -Sum).Sum / 1MB), 1)
Write-Host "==> Portable bundle ready at $PublishDir ($sizeMb MB)" -ForegroundColor Green

if ($SkipInstaller) { return }

if (Test-Path $ReleasesDir) { Remove-Item -Recurse -Force $ReleasesDir }
New-Item -ItemType Directory -Force -Path $ReleasesDir | Out-Null

# 1. Always create a clean Portable ZIP (zero-install option)
$portableZip = Join-Path $ReleasesDir "PoE-Drafter-Portable-$Version.zip"
Write-Host "==> Creating Portable ZIP ($portableZip)..." -ForegroundColor Cyan
Compress-Archive -Path "$PublishDir\*" -DestinationPath $portableZip -CompressionLevel Optimal

# 2. Locate Inno Setup 6 Compiler (ISCC.exe) for the configurable Windows Setup Wizard
$isccCandidates = @(
    (Get-Command iscc -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -ErrorAction SilentlyContinue),
    "C:\Program Files (x86)\Inno Setup 6\ISCC.exe",
    "C:\Program Files\Inno Setup 6\ISCC.exe",
    (Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 6\ISCC.exe")
) | Where-Object { $_ -and (Test-Path $_) }

$iscc = $isccCandidates | Select-Object -First 1

if (-not $iscc) {
    Write-Host "==> Inno Setup 6 (ISCC.exe) not found — installing via winget..." -ForegroundColor Yellow
    winget install -e --id JRSoftware.InnoSetup --accept-package-agreements --accept-source-agreements --silent
    $iscc = @(
        "C:\Program Files (x86)\Inno Setup 6\ISCC.exe",
        "C:\Program Files\Inno Setup 6\ISCC.exe",
        (Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 6\ISCC.exe")
    ) | Where-Object { Test-Path $_ } | Select-Object -First 1
}

if (-not $iscc) {
    throw "Inno Setup 6 (ISCC.exe) could not be found or installed. Install Inno Setup 6 and re-run build-installer.ps1."
}

Write-Host "==> Compiling best-practice Windows Setup Wizard via Inno Setup 6 ($iscc)..." -ForegroundColor Cyan
& $iscc "/DAppVersion=$Version" $IssScript
if ($LASTEXITCODE -ne 0) { throw "Inno Setup compilation failed." }

Write-Host "==> Release packages ready in $ReleasesDir!" -ForegroundColor Green
Get-ChildItem $ReleasesDir | Format-Table Name, @{N='SizeMB';E={[Math]::Round($_.Length/1MB,1)}} -AutoSize
