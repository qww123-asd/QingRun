param([switch]$Tests)
$ErrorActionPreference = 'Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
    $fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
    $csc = Join-Path $fx 'csc.exe'
    $refs = @('/nologo','/codepage:65001','/optimize+','/platform:x64','/langversion:5',"/lib:$fx\WPF",'/r:WindowsBase.dll,PresentationCore.dll,PresentationFramework.dll,System.Xaml.dll,System.Net.Http.dll,System.Web.Extensions.dll,System.Windows.Forms.dll,System.Drawing.dll,System.Security.dll')
    & $csc @refs /out:IconBuilder.exe Icon.cs
    if ($LASTEXITCODE -ne 0) {throw "Icon compile failed"}
    & '.\IconBuilder.exe'
    if ($LASTEXITCODE -ne 0) {throw "Icon creation failed"}
    $src = @('/win32manifest:app.manifest','/win32icon:QingRun.ico','/resource:Theme.xaml,Theme.xaml','/resource:Panel.xaml,Panel.xaml','/resource:Main.xaml,Main.xaml','/resource:QingRun.ico,QingRun.ico','Desktop.cs','ChatClient.cs','App.cs')
    $src += @('Link.cs','Provider.cs','Settings.cs')
    & $csc @refs /target:winexe /out:QingRun.exe @src
    if ($LASTEXITCODE -ne 0) {throw "App compile failed"}
    if($Tests) {
        & $csc @refs /target:exe /main:RunSe.Smoke /out:Tests.exe @src ApiTests.cs LinkTests.cs Tests.cs
        if ($LASTEXITCODE -ne 0) {throw "Test compile failed"}
        & '.\Tests.exe'
        if ($LASTEXITCODE -ne 0) {throw "Tests failed"}
        & '.\TestClipboard.ps1'
        & '.\TestClick.ps1'
    }
    Write-Output "Built QingRun.exe"
} finally {Pop-Location}
