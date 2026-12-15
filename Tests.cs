using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Runtime.InteropServices;

namespace RunSe
{
    internal static class Smoke
    {
        static void VerifyKeyboard(bool paste)
        {
            int key=paste?0x56:0x43;
            int[] expected={17,key,key,17};
            var input=Win.Sequence(paste);
            if(Marshal.SizeOf(typeof(Win.Input))!=40 || input.Length!=4)throw new Exception("INPUT size");
            var mem=Marshal.AllocHGlobal(40);
            try
            {
                for(int i=0;i<4;i++)
                {
                    Marshal.StructureToPtr(input[i],mem,false);
                    if(Marshal.ReadInt32(mem)!=1 || Marshal.ReadInt16(mem,8)!=expected[i] ||
                       Marshal.ReadInt32(mem,12)!=(i<2?0:2) || Marshal.ReadInt32(mem,16)!=0)
                        throw new Exception("KEYBDINPUT field layout or order");
                }
            }
            finally{Marshal.FreeHGlobal(mem);}
        }
        internal static void Snap(Window window,string filename)
        {
            var host=(FrameworkElement)window.Content;
            for(int i=0;i<3;i++){
                host.InvalidateMeasure();
                host.Measure(new Size(window.Width,Double.PositiveInfinity));
                host.Arrange(new Rect(0,0,window.Width,host.DesiredSize.Height));
                host.UpdateLayout();
            }
            double height=VisualTreeHelper.GetDescendantBounds(host).Bottom+host.Margin.Bottom;
            var bmp=new RenderTargetBitmap((int)Math.Ceiling(window.Width*1.25),
                (int)Math.Ceiling(Math.Max(height,host.ActualHeight+host.Margin.Bottom+host.Margin.Top)*1.25),120,120,PixelFormats.Pbgra32);
            bmp.Render(host);
            var png=new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bmp));
            using(var stream=File.Create(filename))png.Save(stream);
        }
        [STAThread]
        public static int Main()
        {
            try{
                VerifyKeyboard(false);
                VerifyKeyboard(true);
                Console.WriteLine("Native x64 Ctrl+C and Ctrl+V byte order passed");
                ApiTests.Run(); ApiTests.CheckProvider(Directory.GetCurrentDirectory());
                LinkTests.Run();
                var old=Preferences.FromLines(new[]{"natural","legacy","P"});
                var updated=Preferences.FromLines(new[]{"concise","example-chat","G","v1.1"});
                if(Preferences.Styles[new Preferences().Style]!="polite" || Preferences.Styles[old.Style]!="polite" ||
                   old.Key!=2 || Preferences.Styles[updated.Style]!="concise" ||
                   updated.Key!=1)
                   throw new Exception("Defaults or upgrade");
                Console.WriteLine("25 WeChat lifecycle steps and preference migration passed");
                Console.WriteLine("API response checks passed");
                var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
                Ui.Load();
                using(var p=new Assistant(true))
                {
                    Snap(p.main,"main.png");
                    if(p.main.Part<RadioButton>("Polite").IsChecked!=true)throw new Exception("Polite is not selected");
                    Session s=new Session {StyleName="礼貌委婉",Model="example-chat",Key="Ctrl + Alt + J",
                        Original="明天在联系",
                        Result="明天再联系",
                        Choices=new[]{"明天再联系","等明天再联系吧","咱们明天再聊"}};
                    p.Panel(s,s.Result,"",false,false);
                    Snap(p.panel,"preview.png");
                    var rows=p.panel.Part<StackPanel>("Choices");
                    if(rows.Children.Count!=3)throw new Exception("Missing options");
                    string selected=null,copied=null;
                    var list=new StackPanel();
                    CandidateList.Fill(list,s.Choices,false,true,line=>selected=line,line=>copied=line);
                    for(int i=0;i<3;i++)
                    {
                        selected=copied=null;
                        var grid=(Grid)list.Children[i];
                        ((Button)grid.Children[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        if(selected!=s.Choices[i] || copied!=null)throw new Exception("Candidate selection");
                        selected=null;
                        ((Button)grid.Children[1]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        if(copied!=s.Choices[i] || selected!=null)throw new Exception("Copy should not select");
                    }
                    p.main.Part<TextBox>("Draft").Text=s.Original;
                    p.ShowTrial(s.Choices,0.7);
                    Snap(p.main,"trial.png");
                    var trial=(Grid)p.main.Part<StackPanel>("TrialChoices").Children[1];
                    ((Button)trial.Children[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    if(p.main.Part<TextBox>("Draft").Text!=s.Choices[1])throw new Exception("Second option did not replace trial");
                    Console.WriteLine("Verified all three option click targets, separate copy, and actual trial replacement");
                    s.Original="我在等车";s.Result=s.Original;
                    s.Choices=new[]{s.Result};
                    p.Panel(s,s.Result,"本次未改动，可换个说法或切换语气。",false,false);
                    if(p.panel.Part<Border>("OriginalArea").IsVisible || p.panel.Part<Border>("OriginalArea").Visibility!=Visibility.Collapsed)
                        throw new Exception("Duplicated text");
                    Snap(p.panel,"unchanged.png");
                    s.Result=null;
                    p.Panel(s,"正在润色…","可以随时取消，原文会保留。",true,false);
                    Snap(p.panel,"loading.png");
                    var prompt=p.main.Part<Button>("Prompt");
                    prompt.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    if(p.main.Part<TextBox>("PromptText").Text!=ChatClient.ChoicesInstruction("polite"))throw new Exception("Prompt mismatch");
                    Snap(p.main,"prompt.png");
                    p.main.Part<RadioButton>("Natural").IsChecked=true;
                    if(p.main.Part<TextBox>("PromptText").Text!=ChatClient.ChoicesInstruction("natural"))throw new Exception("Prompt switch");
                    prompt.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    p.main.Part<ComboBox>("Keys").SelectedIndex=1;
                    if (p.main.Part<TextBlock>("KeyLetter").Text!="G")throw new Exception("key switching");
                    p.main.Part<ComboBox>("Keys").SelectedIndex=0;
                    p.main.Part<RadioButton>("SettingsTab").IsChecked=true; Snap(p.main,"settings.png");
                    p.main.Part<RadioButton>("ApiTab").IsChecked=true;
                    p.main.Part<TextBox>("Url").Text="https://api.example.com/v1";
                    p.main.Part<TextBox>("CustomModel").Text="example-chat";
                    Snap(p.main,"provider.png");
                    p.main.Part<PasswordBox>("Secret").Password="placeholder";
                    p.main.Part<TextBox>("Url").Text="https://different.example.com/v1";
                    if(p.main.Part<PasswordBox>("Secret").Password.Length!=0 || p.main.Part<TextBox>("Url").IsReadOnly)throw new Exception("Secret crossed provider boundary");
                }
                Console.WriteLine("Interface and settings checks passed");
                app.Shutdown();
                return 0;
            }catch(Exception ex){Console.WriteLine(ex);return 1;}
        }
    }
}
