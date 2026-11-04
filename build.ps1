$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) { $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
if (-not (Test-Path -LiteralPath $compiler)) { throw 'Install .NET Framework 4.8 or use the .NET SDK project.' }
& $compiler /nologo /target:winexe /reference:System.Numerics.dll /out:"$PSScriptRoot\LambdaDiagrams.exe" "$PSScriptRoot\LambdaDiagrams.cs" "$PSScriptRoot\Arithmetic.cs" "$PSScriptRoot\ChurchLibrary.cs" "$PSScriptRoot\ExpressionStore.cs" "$PSScriptRoot\Interpreter.cs" "$PSScriptRoot\Server.cs"
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
Write-Host 'Built LambdaDiagrams.exe'
