$ErrorActionPreference = 'Stop'
$Root = Split-Path $PSScriptRoot -Parent
$Output = Join-Path $Root 'obj'
New-Item -ItemType Directory -Force -Path $Output | Out-Null
& (Join-Path $Root 'Build.ps1') -OutputPath (Join-Path $Output 'AIAgent-CapslockBlinker.exe')

$Compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$Sources = (Get-ChildItem -LiteralPath (Join-Path $Root 'src') -Filter '*.cs').FullName
foreach ($Test in 'AgentIntegrationTests', 'MonitorTests') {
    & $Compiler /nologo /target:exe /warnaserror+ /reference:System.Windows.Forms.dll /reference:System.Drawing.dll `
        /reference:System.Web.Extensions.dll "/main:AIAgentCapslockBlinker.$Test" `
        "/out:$Output\$Test.exe" $Sources "$Root\tests\$Test.cs"
    if ($LASTEXITCODE) { throw "$Test compilation failed." }
}
& "$Output\MonitorTests.exe"
if ($LASTEXITCODE) { throw 'Monitor tests failed.' }
foreach ($Test in 'TestAgentHooks', 'TestHistoryIndex') {
    & python "$Root\tests\$Test.py"
    if ($LASTEXITCODE) { throw "$Test failed." }
}
