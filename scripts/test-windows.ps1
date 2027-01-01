$ErrorActionPreference = 'Stop'
$Root = Split-Path $PSScriptRoot -Parent
$Output = Join-Path $Root 'obj'
New-Item -ItemType Directory -Force -Path $Output | Out-Null
& (Join-Path $Root 'Build.ps1') -OutputPath (Join-Path $Output 'AIAgent-CapslockBlinker.exe')

$Compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$Sources = (Get-ChildItem -LiteralPath (Join-Path $Root 'src') -Filter '*.cs').FullName
foreach ($Test in 'AgentIntegrationTests', 'MonitorTests', 'KeyboardLedTests') {
    & $Compiler /nologo /target:exe /warnaserror+ /reference:System.Windows.Forms.dll /reference:System.Drawing.dll `
        /reference:System.Web.Extensions.dll "/main:AIAgentCapslockBlinker.$Test" `
        "/out:$Output\$Test.exe" $Sources "$Root\tests\$Test.cs"
    if ($LASTEXITCODE) { throw "$Test compilation failed." }
}
& $Compiler /nologo /target:exe /warnaserror+ /reference:System.Windows.Forms.dll /reference:System.Drawing.dll `
    /reference:System.Web.Extensions.dll "/main:AIAgentCapslockBlinker.TrayExitTests" `
    "/resource:$Root\assets\AIAgent-CapslockBlinker.ico,TrayActive.ico" `
    "/resource:$Root\assets\Idle.ico,TrayIdle.ico" "/resource:$Root\assets\Warning.ico,TrayWarning.ico" `
    "/out:$Output\TrayExitTests.exe" $Sources "$Root\tests\TrayExitTests.cs"
if ($LASTEXITCODE) { throw 'Tray exit test compilation failed.' }

$TrayOutput = Join-Path $Output 'tray-exit-out.txt'
$TrayErrors = Join-Path $Output 'tray-exit-err.txt'
$TrayProcess = Start-Process -FilePath (Join-Path $Output 'TrayExitTests.exe') -PassThru -WindowStyle Hidden `
    -RedirectStandardOutput $TrayOutput -RedirectStandardError $TrayErrors
if (-not $TrayProcess.WaitForExit(10000)) {
    Stop-Process -Id $TrayProcess.Id -Force
    throw 'Tray Exit did not terminate the process within 10 seconds.'
}
Get-Content -LiteralPath $TrayOutput
Get-Content -LiteralPath $TrayErrors
if ($TrayProcess.ExitCode) { throw 'Tray Exit test failed.' }

& "$Output\MonitorTests.exe"
if ($LASTEXITCODE) { throw 'Monitor tests failed.' }
& "$Output\KeyboardLedTests.exe"
if ($LASTEXITCODE) { throw 'Keyboard LED tests failed.' }
foreach ($Test in 'TestAgentHooks', 'TestHistoryIndex') {
    & python "$Root\tests\$Test.py"
    if ($LASTEXITCODE) { throw "$Test failed." }
}
