# run.ps1 -- compile the Unity project's C# bindings with the .NET Framework
# compiler (C# 5) and run them against build/ugcc_core.dll.
#   powershell -File tools/bindings_test/run.ps1 [chart.wch [difficulty]]
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$exe = Join-Path $repo 'build\bindings_test.exe'
$bind = Join-Path $repo 'unity\Assets\Scripts\Core\UgccCore.cs'
$test = Join-Path $PSScriptRoot 'BindingsTest.cs'
& $csc /nologo /platform:x64 "/out:$exe" $bind $test
if ($LASTEXITCODE) { throw 'csc failed' }
& $exe @args
exit $LASTEXITCODE
