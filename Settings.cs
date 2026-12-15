using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RunSe
{
    internal sealed partial class Assistant
    {
        bool configuring;
        string ActiveModel {get{return previewOnly?"example-chat":Provider.Model;}}
        string SavedAddress {get{return previewOnly?"https://api.example.com/v1":Provider.BaseUrl;}}

        void InitSettings()
        {
            foreach(string tab in new[]{"Write","Settings","Api"})
            {
                string name=tab;
                main.Part<RadioButton>(name+"Tab").Checked+=delegate{SelectPage(name);};
            }
            main.Click("Recheck",DetectWechat);
            main.Click("SaveApi",SaveApi);
            main.Click("EditApi",delegate{
                main.Part<Border>("ServiceSummary").Visible(false);
                main.Part<StackPanel>("ServiceFields").Visible(true);
                ApiMessage("");
                if(!previewOnly && main.IsVisible)Fit();
            });
            main.Part<TextBox>("Url").TextChanged+=delegate{
                if(configuring)return;
                // Never carry a typed credential to another address.
                configuring=true;
                try
                {
                    main.Part<PasswordBox>("Secret").Clear();
                    main.Part<CheckBox>("ClearSecret").IsChecked=false;
                }
                finally {configuring=false;}
                ApiEdited();
            };
            main.Part<TextBox>("CustomModel").TextChanged+=delegate{ApiEdited();};
            main.Part<PasswordBox>("Secret").PasswordChanged+=delegate{ApiEdited();};
            main.Part<CheckBox>("ClearSecret").Click+=delegate{
                bool clear=main.Part<CheckBox>("ClearSecret").IsChecked==true;
                if(clear)main.Part<PasswordBox>("Secret").Clear();
                ApiEdited();
            };
            LoadProvider();
            if(missingKey)main.Part<RadioButton>("ApiTab").IsChecked=true;
            UpdateSummary();
        }

        void SelectPage(string name)
        {
            foreach(string page in new[]{"Write","Settings","Api"})
                main.Part<StackPanel>(page+"Page").Visible(page==name);
            if(name=="Settings")DetectWechat();
            if(name!="Api")LoadProvider();
            if(!previewOnly && main.IsVisible)Fit();
        }

        void DetectWechat()
        {
            bool running=previewOnly || presence.Running();
            main.Part<TextBlock>("WechatStatus").Text=running?"已识别微信电脑版":"尚未检测到微信";
            main.Part<TextBlock>("WechatInfo").Text=running?"无需绑定账号或选择安装目录。":"请打开微信电脑版，再点右侧重新检测。";
        }

        void LoadProvider()
        {
            bool hideDetails=!previewOnly && !missingKey && SavedAddress.Length>0;
            main.Part<Border>("ServiceSummary").Visible(hideDetails);
            main.Part<StackPanel>("ServiceFields").Visible(!hideDetails);
            configuring=true;
            try
            {
                main.Part<TextBox>("Url").Text=SavedAddress;
                main.Part<TextBox>("CustomModel").Text=ActiveModel;
                main.Part<PasswordBox>("Secret").Clear();
                main.Part<CheckBox>("ClearSecret").IsChecked=false;
            }
            finally {configuring=false;}
            ApiMessage("");
            KeyStatus();
        }

        void ApiEdited()
        {
            if(configuring)return;
            bool keyEdited=KeyStatus();
            bool dirty=keyEdited || main.Part<TextBox>("Url").Text!=SavedAddress ||
                main.Part<TextBox>("CustomModel").Text!=ActiveModel;
            ApiMessage(dirty?"更改尚未保存，切换页面会放弃本次修改。":"");
        }

        bool KeyStatus()
        {
            string address=SavedAddress;
            string input=main.Part<TextBox>("Url").Text.Trim();
            string normalized="";
            if(input.Length>0)
            {
                try {normalized=ProviderStore.Normalize(input);}
                catch(InvalidOperationException) {}
                catch(FormatException) {}
                catch(ArgumentException) {}
            }
            Uri uri;
            bool local=Uri.TryCreate(normalized,UriKind.Absolute,out uri) && uri.IsLoopback;
            bool changed=!String.IsNullOrEmpty(address) && input!=address && normalized!=address;
            bool saved=previewOnly || Provider.HasSavedKey;
            var clear=main.Part<CheckBox>("ClearSecret");
            var secret=main.Part<PasswordBox>("Secret");
            bool canClear=saved && !changed;
            clear.Visible(canClear);
            if(!canClear)clear.IsChecked=false;
            bool deleting=clear.IsChecked==true;
            secret.IsEnabled=!deleting;
            bool typed;
            using(var value=secret.SecurePassword)typed=value.Length>0;
            string status=deleting?"待清除":typed?"待保存":canClear?"已加密保存":local?"可留空":"";
            string info="密钥按当前 Windows 账户加密保存。本机回环服务可免密。";
            if(deleting)info="保存后会删除密钥，保留接口地址和模型名称。";
            else if(changed && saved)
                info=typed?"保存后将使用新地址和新密钥，原密钥会被删除。":
                    "更换地址后原密钥将被清除，请重新输入密钥。本机回环服务可留空。";
            else if(canClear)
                info=typed?"保存后将用新密钥覆盖原密钥。":"留空沿用已保存的密钥。重新输入并保存即可覆盖。";
            main.Part<TextBlock>("SecretStatus").Text=status;
            main.Part<TextBlock>("KeyHelp").Text=info;
            return deleting || typed;
        }

        void SaveApi()
        {
            if(previewOnly)return;
            var secret=main.Part<PasswordBox>("Secret");
            try
            {
                string model=main.Part<TextBox>("CustomModel").Text.Trim();
                string url=ProviderStore.Normalize(main.Part<TextBox>("Url").Text.Trim());
                bool clear=main.Part<CheckBox>("ClearSecret").IsChecked==true;
                if(model.Length==0)throw new InvalidOperationException("请填写服务商提供的模型名称。");
                Provider.Save(url,model,secret.Password,clear);
                missingKey=!ChatClient.HasKey;
                LoadProvider();
                ClearDraftResult();
                Refresh();
                ApiMessage(missingKey?(clear?"已清除密钥。重新填写后即可使用。":"已保存地址和模型，请补充密钥。"):
                    "配置已保存。可前往「润色」页试写一句，验证连接。",!missingKey);
            }
            catch(InvalidOperationException ex){ApiMessage(Ui.SafeMessage(ex));}
            catch{ApiMessage("保存失败，请检查接口设置。");}
            if(main.IsVisible)Fit();
        }
        void ApiMessage(string text,bool success=false)
        {
            var message=main.Part<TextBlock>("ApiFeedback");
            message.Text=text;
            message.Foreground=success?(Brush)Application.Current.FindResource("Accent"):Brushes.Sienna;
            message.Visible(!String.IsNullOrEmpty(text));
        }
        void UpdateSummary()
        {
            main.Part<TextBlock>("KeyLetter").Text=Preferences.Letters[pref.Key];
            string model=ActiveModel;
            main.Part<TextBlock>("ActiveModel").Text=String.IsNullOrEmpty(model)?"未配置模型":"自定义接口";
            main.Part<TextBlock>("Privacy").Text=missingKey?
                "请先在「模型服务」页配置接口。":"仅在触发时向所选服务提交文字，消息由你发送。";
        }
    }
}
