# Build the actual assistant against the same in-memory editor as TestClipboard.
$ErrorActionPreference='Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
$mockTest=[IO.File]::ReadAllText((Join-Path $PSScriptRoot 'TestClipboard.ps1'))
$desktop=[IO.File]::ReadAllText((Join-Path $PSScriptRoot 'Desktop.cs'))
$start=$mockTest.IndexOf('internal class MemoryClipboard')
$end=$mockTest.IndexOf("internal sealed class Exchange : MemoryClipboard")
$end2=$desktop.IndexOf('const uint Unicode=')
$iface=$desktop.IndexOf('internal interface ITarget')
$until=$desktop.IndexOf('internal sealed class Wechat')
$fake=@"
using System;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
namespace RunSe
{
    internal static class Win
    {
        internal static bool Released(){return true;}
        internal static uint Pid(IntPtr owner){return (uint)owner.ToInt64();}
        internal static bool UnregisterHotKey(IntPtr hwnd,int id){return false;}
        internal static bool RegisterHotKey(IntPtr hwnd,int id,uint mods,uint key){throw new Exception();}
        internal static int SetWindowLong(IntPtr h,int i,int v){throw new Exception();}
        internal static int GetWindowLong(IntPtr h,int i){throw new Exception();}
        internal struct Rect {internal int Left,Top,Right,Bottom;}
        internal static bool GetWindowRect(IntPtr hwnd,out Rect r){throw new Exception();}
    }
"@
$fake += $desktop.Substring($iface,$until-$iface)
$fake += $mockTest.Substring($start,$end-$start).Replace('MockEditor','Wechat').Replace('internal Wechat()','internal IntPtr Handle {get{return IntPtr.Zero;}} internal static Wechat Current(){throw new Exception();} internal Wechat()')
$fake += 'internal sealed class Exchange : MemoryClipboard {static bool TransientFormat(uint fmt){return false;}'
$fake += $desktop.Substring($end2)
if($fake -match 'DllImport|SendInput|user32\.dll'){throw 'Unexpected native I/O'}
$fx=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$stem='TestClick.'+[guid]::NewGuid().ToString('N')
$cs=Join-Path $PSScriptRoot ($stem+'.cs')
$exe=Join-Path $PSScriptRoot ($stem+'.exe')
[IO.File]::WriteAllText($cs,$fake,[Text.UTF8Encoding]::new($true))
& "$fx\csc.exe" /nologo /nowarn:0649 /langversion:5 /codepage:65001 /platform:x64 "/lib:$fx\WPF" /r:PresentationCore.dll,PresentationFramework.dll,WindowsBase.dll,System.Xaml.dll,System.Net.Http.dll,System.Web.Extensions.dll,System.Windows.Forms.dll,System.Drawing.dll,System.Security.dll /resource:Theme.xaml,Theme.xaml /resource:Panel.xaml,Panel.xaml /resource:Main.xaml,Main.xaml "/out:$exe" /main:RunSe.ClickThrough $cs App.cs Link.cs Provider.cs Settings.cs ChatClient.cs ClickThrough.cs
if($LASTEXITCODE -ne 0){throw 'Could not compile UI test'}
& $exe
if($LASTEXITCODE -ne 0){throw 'UI test failed'}
} finally {
    foreach($file in @($cs,$exe)) {if($file -and (Test-Path -LiteralPath $file)){Remove-Item -LiteralPath $file -Force}}
    Pop-Location
}
