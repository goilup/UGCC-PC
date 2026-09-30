# package.ps1 -- a Windows release zip: builds the core and the Unity player,
# then zips unity/Builds/Windows into dist/UGCC-PC-win64-<version>.zip.
#   powershell -File tools/package.ps1 [-Version 0.1.0] [-SkipBuild]
# The zip holds only the game (no game data: the player points it at their
# own folder on the first start).  The core links its C runtime statically,
# so the zip runs on a clean Windows 10/11 x64.
param([string]$Version = '', [switch]$SkipBuild)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$unity = 'C:\Program Files\Unity\Hub\Editor\6000.3.25f1\Editor\Unity.exe'
if (-not $Version) { $Version = (git -C $root describe --tags --always --dirty 2>$null); if (-not $Version) { $Version = 'dev' } }

if (-not $SkipBuild) {
	& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root 'core\build.ps1')
	if ($LASTEXITCODE) { throw 'the core failed to build' }
	if (-not (Test-Path $unity)) { throw "Unity 6000.3.25f1 not found at $unity" }
	$log = Join-Path $root 'build\unity_package.log'
	$p = Start-Process -FilePath $unity -ArgumentList '-batchmode', '-quit', '-projectPath', (Join-Path $root 'unity'),
		'-executeMethod', 'Ugcc.EditorTools.BuildTools.BuildWindows', '-logFile', $log -PassThru
	$p.WaitForExit()                       # the process itself: -Wait would also wait for Unity's lingering helpers
	if ($p.ExitCode) { throw "the Unity build failed (see $log)" }
}

$player = Join-Path $root 'unity\Builds\Windows'
if (-not (Test-Path (Join-Path $player 'UGCC-PC.exe'))) { throw "no player at $player" }
# no game data may ever be in a release: refuse if anything of the kind turned up in the build
$suspect = Get-ChildItem $player -Recurse -File | Where-Object { $_.Extension -in '.dds', '.bntx', '.tumo', '.opus', '.wch', '.wcam' -or $_.Name -like '*.dat.gz' }
if ($suspect) { throw ('game data in the build: ' + ($suspect | Select-Object -First 5 | ForEach-Object Name) -join ', ') }

$dist = Join-Path $root 'dist'
New-Item -ItemType Directory -Force $dist | Out-Null
$stage = Join-Path $dist "UGCC-PC-$Version"
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
Copy-Item $player $stage -Recurse
Get-ChildItem $stage -Directory -Filter '*DoNotShip*' | Remove-Item -Recurse -Force
# skins written while testing the build (Options -> Display -> write the template) are not part of a release
$skins = Join-Path $stage 'Skins'
if (Test-Path -LiteralPath $skins) { Remove-Item -LiteralPath $skins -Recurse -Force }
@"
UGCC-PC $Version

Start UGCC-PC.exe.  On the first start, choose the folder of your own
GROOVE COASTER arcade install (GC1EX) or Wai Wai Party dump (Browse...).
No game data is included; nothing is copied or converted.

Settings and records: %USERPROFILE%\AppData\LocalLow\UGCC\UGCC-PC
"@ | Out-File -Encoding utf8 (Join-Path $stage 'README.txt')
$zip = Join-Path $dist "UGCC-PC-win64-$Version.zip"
if (Test-Path $zip) { Remove-Item $zip }
Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip
Remove-Item $stage -Recurse -Force
Write-Host ("packaged {0} ({1:N1} MB)" -f $zip, ((Get-Item $zip).Length / 1MB))
