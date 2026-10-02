# package.ps1 -- a Windows release zip (docs/releasing.md): builds the core and
# the Unity player (which stamps the version, VERSION, and the commit into it),
# then zips it with UGCC's own example song into dist/UGCC-PC-<version>-win64.zip.
#   powershell -File tools/package.ps1 [-SkipBuild] [-AllowDirty] [-Force]
# The zip holds no game data: the game plays UGCC's own songs and the player's
# as it is, or a game folder the player points it at.  A release is built from
# a committed tree (-AllowDirty for a test build: it says "+ changes" beside its
# version); each version is packaged once (-Force makes its zip again).  The
# core links its C runtime statically, so the zip runs on a clean Windows 10/11 x64.
param([switch]$SkipBuild, [switch]$AllowDirty, [switch]$Force)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$unity = 'C:\Program Files\Unity\Hub\Editor\6000.3.25f1\Editor\Unity.exe'
$version = ([IO.File]::ReadAllText((Join-Path $root 'VERSION'))).Trim()
if ($version -notmatch '^\d+\.\d+\.\d+(-[0-9A-Za-z.]+)?$') { throw "VERSION: '$version' is not a version like 0.1.0" }
$changes = git -C $root status --porcelain
if ($changes -and -not $AllowDirty) { throw 'the tree has changes not committed: a release is a commit (or -AllowDirty for a test build)' }
$dist = Join-Path $root 'dist'
$zip = Join-Path $dist "UGCC-PC-$version-win64.zip"
if ((Test-Path $zip) -and -not $Force) { throw "$zip is there already: each version is packaged once (raise VERSION, or -Force)" }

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
# the player must carry this version's stamp (BuildTools.cs)
$stampFile = Join-Path $player 'UGCC-PC_Data\StreamingAssets\build.txt'
if (-not (Test-Path $stampFile)) { throw "the player has no build stamp ($stampFile): build it again" }
$stamp = @{}
foreach ($line in [IO.File]::ReadAllLines($stampFile)) { $kv = $line.Split('=', 2); if ($kv.Count -eq 2) { $stamp[$kv[0]] = $kv[1] } }
if ($stamp['version'] -ne $version) { throw "the player is v$($stamp['version']), VERSION says $($version) -- build it again" }
# no game data may ever be in a release: refuse if anything of the kind turned up in the build
$suspect = Get-ChildItem $player -Recurse -File | Where-Object { $_.Extension -in '.dds', '.bntx', '.tumo', '.opus', '.wch', '.wcam' -or $_.Name -like '*.dat.gz' }
if ($suspect) { throw ('game data in the build: ' + ($suspect | Select-Object -First 5 | ForEach-Object Name) -join ', ') }

New-Item -ItemType Directory -Force $dist | Out-Null
$stage = Join-Path $dist "UGCC-PC-$version"
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
Copy-Item $player $stage -Recurse
Get-ChildItem $stage -Directory -Filter '*DoNotShip*' | Remove-Item -Recurse -Force
# what runs of this build wrote beside it (skins, sound packs, songs, projects) is not part of a release
foreach ($d in 'Skins', 'SoundPacks', 'Songs', 'Projects') {
	$x = Join-Path $stage $d
	if (Test-Path -LiteralPath $x) { Remove-Item -LiteralPath $x -Recurse -Force }
}
# UGCC's own example: its song, built (the game lists it with no game data), and its project (the stage editor's start page)
$ex = Join-Path $root 'examples\First Stage.ugcproj'
if (-not (Test-Path (Join-Path $ex 'audio\song.wav'))) {
	& python (Join-Path $root 'tools\make_test_song.py') $ex
	if ($LASTEXITCODE) { throw 'the example song''s music could not be made (python tools/make_test_song.py)' }
}
& (Join-Path $root 'build\ugcc_build.exe') $ex -o (Join-Path $stage 'Songs')
if ($LASTEXITCODE) { throw 'the example song failed to build' }
New-Item -ItemType Directory -Force (Join-Path $stage 'Projects') | Out-Null
Copy-Item $ex (Join-Path $stage 'Projects') -Recurse

$build = 'v' + $version + ' (' + $stamp['commit'] + $(if ($stamp['dirty'] -eq '1') { ' + changes' } else { '' }) + ', ' + $stamp['built'] + ')'
$readme = @"
UGCC-PC $build

Start UGCC-PC.exe. (Windows may say it does not recognise the program, as it
is not signed: More info -> Run anyway.)

No game data is needed: the game plays UGCC's own songs (First Stage, in the
Songs folder beside it) and the ones you make in the STAGE EDITOR (on the title
screen, or press E). The example project "First Stage" is in the Projects folder.

To play a GROOVE COASTER game's own songs, point UGCC-PC at your copy of its
data: Options -> GAMEPLAY -> Game folder (an arcade install such as GC1EX or
GC4MAX, or a Groove Coaster: Wai Wai Party!!!! dump). Its files are read where
they are; nothing is copied or changed, and none come with UGCC-PC.

Reporting a bug: give the version -- v$version, at the bottom left of the title
screen and at the top of every menu -- what you were doing, and Player.log (and
Player-prev.log, the run before) from
    %USERPROFILE%\AppData\LocalLow\UGCC\UGCC-PC
Your settings, records and stage projects are kept there too.
"@
[IO.File]::WriteAllText((Join-Path $stage 'README.txt'), ($readme -replace "`r?`n", "`r`n"), (New-Object Text.UTF8Encoding $true))

# the zip: one top folder, "/" in its paths (what every unzipper reads)
if (Test-Path $zip) { [IO.File]::Delete($zip) }
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$fs = [IO.File]::Open($zip, 'CreateNew')
$a = New-Object IO.Compression.ZipArchive($fs, [IO.Compression.ZipArchiveMode]::Create)
foreach ($f in Get-ChildItem $stage -Recurse -File) {
	$name = $f.FullName.Substring($dist.Length + 1).Replace([char]92, [char]47)
	[void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($a, $f.FullName, $name, [IO.Compression.CompressionLevel]::Optimal)
}
$a.Dispose(); $fs.Dispose()
Remove-Item $stage -Recurse -Force
Write-Host ("packaged {0}: {1} ({2:N1} MB)" -f $build, $zip, ((Get-Item $zip).Length / 1MB))
