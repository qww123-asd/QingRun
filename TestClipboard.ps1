# No desktop, clipboard, hotkeys, input injection, API calls or credentials.
# Run with Windows PowerShell 5.1 or PowerShell 7 on Windows.
$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) {
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
}
if (-not (Test-Path -LiteralPath $compiler)) { throw 'Missing .NET Framework compiler' }
$root = $PSScriptRoot
if (-not (Test-Path -LiteralPath (Join-Path $root 'Desktop.cs'))) { $root = Split-Path -Parent $root }
$desktop = [IO.File]::ReadAllText((Join-Path $root 'Desktop.cs'))
$client = [IO.File]::ReadAllText((Join-Path $root 'ChatClient.cs'))
$limit = [regex]::Match($client, 'internal\s+const\s+int\s+MaxChars\s*=\s*\d+\s*;')
$iface = [regex]::Match($desktop, '(?s)internal\s+interface\s+ITarget\s*\{.*?\n\s*\}')
$start = $desktop.IndexOf('const uint Unicode=', [StringComparison]::Ordinal)
if (-not $limit.Success -or -not $iface.Success -or $start -lt 0) { throw 'Test source layout changed' }

# Compile the actual Exchange transaction methods with managed substitutes for
# the operating system. No production Win32 declaration or HTTP client is linked.
$mock = @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
namespace RunSe
{
    internal static class Win
    {
        internal static uint Pid(IntPtr owner) { return (uint)owner.ToInt64(); }
        internal static bool Released() { return true; }
    }
    internal static class ChatClient { /*MAX*/ }
    /*TARGET*/
    internal class MemoryClipboard
    {
        static uint sequence = 1;
        static IntPtr current, opened;
        static Dictionary<IntPtr,UIntPtr> sizes = new Dictionary<IntPtr,UIntPtr>();
        static SortedDictionary<uint,IntPtr> values = new SortedDictionary<uint,IntPtr>();
        internal static IntPtr GlobalAlloc(uint flags, UIntPtr size)
        {
            IntPtr h = Marshal.AllocHGlobal(checked((int)size.ToUInt64()));
            sizes.Add(h,size);
            return h;
        }
        internal static IntPtr GlobalFree(IntPtr mem)
        {
            if (!sizes.Remove(mem)) throw new Exception("Invalid allocation");
            Marshal.FreeHGlobal(mem);
            return IntPtr.Zero;
        }
        internal static IntPtr GlobalLock(IntPtr mem) { return mem; }
        internal static bool GlobalUnlock(IntPtr mem) { return true; }
        internal static UIntPtr GlobalSize(IntPtr mem) { return sizes[mem]; }
        internal static uint RegisterClipboardFormat(string s)
        {
            return s == "CanIncludeInClipboardHistory" ? 0xC001u : 0xC002u;
        }
        internal static uint GetClipboardSequenceNumber() { return sequence; }
        internal static IntPtr GetClipboardOwner() { return current; }
        internal static bool OpenClipboard(IntPtr hwnd)
        {
            if (opened != IntPtr.Zero || hwnd == IntPtr.Zero) throw new Exception("Unexpected open");
            opened = hwnd; return true;
        }
        static void AssertOpen() { if (opened == IntPtr.Zero) throw new Exception("Clipboard closed"); }
        internal static bool CloseClipboard() { AssertOpen(); opened = IntPtr.Zero; return true; }
        internal static bool EmptyClipboard()
        {
            AssertOpen();
            foreach (IntPtr mem in values.Values) GlobalFree(mem);
            values.Clear(); current = opened; sequence++; return true;
        }
        internal static uint EnumClipboardFormats(uint last)
        {
            AssertOpen(); foreach (uint key in values.Keys) if (key > last) return key;
            return 0;
        }
        internal static bool IsClipboardFormatAvailable(uint f) { AssertOpen(); return values.ContainsKey(f); }
        internal static IntPtr GetClipboardData(uint f)
        {
            AssertOpen(); return values.ContainsKey(f) ? values[f] : IntPtr.Zero;
        }
        internal static IntPtr SetClipboardData(uint f,IntPtr mem)
        {
            AssertOpen(); values.Add(f,mem); sequence++; return mem;
        }
        static void Payload(uint f,string s)
        {
            byte[] bytes = Encoding.Unicode.GetBytes(s + "\0");
            IntPtr h = GlobalAlloc(0,(UIntPtr)bytes.Length);
            Marshal.Copy(bytes,0,h,bytes.Length);
            SetClipboardData(f,h);
        }
        internal static void Seed(int pid,string s,uint extra)
        {
            OpenClipboard((IntPtr)pid);
            EmptyClipboard();
            if (s != null) Payload(13,s);
            if (extra != 0) Payload(extra,"metadata");
            CloseClipboard();
        }
        internal static string Peek(uint f)
        {
            if (opened != IntPtr.Zero) throw new Exception("Handle not closed");
            return values.ContainsKey(f) ? Marshal.PtrToStringUni(values[f]) : null;
        }
        internal static int Count { get { return values.Count; } }
        internal static int Blocks { get { return sizes.Count; } }
    }
    internal sealed class MockEditor : ITarget
    {
        public uint ProcessId { get { return 222; } }
        public bool Valid { get; set; }
        internal string Selection = Tests.Source;
        internal string Body = Tests.Prefix + Tests.Source + Tests.Suffix;
        internal int Copies, Pastes, CopyOwner = 222;
        internal uint Extra;
        internal bool RefusePaste;
        internal Action AfterCopy, AfterPaste;
        internal MockEditor() { Valid = true; }
        public bool Send(bool paste)
        {
            if (paste)
            {
                if (RefusePaste) return false;
                if (MemoryClipboard.Peek(0xC001) != "" || MemoryClipboard.Peek(0xC002) != "")
                    throw new Exception("Missing private format flags");
                Pastes++;
                Body = Tests.Prefix + MemoryClipboard.Peek(13) + Tests.Suffix;
                if (AfterPaste != null) AfterPaste();
            }
            else
            {
                Copies++;
                if (Selection != null) MemoryClipboard.Seed(CopyOwner, Selection, Extra);
                if (AfterCopy != null) AfterCopy();
            }
            return true;
        }
    }
    internal sealed class Tests : MemoryClipboard
    {
        internal const string Source = "我这边可能会晚到十分钟左右😅\r\n到了我再给你发个消息哈。";
        internal const string Prefix = "【前哨】";
        internal const string Suffix = "【后哨】\r\n这段不要替换。";
        const string Result = "我可能会晚到十分钟😅，\r\n到了再给你发消息哈。";
        const string Old = "先前复制的内容 🔎";
        static readonly Exchange exchange = new Exchange((IntPtr)111);
        static MockEditor target;
        static int passed, failed;
        static Task<string> Read() { return exchange.ReadOrReplace(target,null,null,CancellationToken.None); }
        static Task<string> Apply() { return exchange.ReadOrReplace(target,Source,Result,CancellationToken.None); }
        static void Check(bool condition) { if (!condition) throw new Exception("Assertion failed"); }
        static void Restored()
        {
            Check(Count == 2 && Peek(13) == Old && Peek(0xC010) == "metadata");
        }
        static async Task Reject(Task<string> operation,string part)
        {
            try { await operation; }
            catch (InvalidOperationException ex) {
                Check(ex.Message.Contains(part) && target.Pastes == 0 && target.Body == Prefix + Source + Suffix);
                return;
            }
            throw new Exception("Unexpected success");
        }
        static async Task Test(string name,Func<Task> run)
        {
            try {
                target = new MockEditor();
                Seed(333,Old,0xC010);
                await run();
                Seed(333,null,0);
                Check(Blocks == 0);
                passed++;
                Console.WriteLine("PASS " + name);
            } catch (Exception e) { failed++; Console.WriteLine("FAIL " + name + " " + e); }
        }
        static async Task Suite()
        {
            await Test("read multiline emoji and restore old text + custom data",async delegate {
                Check(await Read() == Source && target.Copies == 1 && target.Pastes == 0); Restored();
            });
            await Test("replace only selection after second copy",async delegate {
                Check(await Read() == Source && await Apply() == Source);
                Check(target.Copies == 2 && target.Pastes == 1 && target.Body == Prefix + Result + Suffix);
                Restored();
            });
            await Test("no selection never falls back to previous text",async delegate {
                target.Selection = null; await Reject(Read(),"选中"); Restored();
            });
            await Test("whitespace only",async delegate {
                target.Selection = "   \r\n"; await Reject(Read(),"选中"); Restored();
            });
            await Test("selection changed before replacement",async delegate {
                Check(await Read() == Source); target.Selection = "另一段"; await Reject(Apply(),"已变化"); Restored();
            });
            await Test("cancel before copy",async delegate {
                try { await exchange.ReadOrReplace(target,null,null,new CancellationToken(true)); }
                catch (OperationCanceledException) { Check(target.Copies == 0); Restored(); return; }
                throw new Exception("Not canceled");
            });
            await Test("cancel after copy",async delegate {
                using (var cts = new CancellationTokenSource()) {
                    target.AfterCopy = cts.Cancel;
                    try { await exchange.ReadOrReplace(target,Source,Result,cts.Token); }
                    catch (OperationCanceledException) { Check(target.Pastes == 0); Restored(); return; }
                    throw new Exception("Not canceled");
                }
            });
            await Test("focus lost after copy",async delegate {
                target.AfterCopy = delegate { target.Valid = false; };
                await Reject(Apply(),"已改变"); Restored();
            });
            await Test("paste refused",async delegate {
                target.RefusePaste = true; await Reject(Apply(),"粘贴"); Restored();
            });
            await Test("newer clipboard data survives paste",async delegate {
                target.AfterPaste = delegate { Seed(444,"新的内容",0); };
                await Apply(); Check(Peek(13) == "新的内容");
            });
            await Test("empty clipboard stays empty",async delegate {
                Seed(333,null,0); Check(await Read() == Source && Count == 0);
            });
            await Test("large selection refused",async delegate {
                target.Selection = new string('长',ChatClient.MaxChars + 1);
                await Reject(Read(),"分段"); Restored();
            });
            await Test("copy by different process not consumed or overwritten",async delegate {
                target.CopyOwner = 444; target.Selection = "其他进程";
                await Reject(Read(),"来自微信"); Check(Peek(13) == "其他进程");
            });
            await Test("files mixed with text rejected",async delegate {
                target.Extra = 15; await Reject(Read(),"纯文字"); Restored();
            });
            await Test("images mixed with text rejected",async delegate {
                target.Extra = 2; await Reject(Read(),"纯文字"); Restored();
            });
            await Test("explicit copy result",async delegate {
                await exchange.CopyResult(Result); Check(Peek(13) == Result);
            });
        }
        public static int Main()
        {
            Suite().GetAwaiter().GetResult();
            Console.WriteLine("Memory simulation only. {0} passed, {1} failed.",passed,failed);
            return failed == 0 ? 0 : 1;
        }
    }
    internal sealed class Exchange : MemoryClipboard
    {
        static bool TransientFormat(uint fmt) { return false; }
'@
$src = $mock.Replace('/*MAX*/', $limit.Value).Replace('/*TARGET*/', $iface.Value) + [Environment]::NewLine + $desktop.Substring($start)
if ($src -match 'DllImport|SendInput|Windows.Forms|HttpClient|user32\.dll') { throw 'Unexpected live dependency' }
$stem = Join-Path $PSScriptRoot ('TestClipboard.' + [Guid]::NewGuid().ToString('N'))
$cs = $stem + '.cs'
$exe = $stem + '.exe'
try {
    [IO.File]::WriteAllText($cs, $src, [Text.UTF8Encoding]::new($true))
    & $compiler /nologo /target:exe /optimize+ /codepage:65001 "/out:$exe" $cs
    if ($LASTEXITCODE -ne 0) { throw 'Compilation failed' }
    & $exe
    if ($LASTEXITCODE -ne 0) { throw 'Clipboard simulation failed' }
} finally {
    foreach ($item in @($cs, $exe)) {
        if (Test-Path -LiteralPath $item) { Remove-Item -LiteralPath $item -Force }
    }
}
