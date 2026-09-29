# build.ps1 -- the core with LLVM clang (Windows, MSVC ABI): build/ugcc_core.dll
# and build/core_test.exe; copies the DLL into the Unity project's plugins.
#   powershell -File core/build.ps1 [-Debug]
param([switch]$Debug)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$clang = 'C:\Program Files\LLVM\bin\clang.exe'
if (-not (Test-Path $clang)) { $clang = 'clang' }
$out = Join-Path $root 'build'
New-Item -ItemType Directory -Force $out | Out-Null
$src = Join-Path $PSScriptRoot 'src'
$files = 'chart.c', 'judge.c', 'score.c', 'render_project.c', 'config.c', 'input_sides.c',
	'gz.c', 'ufile.c', 'src_chart.c', 'gamedir.c', 'media.c', 'ugcc_api.c' |
	ForEach-Object { Join-Path $src $_ }
[string[]]$opt = if ($Debug) { @('-O0', '-g') } else { @('-O2') }
[string[]]$warn = @('-Wall', '-Wextra', '-Wno-unused-parameter', '-Wno-missing-field-initializers', '-Wno-sign-compare', '-D_CRT_SECURE_NO_WARNINGS', '-D_CRT_NONSTDC_NO_WARNINGS')
& $clang -std=c11 @opt @warn "-I$src" -shared -o (Join-Path $out 'ugcc_core.dll') @files
if ($LASTEXITCODE) { throw 'ugcc_core.dll failed' }
& $clang -std=c11 @opt @warn (Join-Path $PSScriptRoot 'tests\core_test.c') (Join-Path $out 'ugcc_core.lib') -o (Join-Path $out 'core_test.exe')
if ($LASTEXITCODE) { throw 'core_test.exe failed' }
$plug = Join-Path $root 'unity\Assets\Plugins\x86_64'
if (Test-Path (Join-Path $root 'unity\Assets')) {
	New-Item -ItemType Directory -Force $plug | Out-Null
	Copy-Item (Join-Path $out 'ugcc_core.dll') $plug -Force
}
Write-Host "built $out\ugcc_core.dll, $out\core_test.exe"
