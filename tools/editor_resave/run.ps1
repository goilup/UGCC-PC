# run.ps1 -- the stage editor's save, checked against a game's own charts: every song imported
# (import_roundtrip --keep), read and saved again by the editor's own code (StageProject, the
# course / camera / stage models, compiled here with the .NET Framework compiler), then built and
# compared with the game's charts (import_roundtrip --projects).  Needs build/import_roundtrip.exe
# (core/build.ps1).
#   powershell -File tools/editor_resave/run.ps1 <game folder> [-Style 1] [-Song <short>] [-Whole]
# -Whole: every camera key and course point written whole, as if each were changed in the editor.
param([Parameter(Mandatory = $true)][string]$Game, [int]$Style = 0, [string]$Song = '', [switch]$Whole)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$exe = Join-Path $repo 'build\resave_test.exe'
$rt = Join-Path $repo 'build\import_roundtrip.exe'
$ed = Join-Path $repo 'unity\Assets\Scripts\StageEditor'
& $csc /nologo /platform:x64 "/out:$exe" (Join-Path $ed 'Json.cs') (Join-Path $ed 'StageModels.cs') (Join-Path $ed 'CameraKeys.cs') (Join-Path $ed 'StageProject.cs') (Join-Path $PSScriptRoot 'ResaveTest.cs')
if ($LASTEXITCODE) { throw 'csc failed' }
$work = Join-Path $repo ("build\resave\" + (Split-Path -Leaf $Game.TrimEnd('\', '/')) + "-$Style")
$from = Join-Path $work 'imported'
$to = Join-Path $work 'saved'
$extra = @('--style', "$Style")
if ($Song) { $extra += @('--song', $Song) }
& $rt $Game @extra --keep $from | Select-Object -Last 3
if ($LASTEXITCODE) { throw 'the import itself does not come back the same' }
& $exe $from $to $(if ($Whole) { '--whole' })
if ($LASTEXITCODE) { throw 'the editor did not read or save every project cleanly' }
& $rt $Game @extra --projects $to
exit $LASTEXITCODE
