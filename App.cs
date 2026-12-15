using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Forms=System.Windows.Forms;
using Drawing=System.Drawing;
[assembly: AssemblyTitle("轻润")]
[assembly: AssemblyDescription("QingRun · 微信文字润色")]
[assembly: AssemblyProduct("轻润")]
[assembly: AssemblyVersion("1.3.1.0")]

namespace RunSe
{
    internal static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            bool first;
            using(var instance=new Mutex(true,@"Local\QingRun.Wechat.v1",out first))
            using(var ping=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\QingRun.Open.v1"))
            {
                bool follower=Array.IndexOf(args,"--follow")>=0;
                bool quiet=follower || Array.IndexOf(args,"--tray")>=0;
                if(!first){if(!quiet)ping.Set();return;}
                if(follower && !Login.Enabled)return;
                if(Array.IndexOf(args,"--enable-follow")>=0 && !Login.Set(true))quiet=false;
                var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
                try
                {
                    Ui.Load();
                    using(var p=new Assistant())
                    {
                        app.DispatcherUnhandledException+=(o,e)=>{
                            e.Handled=true;
                            p.Recover();
                        };
                        var registration=ThreadPool.RegisterWaitForSingleObject(ping,(o,t)=>{
                            app.Dispatcher.BeginInvoke(new Action(p.ShowMain));
                        },null,Timeout.Infinite,false);
                        p.Start(quiet);
                        app.Run();
                        registration.Unregister(null);
                    }
                }
                catch(Exception)
                {
                    MessageBox.Show("启动失败。请检查当前账户是否可运行 .NET Framework 4.8，或重新打开程序。","轻润",MessageBoxButton.OK,MessageBoxImage.Warning);
                }
            }
        }
    }

    internal static class Ui
    {
        internal static Stream Resource(string name) {return Assembly.GetExecutingAssembly().GetManifestResourceStream(name);}
        static object Xaml(string name){using(Stream s=Resource(name)) return XamlReader.Load(s);}
        internal static void Load(){Application.Current.Resources=(ResourceDictionary)Xaml("Theme.xaml");}
        internal static Window Window(string name){return (Window)Xaml(name+".xaml");}
        internal static T Part<T>(this Window w,string name) where T:FrameworkElement
        {
            var elem=w.FindName(name) as T;
            if(elem==null)throw new ArgumentException("Unknown view element "+name);
            return elem;
        }
        internal static void Visible(this FrameworkElement el,bool show){el.Visibility=show?Visibility.Visible:Visibility.Collapsed;}
        internal static void Click(this Window w,string name,Action fn)
        {
            w.Part<Button>(name).Click+=delegate{fn();};
        }
        internal static string SafeMessage(Exception ex)
        {
            return ex is InvalidOperationException && ex.Message.Length<=80 && ex.Message.IndexOfAny(new[]{'<','{','\n','\\'})==-1
                ? ex.Message : "未完成操作，请稍后重试。";
        }
    }

    internal sealed class Preferences
    {
        internal static readonly string[] Styles={"polite","natural","concise"};
        internal static readonly string[] StyleNames={"礼貌委婉","自然聊天","简洁直接"};
        internal static readonly string[] Letters={"J","G","P","R"};
        internal static readonly string[] Keys={"Ctrl + Alt + J","Ctrl + Alt + G","Ctrl + Alt + P","Ctrl + Alt + R"};
        internal int Style,Key;
        internal string Hot{get{return Keys[Key];}}
        static string Location{get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"QingRun","options.txt");}}
        static int Find(string[] arr,string val){return Math.Max(0,Array.IndexOf(arr,val));}
        internal static Preferences FromLines(string[] a)
        {
            var p=new Preferences();
            if(a.Length>=3)
            {
                // Upgrade v1.0 once, retaining the shortcut.
                p.Style=a.Length==3 ? 0 : Find(Styles,a[0]);
                p.Key=Find(Letters,a[2]);
            }
            return p;
        }
        internal static Preferences Read()
        {
            var p=new Preferences();
            try
            {
                string[] a=File.ReadAllLines(Location);
                p=FromLines(a);
                if(a.Length==3)p.Save();
            }
            catch{}
            return p;
        }
        internal bool Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Location));
                File.WriteAllLines(Location,new[]{Styles[Style],"",Letters[Key],"v1.3.1"},Encoding.UTF8);
                return true;
            }
            catch{return false;}
        }
    }

    internal sealed class Session
    {
        internal Wechat Target;
        internal string Original, Result;
        internal string[] Choices;
        internal string Model, Style, StyleName, Key;
        internal bool Working, Applying, Invalid;
        internal CancellationTokenSource Stop=new CancellationTokenSource();
        internal Stopwatch Age=Stopwatch.StartNew();
    }

    internal static class CandidateList
    {
        static SolidColorBrush ColorBrush(string hex)
        {
            var brush=new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            return brush;
        }
        internal static void Fill(StackPanel list,string[] options,bool trial,bool enabled,
                                  Action<string> use,Action<string> copy)
        {
            list.Children.Clear();
            if(options==null)return;
            for(int i=0;i<options.Length;i++)
            {
                string chosen=options[i];
                bool first=i==0;
                var row=new Grid{Margin=new Thickness(0,trial?1:3,0,trial?1:3)};
                row.ColumnDefinitions.Add(new ColumnDefinition());
                row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(34)});
                var button=new Button{
                    Style=(Style)Application.Current.FindResource("Candidate"),
                    MinHeight=trial?40:48,Padding=new Thickness(9,trial?5:9,10,trial?5:9),
                    BorderBrush=Brushes.Transparent,
                    Background=ColorBrush(first?"#F3F2FF":"#FFFFFF"),
                    ToolTip=trial?"填入试写框":enabled?"替换微信中选中的文字":"选区已变化，请使用右侧的复制按钮",
                    IsEnabled=enabled,Tag=chosen};
                var grid=new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(29)});
                grid.ColumnDefinitions.Add(new ColumnDefinition());
                var badge=new Border{CornerRadius=new CornerRadius(6),Width=20,Height=20,
                    HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top,
                    Margin=new Thickness(0,2,0,0),Background=ColorBrush(first?"#655BE1":"#F0F1F6")};
                badge.Child=new TextBlock{Text=(i+1).ToString(),FontSize=12,FontWeight=FontWeights.DemiBold,
                    VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center,
                    Foreground=first?Brushes.White:ColorBrush("#676B80")};
                var label=new TextBlock{Text=chosen,TextWrapping=TextWrapping.Wrap,
                    FontSize=trial?14:15,LineHeight=24,Foreground=ColorBrush("#181B2C")};
                Grid.SetColumn(label,1);
                grid.Children.Add(badge);grid.Children.Add(label);
                button.Content=grid;
                button.Click+=delegate{if(button.IsEnabled)use(chosen);};
                var copyButton=new Button{Style=(Style)Application.Current.FindResource("Bare"),
                    FontFamily=new FontFamily("Segoe MDL2 Assets"),FontSize=14,Focusable=false,Content="\uE8C8",
                    HorizontalAlignment=HorizontalAlignment.Right,Width=30,Padding=new Thickness(0),
                    ToolTip="只复制第 "+(i+1)+" 条"};
                copyButton.Click+=delegate{copy(chosen);};
                Grid.SetColumn(copyButton,1);
                row.Children.Add(button);row.Children.Add(copyButton);
                list.Children.Add(row);
            }
        }
    }

    internal sealed partial class Assistant : IDisposable
    {
        internal readonly Window main=Ui.Window("Main"), panel=Ui.Window("Panel");
        readonly DispatcherTimer clock=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(140)};
        readonly DispatcherTimer followClock=new DispatcherTimer {Interval=TimeSpan.FromSeconds(2)};
        readonly WechatPresence presence=new WechatPresence();
        readonly LinkState link=new LinkState();
        bool follow,showPrompt,changingTone;
        readonly string[] toneIds={"Polite","Natural","Concise"};
        readonly Preferences pref;
        HwndSource sink;
        IntPtr hwnd;
        Exchange exchange;
        Forms.NotifyIcon tray;
        Forms.ContextMenuStrip menu;
        Drawing.Icon icon;
        Session session;
        bool changing,hot,esc,leaving,disposed,busyClipboard;
        int hotId=110;
        CancellationTokenSource sample;
        bool previewOnly;
        string shortcutWarning="";
        bool missingKey;
        const int EscapeId=90;
        internal Assistant(bool justPreview=false)
        {
            previewOnly=justPreview;
            pref=previewOnly?new Preferences():Preferences.Read();
            missingKey=!previewOnly && !ChatClient.HasKey;
            main.Icon=panel.Icon=(ImageSource)Application.Current.FindResource("Mark");
            main.Part<ComboBox>("Keys").ItemsSource=Preferences.Keys;
            follow=previewOnly || Login.Enabled;
            main.Part<CheckBox>("Follow").IsChecked=follow;
            main.Part<CheckBox>("Follow").Click+=delegate{
                bool requested=main.Part<CheckBox>("Follow").IsChecked==true;
                if(!previewOnly && !Login.Set(requested))
                {
                    main.Part<CheckBox>("Follow").IsChecked=follow;
                    Message("无法更改登录启动项，保留原设置。");
                    return;
                }
                follow=requested;
                if(!previewOnly) SyncLink();
                Refresh();
            };
            main.Click("Prompt",()=>{
                showPrompt=!showPrompt;
                main.Part<Border>("PromptArea").Visible(showPrompt);
                main.Part<Border>("Trial").Visible(!showPrompt);
                main.Part<Button>("Prompt").Content=showPrompt?"返回试写":"查看提示词";
                main.Part<TextBlock>("AreaTitle").Text="试写";
                main.Part<StackPanel>("ResultArea").Visible(!showPrompt && main.Part<StackPanel>("TrialChoices").Children.Count>0);
                main.Part<TextBlock>("Count").Visible(!showPrompt);
                UpdatePrompt();
                if(!previewOnly)Fit();
            });
            for(int i=0;i<3;i++)
            {
                int idx=i;
                var b=main.Part<RadioButton>(toneIds[i]);
                b.IsChecked=(i==pref.Style);
                b.Checked+=delegate {pref.Style=idx;SettingsChanged();};
                panel.Part<RadioButton>(toneIds[i]).Checked+=delegate{
                    Session s=session;
                    if(changingTone || s==null || s.Original==null || s.Applying || s.Working || s.Invalid)return;
                    s.Style=Preferences.Styles[idx];s.StyleName=Preferences.StyleNames[idx];s.Result=null;
                    Run(s,false);
                };
            }
            main.Part<ComboBox>("Keys").SelectionChanged+=delegate {
                int idx=main.Part<ComboBox>("Keys").SelectedIndex;
                if(changing || idx<0 || idx==pref.Key && hot)return;
                if(previewOnly || !link.Active || Register(idx))
                {
                    pref.Key=idx;
                    shortcutWarning="";
                    SettingsChanged();
                }
                else shortcutWarning="该快捷键已被占用，请换一个组合。";
                Refresh();
            };
            main.Part<Grid>("Handle").MouseLeftButtonDown+=(o,e)=>{if(e.ButtonState==System.Windows.Input.MouseButtonState.Pressed)main.DragMove();};
            main.Click("Hide",HideMain);main.Click("Tray",HideMain);
            main.Click("Min",()=>main.WindowState=WindowState.Minimized);
            main.Click("Quit",Exit);
            main.Closing+=(o,e)=>{if(!leaving){e.Cancel=true;HideMain();}};
            main.PreviewKeyDown+=(o,e)=>{if(e.Key==System.Windows.Input.Key.Escape && !main.Part<ComboBox>("Keys").IsDropDownOpen){e.Handled=true;HideMain();}};
            main.Click("Try",TestDraft);
            main.Click("Clear",()=>{Draft.Clear();Draft.Focus();});
            Draft.TextChanged+=delegate {ClearDraftResult();};
            ClearDraftResult();
            panel.Click("Dismiss",Cancel);
            panel.Click("Again",()=>{if(session!=null && !session.Working && !session.Applying && session.Original!=null)Run(session,false);});
            panel.SourceInitialized+=delegate{
                var h=new WindowInteropHelper(panel).Handle;
                Win.SetWindowLong(h,-20,Win.GetWindowLong(h,-20)|0x08000080);
                HwndSource.FromHwnd(h).AddHook(NoFocus);
            };
            panel.SizeChanged+=delegate {if(session!=null)Position();};
            clock.Tick+=delegate{
                Session s=session;
                if(s!=null && !s.Applying && (!s.Target.Valid || s.Age.Elapsed.TotalSeconds>65)) Cancel();
            };
            InitSettings();
            if(previewOnly){hot=true;Refresh();}
        }
        internal void Start(bool quiet)
        {
            hwnd=new WindowInteropHelper(main).EnsureHandle();
            sink=HwndSource.FromHwnd(hwnd);
            sink.AddHook(Receive);
            exchange=new Exchange(hwnd);
            using(Stream s=Ui.Resource("QingRun.ico"))icon=new Drawing.Icon(s,32,32);
            menu=new Forms.ContextMenuStrip{ShowImageMargin=false};
            menu.Items.Add("打开轻润",null,delegate{ShowMain();});
            menu.Items.Add("退出",null,delegate{Exit();});
            tray=new Forms.NotifyIcon{Icon=icon,ContextMenuStrip=menu,Visible=false};
            tray.MouseClick+=(o,e)=>{if(e.Button==Forms.MouseButtons.Left)ShowMain();};
            followClock.Tick+=delegate{SyncLink();};
            SyncLink();
            Refresh();
            if(!quiet || (link.Active && (missingKey || !hot || shortcutWarning.Length>0)))ShowMain();
        }
        void SyncLink()
        {
            if(leaving)return;
            if(follow)followClock.Start();
            else {followClock.Stop();presence.Dispose();}
            Observe(follow,follow && presence.Running());
        }
        internal void Observe(bool enabled,bool running)
        {
            if(!link.Tick(enabled,running))return;
            tray.Visible=link.Active;
            if(!link.Active)
            {
                Cancel();
                if(hot)Win.UnregisterHotKey(hwnd,hotId);
                hot=false;
                Refresh();
                return;
            }
            shortcutWarning="";
            int chosen=pref.Key;
            for(int k=0;k<Preferences.Keys.Length && !hot;k++)
            {
                int idx=(chosen+k)%Preferences.Keys.Length;
                if(Register(idx))pref.Key=idx;
            }
            if(pref.Key!=chosen)shortcutWarning="原快捷键已被占用，本次改用 "+pref.Hot+"。";
            Refresh();
        }
        bool Register(int index)
        {
            int id=hotId==110?111:110;
            if(!Win.RegisterHotKey(hwnd,id,0x4003,(uint)Preferences.Letters[index][0]))return false;
            if(hot)Win.UnregisterHotKey(hwnd,hotId);
            hotId=id;hot=true;
            return true;
        }
        internal void ShowMain()
        {
            if(leaving)return;
            Cancel();
            missingKey=!ChatClient.HasKey;
            if(missingKey)main.Part<RadioButton>("ApiTab").IsChecked=true;
            Refresh();
            if(!main.IsVisible)main.Show();
            main.WindowState=WindowState.Normal;
            main.Activate();
        }
        void HideMain()
        {
            ClearDraftResult();
            Draft.Clear();
            LoadProvider();
            main.Hide();
        }
        void SettingsChanged()
        {
            ClearDraftResult();
            Refresh();
            if(!previewOnly && !pref.Save())Message("本次设置已生效，但未能保存到本机。");
        }
        void UpdatePrompt()
        {
            if(showPrompt)main.Part<TextBox>("PromptText").Text=ChatClient.ChoicesInstruction(Preferences.Styles[pref.Style]);
        }
        void Refresh()
        {
            UpdatePrompt();
            UpdateSummary();
            changing=true;
            main.Part<ComboBox>("Keys").SelectedIndex=pref.Key;
            changing=false;
            bool waiting=follow && !previewOnly && !link.Active;
            main.Part<TextBlock>("HotLabel").Text=hot||waiting?"再次按下可选择第一句":"未启用";
            main.Part<TextBlock>("State").Text=missingKey?"请配置服务":waiting?"等待微信启动":hot?"快捷键已启用":"快捷键未启用";
            main.Part<TextBlock>("LinkInfo").Text=follow?"登录后等待微信，微信退出后释放快捷键":"手动启动，轻润将独立运行";
            main.Part<Button>("Tray").Content=waiting?"收起窗口":"收起到托盘";
            main.Part<System.Windows.Shapes.Ellipse>("Dot").Fill=waiting?Brushes.SlateGray:missingKey||!hot?Brushes.DarkOrange:Brushes.MediumSeaGreen;
            if(tray!=null)tray.Text=hot?"轻润  ·  微信选区  "+pref.Hot:"轻润  ·  快捷键未启用";
            if(missingKey)Message("请先在「模型服务」中填写接口地址、模型名称和密钥。");
            else if(!hot && !waiting)Message("未能注册快捷键，请关闭冲突的软件后重新选择组合。");
            else Message(shortcutWarning);
        }
        void Message(string text)
        {
            var msg=main.Part<TextBlock>("Msg");
            msg.Text=text;msg.Visible(!String.IsNullOrEmpty(text));
        }
        TextBox Draft {get{return main.Part<TextBox>("Draft");}}
        void ClearDraftResult()
        {
            if(sample!=null){sample.Cancel();sample=null;}
            main.Part<TextBlock>("Count").Text=Draft.Text.Length+" / 2000";
            main.Part<StackPanel>("TrialChoices").Children.Clear();
            main.Part<StackPanel>("ResultArea").Visible(false);
            main.Part<Button>("Try").Content="开始润色";
            main.Part<TextBlock>("Placeholder").Visible(Draft.Text.Length==0);
            if(!missingKey && hot)Message(shortcutWarning);
        }
        async void TestDraft()
        {
            if(sample!=null){ClearDraftResult();return;}
            if(missingKey){main.Part<RadioButton>("ApiTab").IsChecked=true;return;}
            if(String.IsNullOrWhiteSpace(Draft.Text)){Message("请先输入想润色的话。");Draft.Focus();return;}
            ClearDraftResult();
            var source=new CancellationTokenSource();
            sample=source;
            main.Part<Button>("Try").Content="取消润色";
            var watch=Stopwatch.StartNew();
            try
            {
                string draft=Draft.Text;
                var response=await ChatClient.ChoicesAsync(draft,Preferences.Styles[pref.Style],ActiveModel,source.Token);
                if(sample!=source)return;
                ShowTrial(response.Choices,watch.Elapsed.TotalSeconds);
                Fit();
            }
            catch(Exception ex){if(sample==source)Message(Ui.SafeMessage(ex));}
            finally
            {
                if(sample==source){sample=null;main.Part<Button>("Try").Content="再试一次";}
                source.Dispose();
            }
        }
        internal void ShowTrial(string[] choices,double seconds)
        {
                bool same=choices.Length==1 && Draft.Text==choices[0];
                CandidateList.Fill(main.Part<StackPanel>("TrialChoices"),choices,true,true,delegate(string value){
                    Draft.SelectAll();
                    Draft.SelectedText=value;
                    Draft.CaretIndex=value.Length;
                    Draft.Focus();
                },CopyDraft);
                main.Part<ScrollViewer>("TrialScroll").ScrollToTop();
                main.Part<TextBlock>("TestMeta").Text=(same?"本次未改动":"点选一句填入试写框")+"  ·  "+seconds.ToString("0.0")+" 秒";
                main.Part<StackPanel>("ResultArea").Visible(!showPrompt);
        }
        void Fit()
        {
            if(!main.IsVisible)return;
            main.UpdateLayout();
            var screen=Forms.Screen.FromHandle(hwnd).WorkingArea;
            var scale=sink.CompositionTarget.TransformToDevice.M22;
            if((main.Top+main.ActualHeight)*scale>screen.Bottom)
                main.Top=Math.Max(screen.Top/scale,screen.Bottom/scale-main.ActualHeight);
        }
        async void CopyDraft(string text)
        {
            try
            {
                if(!String.IsNullOrWhiteSpace(text)){await exchange.CopyResult(text);main.Part<TextBlock>("TestMeta").Text="已复制所选文字";}
            }
            catch{Message("暂时无法复制，请稍后重试。");}
        }
        static IntPtr NoFocus(IntPtr h,int msg,IntPtr w,IntPtr l,ref bool handled)
        {
            if(msg==0x21){handled=true;return new IntPtr(3);}
            return IntPtr.Zero;
        }
        IntPtr Receive(IntPtr h,int msg,IntPtr w,IntPtr l,ref bool handled)
        {
            if(msg==0x0312 && !leaving)
            {
                handled=true;
                if(w.ToInt32()==EscapeId)Cancel();
                else if(w.ToInt32()==hotId)Trigger();
            }
            return IntPtr.Zero;
        }
        void Trigger()
        {
            if(busyClipboard)return;
            if(session!=null)
            {
                if(session.Working || session.Applying)return;
                if(session.Target.Valid && session.Result!=null && !session.Invalid){Apply(session,session.Result);return;}
                Cancel();
            }
            var target=Wechat.Current();
            if(target==null)
            {
                if(main.IsActive)Message("请到微信中选中文字，或点「试试润色」处理上面的草稿。");
                else tray.ShowBalloonTip(1800,"轻润","请在微信输入框里选中文字后再按 "+pref.Hot+"。",Forms.ToolTipIcon.Info);
                return;
            }
            if(!ChatClient.HasKey){ShowMain();return;}
            var s=new Session{Target=target,Style=Preferences.Styles[pref.Style],StyleName=Preferences.StyleNames[pref.Style],Model=ActiveModel,Key=pref.Hot};
            session=s;
            Run(s,true);
        }
        async void Run(Session s,bool read)
        {
            bool alternate=!read && s.Result!=null;
            s.Working=true;s.Result=null;s.Choices=null;s.Age.Restart();
            try
            {
                if(read)
                {
                    busyClipboard=true;
                    try{s.Original=await exchange.ReadOrReplace(s.Target,null,null,s.Stop.Token);}
                    finally{busyClipboard=false;}
                }
                if(s!=session || !s.Target.Valid){if(session==s)Cancel();return;}
                Panel(s,"正在准备几种说法…","",true,false);
                var response=await ChatClient.ChoicesAsync(s.Original,s.Style,s.Model,s.Stop.Token,alternate);
                if(s!=session)return;
                if(!s.Target.Valid){Cancel();return;}
                s.Choices=response.Choices;
                s.Result=response.Choices[0];
                s.Age.Restart();
                Panel(s,s.Result,s.Original==s.Result?"本次未改动，可换个说法或切换语气。":"",false,false);
            }
            catch(Exception ex)
            {
                if(session==s)
                {
                    s.Invalid=s.Original==null;
                    Panel(s,Ui.SafeMessage(ex),s.Invalid?"重新选中后，按 "+s.Key+" 再试。":"原文未改动，可以重试。",false,true);
                }
            }
            finally{s.Working=false;}
        }
        async void Apply(Session s,string chosen)
        {
            if(s==null || s!=session || s.Working || s.Applying || s.Invalid || s.Choices==null || Array.IndexOf(s.Choices,chosen)<0 || busyClipboard)return;
            if(chosen==s.Original){Cancel();return;}
            s.Applying=true;
            busyClipboard=true;
            panel.Part<Grid>("Actions").IsEnabled=false;
            panel.Part<StackPanel>("Choices").IsEnabled=false;
            panel.Part<Border>("Modes").IsEnabled=false;
            panel.Part<TextBlock>("Hint").Text="正在核对选区并替换…";
            try
            {
                await exchange.ReadOrReplace(s.Target,s.Original,chosen,s.Stop.Token);
                if(s==session)Cancel();
            }
            catch(Exception ex)
            {
                if(s==session)
                {
                    s.Invalid=true;
                    Panel(s,s.Result,Ui.SafeMessage(ex)+" 可手动复制结果。",false,true);
                }
            }
            finally{busyClipboard=false;s.Applying=false;panel.Part<Grid>("Actions").IsEnabled=true;panel.Part<StackPanel>("Choices").IsEnabled=true;}
        }
        async void Copy(Session s,string chosen)
        {
            if(s==null || s!=session || s.Choices==null || Array.IndexOf(s.Choices,chosen)<0 || busyClipboard)return;
            try{await exchange.CopyResult(chosen);if(s==session)Cancel();}
            catch{if(s==session)panel.Part<TextBlock>("Hint").Text="剪贴板正忙，请稍后再试。";}
        }
        internal void Panel(Session s,string body,string note,bool waiting,bool error)
        {
            changingTone=true;
            for(int i=0;i<toneIds.Length;i++)
                panel.Part<RadioButton>(toneIds[i]).IsChecked=Preferences.StyleNames[i]==s.StyleName;
            changingTone=false;
            panel.Part<Border>("Modes").IsEnabled=!waiting && !s.Invalid;
            panel.Part<Border>("Modes").ToolTip="仅更改本次语气";
            panel.Part<Border>("OriginalArea").Visible(s.Original!=null && s.Result!=s.Original && !waiting);
            panel.Part<TextBlock>("Original").Text=(s.Original??"").Replace("\r","").Replace("\n","  ↵  ");
            panel.Part<ProgressBar>("Progress").Visible(waiting);
            bool list=s.Result!=null && s.Choices!=null && s.Result!=s.Original && !waiting;
            panel.Part<TextBlock>("Suggestion").Visible(!list);
            panel.Part<TextBlock>("Suggestion").Text=list?"":body;
            CandidateList.Fill(panel.Part<StackPanel>("Choices"),list?s.Choices:null,false,!s.Invalid,
                               value=>Apply(s,value), value=>Copy(s,value));
            panel.Part<ScrollViewer>("Scroller").ScrollToTop();
            panel.Part<TextBlock>("Note").Text=note;
            panel.Part<TextBlock>("Note").Visible(!String.IsNullOrWhiteSpace(note) && !waiting);
            panel.Part<TextBlock>("Note").Foreground=error?Brushes.Sienna:(Brush)Application.Current.FindResource("Sub");
            panel.Part<Grid>("Actions").Visible(!waiting && s.Original!=null);
            panel.Part<TextBlock>("Hint").Text=s.Invalid?"仅可复制，未继续替换":list?"点选一句替换  ·  "+s.Key+" 选第一句":"";
            panel.Part<Button>("Again").Content=error?"重试":"换一组";
            panel.Part<Button>("Again").Visible(!s.Invalid);
            if(previewOnly)return;
            if(!panel.IsVisible)
            {
                Position();
                panel.Show();
                esc=Win.RegisterHotKey(hwnd,EscapeId,0x4000,27);
                panel.Part<Button>("Dismiss").ToolTip=esc?"取消  Esc":"取消";
                clock.Start();
            }
            panel.UpdateLayout();
            Position();
        }
        void Position()
        {
            if(session==null || previewOnly)return;
            var target=session.Target;
            Win.Rect r;
            if(!Win.GetWindowRect(target.Handle,out r))return;
            var screen=Forms.Screen.FromHandle(target.Handle).WorkingArea;
            var m=sink.CompositionTarget.TransformToDevice;
            double height=panel.ActualHeight>0?panel.ActualHeight:240;
            double left=Math.Min(r.Right,screen.Right)/m.M11-panel.Width-6;
            double top=Math.Min(r.Bottom,screen.Bottom)/m.M22-150-height;
            panel.Left=Math.Max(screen.Left/m.M11-5,Math.Min(left,screen.Right/m.M11-panel.Width+5));
            panel.Top=Math.Max(screen.Top/m.M22-6,Math.Min(top,screen.Bottom/m.M22-height+5));
        }
        void Cancel()
        {
            var old=session;
            session=null;
            if(old!=null)old.Stop.Cancel();
            clock.Stop();
            if(esc){Win.UnregisterHotKey(hwnd,EscapeId);esc=false;}
            panel.Hide();
            panel.Part<TextBlock>("Original").Text="";
            panel.Part<TextBlock>("Suggestion").Text="";
            panel.Part<StackPanel>("Choices").Children.Clear();
        }
        internal void Recover()
        {
            Cancel();
            if(tray!=null)tray.ShowBalloonTip(2200,"轻润","操作意外中断，请检查原文后重试。",Forms.ToolTipIcon.Warning);
        }
        async void Exit()
        {
            if(leaving)return;
            leaving=true;
            Cancel();
            if(sample!=null)sample.Cancel();
            for(int i=0;i<120 && busyClipboard;i++)await Task.Delay(20);
            Dispose();
            Application.Current.Shutdown();
        }
        public void Dispose()
        {
            if(disposed)return;
            disposed=true;leaving=true;
            clock.Stop();
            followClock.Stop();
            presence.Dispose();
            if(esc)Win.UnregisterHotKey(hwnd,EscapeId);
            if(hot && !previewOnly)Win.UnregisterHotKey(hwnd,hotId);
            if(sink!=null)sink.RemoveHook(Receive);
            if(tray!=null){tray.Visible=false;tray.Dispose();}
            if(menu!=null)menu.Dispose();
            if(icon!=null)icon.Dispose();
        }
    }
}
