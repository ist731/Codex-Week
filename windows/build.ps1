param([switch]$Test)
$ErrorActionPreference = 'Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    $flags = @('/nologo','/codepage:65001','/optimize+','/platform:x64','/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/r:System.Web.Extensions.dll')
    $sources = @('Program.cs','Bar.cs','Flyout.cs','Paint.cs','Layer.cs','Limit.cs','Update.cs','Activity.cs','ActivityView.cs')
    & $compiler @flags /out:Art.exe Art.cs Paint.cs
    if ($LASTEXITCODE) {throw 'Art build failed'}
    .\Art.exe
    if ($LASTEXITCODE) {throw 'Icon generation failed'}
    $flags += '/resource:..\release\Update.cer,CodexWeek.Update.cer'
    & $compiler @flags /target:winexe /win32icon:CodexWeek.ico /win32manifest:app.manifest /out:CodexWeek.exe @sources
    if ($LASTEXITCODE) {throw 'Build failed'}
    & $compiler @flags /out:Tests.exe /main:Tests Tests.cs ActivityTests.cs @sources
    if ($LASTEXITCODE) {throw 'Test build failed'}
    .\Tests.exe
    if ($LASTEXITCODE) {throw 'Tests failed'}
    if ($Test) {
        & $compiler @flags /out:InterfaceTests.exe /win32manifest:app.manifest /main:InterfaceTests InterfaceTests.cs RefreshTests.cs StressTests.cs @sources
        if ($LASTEXITCODE) {throw 'UI test build failed'}
        .\InterfaceTests.exe
        if ($LASTEXITCODE) {throw 'UI tests failed'}
    }
} finally { Pop-Location }
