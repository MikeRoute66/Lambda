$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) { $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
& $compiler /nologo /target:exe /main:Tests /out:"$PSScriptRoot\LambdaDiagrams.Tests.exe" /reference:System.Numerics.dll /reference:System.Core.dll /reference:System.Xml.dll "$PSScriptRoot\LambdaDiagrams.cs" "$PSScriptRoot\Arithmetic.cs" "$PSScriptRoot\ChurchLibrary.cs" "$PSScriptRoot\ExpressionStore.cs" "$PSScriptRoot\Interpreter.cs" "$PSScriptRoot\Tests.cs"
if ($LASTEXITCODE -ne 0) { throw 'Test build failed.' }
& "$PSScriptRoot\LambdaDiagrams.Tests.exe"
if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }
