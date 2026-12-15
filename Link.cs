using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using Microsoft.Win32;

namespace RunSe
{
    internal sealed class LinkState
    {
        int missing;
        internal bool Active {get;private set;}
        internal bool Tick(bool enabled,bool wechatRunning)
        {
            bool before=Active;
            if(!enabled || wechatRunning){missing=0;Active=true;}
            else if(Active && ++missing>=2){Active=false;missing=0;}
            return Active!=before;
        }
    }

    internal static class Login
    {
        const string Key=@"Software\Microsoft\Windows\CurrentVersion\Run";
        const string Value="QingRun.WeChat";
        internal static string Command(string file) {return "\""+file+"\" --follow";}
        internal static string Current {get{return Assembly.GetExecutingAssembly().Location;}}
        internal static string Installed {get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"QingRun","轻润.exe");}}
        internal static bool IsOwn(string cmd)
        {
            return String.Equals(cmd,Command(Current),StringComparison.OrdinalIgnoreCase) ||
                   String.Equals(cmd,Command(Installed),StringComparison.OrdinalIgnoreCase);
        }
        internal static bool Enabled
        {
            get
            {
                try{using(var run=Registry.CurrentUser.OpenSubKey(Key))
                    return run!=null && IsOwn(run.GetValue(Value) as string);}
                catch{return false;}
            }
        }
        internal static bool Set(bool enabled)
        {
            try
            {
                using(var run=Registry.CurrentUser.CreateSubKey(Key))
                {
                    object existing=run.GetValue(Value);
                    if(existing!=null && !IsOwn(existing as string)) return false;
                    if(enabled)
                    {
                        string executable=Current;
                        if(File.Exists(Installed) && FileVersionInfo.GetVersionInfo(Installed).FileVersion==FileVersionInfo.GetVersionInfo(Current).FileVersion)
                            executable=Installed;
                        run.SetValue(Value,Command(executable),RegistryValueKind.String);
                    }
                    else if(existing!=null) run.DeleteValue(Value,false);
                }
                return Enabled==enabled;
            }
            catch{return false;}
        }
    }

    // Only check the current session's two desktop-client process names. A live
    // process is reused until exit. No chat data, command lines or window titles.
    internal sealed class WechatPresence : IDisposable
    {
        readonly int session;
        Process instance;
        internal WechatPresence(){using(var p=Process.GetCurrentProcess())session=p.SessionId;}
        internal bool Running()
        {
            if(instance!=null)
            {
                try{if(!instance.HasExited)return true;}catch{}
                Dispose();
            }
            foreach(var name in new[]{"Weixin","WeChat"})
            {
                Process[] group;
                try{group=Process.GetProcessesByName(name);}catch{continue;}
                foreach(var p in group)
                {
                    try
                    {
                        if(instance==null && p.SessionId==session && !p.HasExited)
                            instance=p;
                    }
                    catch{}
                    finally{if(p!=instance)p.Dispose();}
                }
                if(instance!=null)return true;
            }
            return false;
        }
        public void Dispose(){if(instance!=null){instance.Dispose();instance=null;}}
    }
}
