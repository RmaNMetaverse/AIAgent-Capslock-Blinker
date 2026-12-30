param([string]$OutputPath = (Join-Path $PSScriptRoot 'AIAgent-CapslockBlinker.exe'))

$ErrorActionPreference = 'Stop'
$compiler = Join-Path ([System.Runtime.InteropServices.RuntimeEnvironment]::GetRuntimeDirectory()) 'csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) {
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
}
if (-not (Test-Path -LiteralPath $compiler)) {
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
}
if (-not (Test-Path -LiteralPath $compiler)) {
    throw 'The Windows .NET Framework C# compiler was not found.'
}

$sources = Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -Filter '*.cs' -File
$assets = Join-Path $PSScriptRoot 'assets'
& $compiler /nologo /target:winexe /optimize+ /warnaserror+ `
    /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Web.Extensions.dll `
    "/win32icon:$assets\AIAgent-CapslockBlinker.ico" `
    "/resource:$assets\AIAgent-CapslockBlinker.ico,TrayActive.ico" `
    "/resource:$assets\Idle.ico,TrayIdle.ico" "/resource:$assets\Warning.ico,TrayWarning.ico" `
    "/out:$OutputPath" $sources.FullName
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
