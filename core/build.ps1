# build.ps1 -- the core with LLVM clang (Windows, MSVC ABI): build/ugcc_core.dll
# and build/core_test.exe; copies the DLL into the Unity project's plugins.
#   powershell -File core/build.ps1 [-Debug] [-Opus]
# libopus (core/third_party/opus, a submodule at v1.4: Wai Wai Party's music
# is Opus) is compiled once into build/opus.lib; -Opus rebuilds it.
param([switch]$Debug, [switch]$Opus)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$llvm = 'C:\Program Files\LLVM\bin'
$clang = Join-Path $llvm 'clang.exe'
$ar = Join-Path $llvm 'llvm-ar.exe'
if (-not (Test-Path $clang)) { $clang = 'clang'; $ar = 'llvm-ar' }
$out = Join-Path $root 'build'
New-Item -ItemType Directory -Force $out | Out-Null
[string[]]$opt = if ($Debug) { @('-O0', '-g') } else { @('-O2') }

# ---- libopus --------------------------------------------------------------------
$opusSrc = Join-Path $PSScriptRoot 'third_party\opus'
$opusLib = Join-Path $out 'opus.lib'
if (-not (Test-Path (Join-Path $opusSrc 'include\opus.h'))) {
	throw "libopus is missing: git submodule update --init (core/third_party/opus)"
}
if ($Opus -or -not (Test-Path $opusLib)) {
	# USE_ALLOCA: the MSVC target has no variable-length arrays (opus needs one of the two)
	[string[]]$odefs = @('-DOPUS_BUILD', '-DUSE_ALLOCA', '-DHAVE_LRINTF', '-DOPUS_HAVE_LRINTF', '-D_CRT_SECURE_NO_WARNINGS', '-w')
	[string[]]$oinc = 'include', 'celt', 'silk', 'silk\float', '.' | ForEach-Object { '-I' + (Join-Path $opusSrc $_) }
	$objs = @()
	foreach ($dir in 'celt', 'silk', 'silk\float', 'src') {
		$odir = Join-Path $out ('opus_obj\' + ($dir -replace '\\', '_'))
		New-Item -ItemType Directory -Force $odir | Out-Null
		[string[]]$srcs = Get-ChildItem (Join-Path $opusSrc $dir) -Filter *.c |
			Where-Object { $_.Name -notmatch '(_demo|_compare)\.c$' } | ForEach-Object { $_.FullName }
		Push-Location $odir
		try { & $clang -c @opt @odefs @oinc @srcs; if ($LASTEXITCODE) { throw "libopus ($dir) failed" } }
		finally { Pop-Location }
		$objs += Get-ChildItem $odir -Filter *.o | ForEach-Object { $_.FullName }
	}
	if (Test-Path $opusLib) { Remove-Item $opusLib }
	& $ar rcs $opusLib @objs
	if ($LASTEXITCODE) { throw 'opus.lib failed' }
	Write-Host "built $opusLib ($($objs.Count) objects)"
}

# ---- the core -------------------------------------------------------------------
$src = Join-Path $PSScriptRoot 'src'
$files = 'chart.c', 'judge.c', 'score.c', 'render_project.c', 'config.c', 'input_sides.c',
	'gz.c', 'ufile.c', 'src_chart.c', 'gamedir.c', 'texdec.c', 'media.c', 'mediaw.c', 'stage.c', 'items.c', 'rules.c', 'datfile.c',
	'json.c', 'project.c', 'stagebuild.c', 'importer.c', 'export.c', 'difficulty.c', 'tumo.c', 'mesh.c', 'png.c', 'picture.c', 'ugcc_api.c' |
	ForEach-Object { Join-Path $src $_ }
# the programs below take the modules as sources (their functions are not the DLL's exports)
[string[]]$mods = $files | Where-Object { $_ -notlike '*ugcc_api.c' }
[string[]]$warn = @('-Wall', '-Wextra', '-Wno-unused-parameter', '-Wno-missing-field-initializers', '-Wno-sign-compare', '-D_CRT_SECURE_NO_WARNINGS', '-D_CRT_NONSTDC_NO_WARNINGS')
& $clang -std=c11 @opt @warn "-I$src" ('-I' + (Join-Path $opusSrc 'include')) -shared -o (Join-Path $out 'ugcc_core.dll') @files $opusLib
if ($LASTEXITCODE) { throw 'ugcc_core.dll failed' }
& $clang -std=c11 @opt @warn (Join-Path $PSScriptRoot 'tests\core_test.c') (Join-Path $out 'ugcc_core.lib') -o (Join-Path $out 'core_test.exe')
if ($LASTEXITCODE) { throw 'core_test.exe failed' }
# the chart writer's round trip over a game's charts (tests/dat_roundtrip.c)
& $clang -std=c11 @opt @warn (Join-Path $PSScriptRoot 'tests\dat_roundtrip.c') (Join-Path $src 'datfile.c') (Join-Path $src 'gz.c') (Join-Path $src 'ufile.c') -o (Join-Path $out 'dat_roundtrip.exe')
if ($LASTEXITCODE) { throw 'dat_roundtrip.exe failed' }
# the stage build (tools/ugcc_build.c) and the slide solver's proof over a game's charts (tests/slide_solve.c)
& $clang -std=c11 @opt @warn "-I$src" ('-I' + (Join-Path $opusSrc 'include')) (Join-Path $PSScriptRoot 'tools\ugcc_build.c') @mods $opusLib -o (Join-Path $out 'ugcc_build.exe')
if ($LASTEXITCODE) { throw 'ugcc_build.exe failed' }
& $clang -std=c11 @opt @warn "-I$src" ('-I' + (Join-Path $opusSrc 'include')) (Join-Path $PSScriptRoot 'tests\slide_solve.c') @mods $opusLib -o (Join-Path $out 'slide_solve.exe')
if ($LASTEXITCODE) { throw 'slide_solve.exe failed' }
# the media writers' proof over a game's jackets and music (tests/media_write.c)
& $clang -std=c11 @opt @warn "-I$src" ('-I' + (Join-Path $opusSrc 'include')) (Join-Path $PSScriptRoot 'tests\media_write.c') @mods $opusLib -o (Join-Path $out 'media_write.exe')
if ($LASTEXITCODE) { throw 'media_write.exe failed' }
# the level model fitted on a game's charts (tests/level_fit.c)
& $clang -std=c11 @opt @warn "-I$src" ('-I' + (Join-Path $opusSrc 'include')) (Join-Path $PSScriptRoot 'tests\level_fit.c') @mods $opusLib -o (Join-Path $out 'level_fit.exe')
if ($LASTEXITCODE) { throw 'level_fit.exe failed' }
# the model writer's round trip over a game's models (tests/tumo_roundtrip.c)
& $clang -std=c11 @opt @warn "-I$src" (Join-Path $PSScriptRoot 'tests\tumo_roundtrip.c') (Join-Path $src 'tumo.c') (Join-Path $src 'ufile.c') -o (Join-Path $out 'tumo_roundtrip.exe')
if ($LASTEXITCODE) { throw 'tumo_roundtrip.exe failed' }
# the model import (tests/model_import.c)
& $clang -std=c11 @opt @warn "-I$src" ('-I' + (Join-Path $opusSrc 'include')) (Join-Path $PSScriptRoot 'tests\model_import.c') @mods $opusLib -o (Join-Path $out 'model_import.exe')
if ($LASTEXITCODE) { throw 'model_import.exe failed' }
# the import of a game's songs into stage projects, built back (tests/import_roundtrip.c); the game's own reading through the DLL's API
& $clang -std=c11 @opt @warn "-I$src" ('-I' + (Join-Path $opusSrc 'include')) (Join-Path $PSScriptRoot 'tests\import_roundtrip.c') @mods $opusLib (Join-Path $out 'ugcc_core.lib') -o (Join-Path $out 'import_roundtrip.exe')
if ($LASTEXITCODE) { throw 'import_roundtrip.exe failed' }
# what the reader makes of a game folder (tests/gamedir_list.c), and modded song lists read (tests/modded_lists.c)
[string[]]$gdmods = 'gamedir.c', 'ufile.c', 'rules.c' | ForEach-Object { Join-Path $src $_ }
& $clang -std=c11 @opt @warn "-I$src" (Join-Path $PSScriptRoot 'tests\gamedir_list.c') @gdmods -o (Join-Path $out 'gamedir_list.exe')
if ($LASTEXITCODE) { throw 'gamedir_list.exe failed' }
& $clang -std=c11 @opt @warn "-I$src" (Join-Path $PSScriptRoot 'tests\modded_lists.c') (Join-Path $src 'ufile.c') (Join-Path $src 'rules.c') (Join-Path $src 'gz.c') -o (Join-Path $out 'modded_lists.exe')
if ($LASTEXITCODE) { throw 'modded_lists.exe failed' }
# pictures made into flat colour models: every pixel covered once by its colour, within the budget (tests/picture_test.c)
& $clang -std=c11 @opt @warn "-I$src" (Join-Path $PSScriptRoot 'tests\picture_test.c') (Join-Path $src 'png.c') (Join-Path $src 'picture.c') (Join-Path $src 'gz.c') (Join-Path $src 'ufile.c') -o (Join-Path $out 'picture_test.exe')
if ($LASTEXITCODE) { throw 'picture_test.exe failed' }
# a press and a direction from one button, before a SLIDE (tests/press_and_direction.c)
& $clang -std=c11 @opt @warn "-I$src" (Join-Path $PSScriptRoot 'tests\press_and_direction.c') (Join-Path $src 'ufile.c') (Join-Path $out 'ugcc_core.lib') -o (Join-Path $out 'press_and_direction.exe')
if ($LASTEXITCODE) { throw 'press_and_direction.exe failed' }
$plug = Join-Path $root 'unity\Assets\Plugins\x86_64'
if (Test-Path (Join-Path $root 'unity\Assets')) {
	New-Item -ItemType Directory -Force $plug | Out-Null
	Copy-Item (Join-Path $out 'ugcc_core.dll') $plug -Force
}
Write-Host "built $out\ugcc_core.dll, $out\core_test.exe"
