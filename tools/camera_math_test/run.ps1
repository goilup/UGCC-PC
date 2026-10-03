# run.ps1 -- the stage editor's camera math (unity/Assets/Scripts/StageEditor/CameraKeys.cs) against the core's
# own camera, on every chart of a game folder: each key's view at its time as the core shows it, a key set
# to a view and a key changed to another place keeping its view, the rider's terms, a mirror and a bend.
# Needs build/ugcc_core.dll (core/build.ps1).
#   powershell -File tools/camera_math_test/run.ps1 <game folder>
param([Parameter(Mandatory = $true)][string]$Game)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$exe = Join-Path $repo 'build\camera_math_test.exe'
$ed = Join-Path $repo 'unity\Assets\Scripts\StageEditor'
& $csc /nologo /platform:x64 "/out:$exe" (Join-Path $repo 'unity\Assets\Scripts\Core\UgccCore.cs') (Join-Path $ed 'Json.cs') (Join-Path $ed 'CameraKeys.cs') (Join-Path $PSScriptRoot 'CameraMathTest.cs')
if ($LASTEXITCODE) { throw 'csc failed' }
& $exe $Game
exit $LASTEXITCODE
