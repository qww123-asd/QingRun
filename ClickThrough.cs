// Exercises the actual WPF button -> Apply -> Exchange path with an in-memory target.
// The mock build replaces desktop I/O. Never attaches to WeChat or the system clipboard.
using System;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Threading.Tasks;

namespace RunSe
{
    internal sealed class ClickThrough
    {
        static int result=1;
        static void Require(bool ok,string message){if(!ok)throw new Exception(message);}
        [STAThread]public static int Main()
        {
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            Ui.Load();
            app.Dispatcher.BeginInvoke(new Action(Verify));
            app.Run();
            return result;
        }
        static void Set(Assistant p,string field,object value)
        {
            typeof(Assistant).GetField(field,BindingFlags.Instance|BindingFlags.NonPublic).SetValue(p,value);
        }
        static async void Verify()
        {
            try
            {
                var cases=new[]{"明天再联系","等明天再联系吧","咱们明天再聊"};
                using(var p=new Assistant(true))
                {
                    Set(p,"exchange",new Exchange((IntPtr)111));
                    for(int i=0;i<5;i++)
                    {
                        MemoryClipboard.Seed(333,"old value",0);
                        var target=new Wechat();
                        var s=new Session{Target=target,Original="明天在联系",Choices=cases,Result=cases[0],
                            StyleName="礼貌委婉",Key="Ctrl + Alt + J",Model="example-chat"};
                        target.Selection=s.Original;
                        target.Body=Tests.Prefix+s.Original+Tests.Suffix;
                        Set(p,"session",s);
                        p.Panel(s,s.Result,"",false,false);
                        if(i==3)target.Selection="选区已修改";
                        var row=(Grid)p.panel.Part<StackPanel>("Choices").Children[i%3];
                        ((Button)row.Children[i==4?1:0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        for(int j=0;j<50 && s.Applying;j++)await Task.Delay(20);
                        Require(!s.Applying,"transaction unfinished");
                        if(i<3)
                        {
                            Require(target.Pastes==1 && target.Copies==1,"wrong copy/paste count");
                            Require(target.Body==Tests.Prefix+cases[i]+Tests.Suffix,"wrong choice or sentinel changed");
                            Require(MemoryClipboard.Peek(13)=="old value","clipboard not restored");
                            Console.WriteLine("PASS single click on choice "+(i+1)+" replaced only the selected segment");
                        }
                        else if(i==3)
                        {
                            Require(target.Pastes==0 && s.Invalid,"stale selection accepted");
                            Console.WriteLine("PASS selection change blocked replacement");
                        }
                        else
                        {
                            Require(target.Pastes==0 && MemoryClipboard.Peek(13)==cases[i%3],"copy trigger pasted");
                            Console.WriteLine("PASS copy trigger did not replace selection");
                        }
                    }
                }
                result=0;
            }
            catch(Exception e){Console.WriteLine(e);}
            finally{Application.Current.Shutdown();}
        }
    }
}
