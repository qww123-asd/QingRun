using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace RunSe
{
    internal static class Win
    {
        [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll")] internal static extern bool RegisterHotKey(IntPtr hwnd,int id,uint mods,uint key);
        [DllImport("user32.dll")] internal static extern bool UnregisterHotKey(IntPtr hwnd,int id);
        [DllImport("user32.dll")] internal static extern int GetWindowLong(IntPtr hwnd,int index);
        [DllImport("user32.dll")] internal static extern int SetWindowLong(IntPtr hwnd,int index,int value);
        [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint id, ref GuiInfo info);
        [DllImport("user32.dll")] internal static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] static extern uint SendInput(uint n,Input[] input,int size);
        [StructLayout(LayoutKind.Sequential)] internal struct Rect {internal int Left, Top, Right, Bottom;}
        [StructLayout(LayoutKind.Sequential)] struct GuiInfo
        {
            internal int Size, Flags;
            internal IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret;
            internal Rect Rect;
        }
        // INPUT is 40 bytes on x64. The union is sized to the larger MOUSEINPUT.
        [StructLayout(LayoutKind.Sequential)] internal struct Keyboard
        {
            internal ushort Key, Scan;
            internal uint Flags, Time;
            internal UIntPtr Extra;
        }
        [StructLayout(LayoutKind.Sequential,Size=40)] internal struct Input
        {
            internal int Type;
            internal Keyboard Keyboard;
            internal Input(ushort vk,bool up)
            {
                Type=1;
                Keyboard=new Keyboard {Key=vk,Flags=up?2u:0u};
            }
        }
        internal static uint Pid(IntPtr hwnd)
        {
            if (hwnd==IntPtr.Zero) return 0;
            uint id;
            GetWindowThreadProcessId(hwnd,out id);
            return id;
        }
        internal static IntPtr Focused(IntPtr hwnd)
        {
            uint pid;
            uint tid=GetWindowThreadProcessId(hwnd,out pid);
            GuiInfo info=new GuiInfo { Size=Marshal.SizeOf(typeof(GuiInfo)) };
            return tid!=0 && GetGUIThreadInfo(tid,ref info) ? info.Focus : IntPtr.Zero;
        }
        internal static bool Released()
        {
            foreach (int vk in new [] {16,17,18,91,92,1,2,0x52,0x4A,0x47,0x50})
                if (GetAsyncKeyState(vk)<0) return false;
            return true;
        }
        internal static Input[] Sequence(bool paste)
        {
            ushort vk=paste?(ushort)0x56:(ushort)0x43;
            return new []{new Input(17,false),new Input(vk,false),new Input(vk,true),new Input(17,true)};
        }
        internal static bool Combo(bool paste)
        {
            var seq=Sequence(paste);
            int size=Marshal.SizeOf(typeof(Input));
            uint sent=SendInput(4,seq,size);
            if(sent==2)SendInput(2,new[]{seq[2],seq[3]},size);
            else if(sent==1 || sent==3)SendInput(1,new[]{seq[3]},size);
            return sent==4;
        }
    }

    internal interface ITarget
    {
        uint ProcessId {get;}
        bool Valid {get;}
        bool Send(bool paste);
    }

    internal sealed class Wechat : ITarget
    {
        internal IntPtr Handle {get; private set;}
        IntPtr focus;
        public uint ProcessId {get; private set;}
        internal static Wechat Current()
        {
            IntPtr h=Win.GetForegroundWindow();
            uint pid=Win.Pid(h);
            if (pid==0) return null;
            try
            {
                using(var p=Process.GetProcessById((int)pid))
                {
                    string name=p.ProcessName.ToLowerInvariant();
                    if (name!="weixin" && name!="wechat") return null;
                }
                return new Wechat{Handle=h,ProcessId=pid,focus=Win.Focused(h)};
            }
            catch {return null;}
        }
        public bool Valid
        {
            get {return Handle==Win.GetForegroundWindow() && Win.Pid(Handle)==ProcessId
                   && (focus==IntPtr.Zero || Win.Focused(Handle)==focus);}
        }
        public bool Send(bool paste) {return Valid && Win.Released() && Win.Combo(paste);}
    }

    // A short clipboard transaction, never held open across an await or a network request.
    internal sealed class Exchange
    {
        [DllImport("user32.dll")] static extern bool OpenClipboard(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool CloseClipboard();
        [DllImport("user32.dll")] static extern bool EmptyClipboard();
        [DllImport("user32.dll")] internal static extern uint GetClipboardSequenceNumber();
        [DllImport("user32.dll")] static extern IntPtr GetClipboardOwner();
        [DllImport("user32.dll")] static extern uint EnumClipboardFormats(uint last);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClipboardFormatName(uint f,StringBuilder name,int count);
        [DllImport("user32.dll")] static extern IntPtr GetClipboardData(uint format);
        [DllImport("user32.dll")] static extern bool IsClipboardFormatAvailable(uint format);
        [DllImport("user32.dll")] static extern IntPtr SetClipboardData(uint format,IntPtr handle);
        [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern uint RegisterClipboardFormat(string format);
        [DllImport("kernel32.dll")] static extern IntPtr GlobalAlloc(uint flags, UIntPtr size);
        [DllImport("kernel32.dll")] static extern IntPtr GlobalFree(IntPtr handle);
        [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr handle);
        [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr handle);
        [DllImport("kernel32.dll")] static extern UIntPtr GlobalSize(IntPtr handle);

        static bool TransientFormat(uint fmt)
        {
            // OLE's live COM references and source-window handles are invalid after the copy.
            if(fmt<0xC000) return false;
            var name=new StringBuilder(256);
            if(GetClipboardFormatName(fmt,name,name.Capacity)==0) return true;
            switch(name.ToString())
            {
                case "DataObject": case "Ole Private Data": case "Ole Source Window":
                case "Link Source": case "Embed Source": case "Embedded Object":
                case "ObjectLink": case "OwnerLink": return true;
                default: return false;
            }
        }
        const uint Unicode=13;
        const string NoSelection="请先在微信输入框里选中一段文字，再按快捷键。";
        const string Busy="剪贴板正忙，请稍后重试。";
        const string Changed="窗口或选区已改变，已停止操作。";
        const string TooLarge="剪贴板里有较大或特殊的内容，请先自行复制一段普通文字。";
        readonly IntPtr owner;
        internal Exchange(IntPtr hwnd){owner=hwnd;}
        sealed class Block {internal uint Format; internal byte[] Bytes;}
        sealed class Backup
        {
            internal uint Sequence;
            internal List<Block> Items=new List<Block>();
        }
        async Task Open()
        {
            for(int i=0;i<15;i++)
            {
                if(OpenClipboard(owner)) return;
                await Task.Delay(16);
            }
            throw new InvalidOperationException(Busy);
        }
        static byte[] Read(uint format,int remaining)
        {
            IntPtr h=GetClipboardData(format);
            if (h==IntPtr.Zero) return null;
            ulong n=GlobalSize(h).ToUInt64();
            if(n==0) return null;
            if(n>(ulong)remaining) throw new InvalidOperationException(TooLarge);
            IntPtr p=GlobalLock(h);
            if(p==IntPtr.Zero) return null;
            try
            {
                var arr=new byte[(int)n];
                Marshal.Copy(p,arr,0,arr.Length);
                return arr;
            }
            finally {GlobalUnlock(h);}
        }
        static void Put(uint format,byte[] bytes)
        {
            IntPtr h=GlobalAlloc(0x42,(UIntPtr)bytes.Length);
            if(h==IntPtr.Zero) throw new InvalidOperationException(Busy);
            try
            {
                IntPtr p=GlobalLock(h);
                if(p==IntPtr.Zero) throw new InvalidOperationException(Busy);
                try {Marshal.Copy(bytes,0,p,bytes.Length);}
                finally {GlobalUnlock(h);}
                if(SetClipboardData(format,h)==IntPtr.Zero) throw new InvalidOperationException(Busy);
                h=IntPtr.Zero;
            }
            finally {if(h!=IntPtr.Zero)GlobalFree(h);}
        }
        async Task<Backup> Snapshot()
        {
            var backup=new Backup();
            await Open();
            try
            {
                int left=32*1024*1024;
                var formats=new List<uint>();
                uint f=0;
                while((f=EnumClipboardFormats(f))!=0) formats.Add(f);
                foreach(uint fmt in formats)
                {
                    // Do not dereference GDI handles, application-private handles or owner-display data.
                    if(fmt==2 || fmt==3 || fmt==9 || fmt==14 || (fmt>=0x80 && fmt<0xC000) || TransientFormat(fmt)) continue;
                    byte[] bytes=Read(fmt,left);
                    if(bytes==null) continue;
                    left-=bytes.Length;
                    backup.Items.Add(new Block{Format=fmt,Bytes=bytes});
                }
                if(formats.Count!=0 && (backup.Items.Count==0 || (formats.Contains(Unicode) && !backup.Items.Exists(x=>x.Format==Unicode))))
                    throw new InvalidOperationException(TooLarge);
                backup.Sequence=GetClipboardSequenceNumber();
            }
            finally {CloseClipboard();}
            return backup;
        }
        static void PrivateFormats()
        {
            Put(RegisterClipboardFormat("CanIncludeInClipboardHistory"),new byte[4]);
            Put(RegisterClipboardFormat("CanUploadToCloudClipboard"),new byte[4]);
        }
        static void Fill(Backup b)
        {
            if(!EmptyClipboard()) throw new InvalidOperationException(Busy);
            foreach (Block blk in b.Items) Put(blk.Format,blk.Bytes);
        }
        async Task Restore(Backup backup,uint expected)
        {
            if(expected==0 || GetClipboardSequenceNumber()!=expected) return;
            await Open();
            try
            {
                if(GetClipboardSequenceNumber()!=expected) return;
                Fill(backup);
            }
            finally {CloseClipboard();}
        }
        static void Ensure(ITarget t)
        {
            if(!t.Valid) throw new InvalidOperationException(Changed);
        }
        static async Task WaitForRelease(ITarget t,CancellationToken token)
        {
            for(int i=0;i<100;i++)
            {
                token.ThrowIfCancellationRequested();
                Ensure(t);
                if(Win.Released()) return;
                await Task.Delay(18,token);
            }
            throw new InvalidOperationException("请松开快捷键后再试。");
        }
        // Read only a NEW copy owned by the intended process. A stale clipboard is never a fallback.
        internal async Task<string> ReadOrReplace(ITarget t, string original, string replacement, CancellationToken token)
        {
            await WaitForRelease(t,token);
            Backup b=await Snapshot();
            uint ours=0;
            string selected=null;
            System.Runtime.ExceptionServices.ExceptionDispatchInfo error=null;
            try
            {
                token.ThrowIfCancellationRequested();
                Ensure(t);
                if(b.Sequence!=GetClipboardSequenceNumber() || !t.Send(false))
                    throw new InvalidOperationException("无法复制选区，请重新选择后再试。");
                for(int i=0;i<44 && GetClipboardSequenceNumber()==b.Sequence;i++) await Task.Delay(16);
                if(GetClipboardSequenceNumber()==b.Sequence) throw new InvalidOperationException(NoSelection);
                await Open();
                string text;
                try
                {
                    if(Win.Pid(GetClipboardOwner())!=t.ProcessId || GetClipboardSequenceNumber()==b.Sequence)
                        throw new InvalidOperationException("无法确认选区来自微信，请重新选择文字。");
                    ours=GetClipboardSequenceNumber();
                    Ensure(t);
                    token.ThrowIfCancellationRequested();
                    if(!IsClipboardFormatAvailable(Unicode) || IsClipboardFormatAvailable(15) || IsClipboardFormatAvailable(2))
                        throw new InvalidOperationException("请选择纯文字，不要包含图片或文件。");
                    byte[] data=Read(Unicode,1024*1024);
                    ours=GetClipboardSequenceNumber();
                    if(data==null) throw new InvalidOperationException(NoSelection);
                    text=Encoding.Unicode.GetString(data);
                    int zero=text.IndexOf('\0');
                    if(zero>=0) text=text.Substring(0,zero);
                    if(String.IsNullOrWhiteSpace(text)) throw new InvalidOperationException(NoSelection);
                    if(text.Length>ChatClient.MaxChars) throw new InvalidOperationException("请分段润色，每次最多 2,000 个字符。");
                    if(replacement!=null)
                    {
                        if(!String.Equals(text,original,StringComparison.Ordinal))
                            throw new InvalidOperationException("选中的文字已变化，原文未替换。");
                        if(!EmptyClipboard())throw new InvalidOperationException(Busy);
                        try
                        {
                            Put(Unicode,Encoding.Unicode.GetBytes(replacement+"\0"));
                            PrivateFormats();
                        }
                        catch {Fill(b);ours=0;throw;}
                    }
                }
                finally {CloseClipboard();}
                if(replacement!=null)
                {
                    if (GetClipboardOwner()!=owner) throw new InvalidOperationException(Changed);
                    ours=GetClipboardSequenceNumber();
                    token.ThrowIfCancellationRequested();
                    Ensure(t);
                    if(GetClipboardSequenceNumber()!=ours || !t.Send(true))
                        throw new InvalidOperationException("未能粘贴，请点「复制」后自行粘贴。");
                    await Task.Delay(400);
                }
                selected=text;
            }
            catch(Exception ex) {error=System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex);}
            try {await Restore(b,ours);}
            catch {throw new InvalidOperationException("未能还原剪贴板，请检查草稿及剪贴板内容。");}
            if(error!=null) error.Throw();
            return selected;
        }
        internal async Task CopyResult(string text)
        {
            await Open();
            try
            {
                if(!EmptyClipboard())throw new InvalidOperationException(Busy);
                Put(Unicode,Encoding.Unicode.GetBytes(text+"\0"));
            }
            finally {CloseClipboard();}
        }
    }
}
