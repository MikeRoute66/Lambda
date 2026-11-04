$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) { $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
& $compiler /nologo /target:exe /out:"$PSScriptRoot\LambdaDiagrams.BrowserTests.exe" /reference:System.Web.Extensions.dll "$PSScriptRoot\BrowserChecks.cs"
if ($LASTEXITCODE -ne 0) { throw 'Browser test build failed.' }
& "$PSScriptRoot\LambdaDiagrams.BrowserTests.exe"
if ($LASTEXITCODE -ne 0) { throw 'Browser tests failed.' }
