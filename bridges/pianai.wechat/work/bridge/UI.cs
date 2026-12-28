using System;
using System.IO;
using System.Text;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms=System.Windows.Forms;

namespace PianAi {
 internal sealed class SettingsUI {
    internal readonly Window Win;
    readonly Service service;
    readonly DispatcherTimer tick;
    readonly string pluginPath;
    DateTime hintExpiry=DateTime.MinValue;
    bool opening;
    internal bool Exiting;

    internal SettingsUI(Service owner,string folder){
       service=owner;pluginPath=Path.Combine(folder,"pianai.wechat","plugin.json");
       using(var xml=Assembly.GetExecutingAssembly().GetManifestResourceStream("Setup.xaml"))Win=(Window)XamlReader.Load(xml);
       var area=SystemParameters.WorkArea;
       Win.Height=Math.Min(Win.Height,area.Height-8);Win.Width=Math.Min(Win.Width,area.Width-8);
       var target=C<TextBox>("Target");
       target.TextChanged+=(s,e)=>Visible("Hint",target.Text.Length==0);
       target.GotKeyboardFocus+=(s,e)=>C<Border>("EditBorder").BorderBrush=Color("#BC9BF6");
       target.LostKeyboardFocus+=(s,e)=>C<Border>("EditBorder").BorderBrush=Color("#484653");
       target.KeyDown+=(s,e)=>{if(e.Key==Key.Return){Save();e.Handled=true;}};
       C<Grid>("Drag").MouseLeftButtonDown+=(s,e)=>{if(e.ButtonState==MouseButtonState.Pressed)try{Win.DragMove();}catch{}};
       Win.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape){Win.Hide();e.Handled=true;}};
       Win.Closing+=(s,e)=>{if(!Exiting){e.Cancel=true;Win.Hide();}};
       On("Min",()=>Win.WindowState=WindowState.Minimized);
       On("Hide",()=>Win.Hide());
       On("Island",()=>{
          string file=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","Daozai","daozai.exe");
          if(!File.Exists(file)){Tell("请从岛仔的托盘菜单打开设置。");return;}
          try{Process.Start(new ProcessStartInfo(file,"--settings"){UseShellExecute=false});}
          catch{Tell("请从岛仔的托盘菜单打开设置。");}
       });
       On("CopyPath",()=>{
          State s=service.GetState();
          if(s.Plugin=="grant"){Copy("http://127.0.0.1:39782/pianai/status","本机地址已复制。在偏爱详情中授权这个地址。");return;}
          if(s.Plugin=="enable"){C<Button>("Island").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));return;}
          if(!File.Exists(pluginPath)){Tell("找不到同目录的插件清单，请先完整解压安装包。");return;}
          Copy(pluginPath,"清单路径已复制。粘贴到岛仔「安装本地插件」的文件名框。");
       });
       On("CopyId",()=>Copy(Island.Id,"已复制 pianai.wechat。显示名称填「偏爱」。"));
       On("Save",Save);
       On("Test",Test);
       On("Pause",()=>{
          var p=service.GetSettings();
          bool ok=service.SetActive(!p.Active);
          Tell(ok?(p.Active?"已暂停。恢复时会跳过这段时间的旧消息。":"正在恢复提醒。"):"保存失败，请检查文件夹是否可写。");
       });
       On("Forget",()=>{
          if(MessageBox.Show(Win,"忘记选中的联系人并停止查收？微信聊天记录不受影响。","偏爱",MessageBoxButton.OKCancel,MessageBoxImage.Question,MessageBoxResult.Cancel)==MessageBoxResult.OK){
             if(service.Apply(new Preferences())){LoadFields();Tell("已清除本机选择。");}else Tell("未能清除，请检查目录权限。");
          }
       });
       On("RecoverTray",async ()=>{
          if(opening)return;
          opening=true;C<Button>("RecoverTray").IsEnabled=false;
          try{
             bool success=await Task.Run(()=>service.RecoverHidden());
             for(int i=0;success && i<16 && !service.GetState().ListReady;i++)await Task.Delay(160);
             var current=service.GetState();
             Update(current);
             if(current.Active && current.Host)Tell(current.Anchored?"已连接，微信可以点 × 收到托盘。":
                current.ListReady?"已匹配会话。":"双击微信托盘图标，确认指定会话出现在聊天列表中。");
          }finally{opening=false;C<Button>("RecoverTray").IsEnabled=true;}
       });
       On("Permit",async()=>{bool ok=await WindowsReader.Ask();Tell(ok?"Windows 已允许通知访问。":"请在 Windows 隐私设置中允许通知访问，或只使用会话列表。");});
       C<CheckBox>("Toast").Click+=(s,e)=>Update(service.GetState());
       C<CheckBox>("Preview").Click+=(s,e)=>Update(service.GetState());
       tick=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(800)};
       tick.Tick+=(s,e)=>{if(Win.IsVisible)Update(service.GetState());};
       Win.IsVisibleChanged+=(s,e)=>{if(Win.IsVisible){tick.Start();}else tick.Stop();};
       LoadFields();
    }
    T C<T>(string name)where T:FrameworkElement{return (T)Win.FindName(name);}
    void Visible(string name,bool yes){C<FrameworkElement>(name).Visibility=yes?Visibility.Visible:Visibility.Collapsed;}
    void Txt(string name,string s){C<TextBlock>(name).Text=s;}
    void On(string name,Action act){C<Button>(name).Click+=(s,e)=>act();}
    static Brush Color(string s){return (Brush)new BrushConverter().ConvertFromString(s);}
    void Copy(string text,string confirmation){try{Clipboard.SetText(text);Tell(confirmation);}catch{Tell("剪贴板被占用，请稍后重试。");}}
    void Tell(string msg){Txt("Feedback",msg);hintExpiry=DateTime.Now.AddSeconds(6);}
    void LoadFields(){
       var p=service.GetSettings();
       C<TextBox>("Target").Clear();
       Txt("Hint",p.Contact==""?"和电脑微信聊天列表里的名字完全一致":"已选 1 位联系人，输入新备注即可更换");
       C<CheckBox>("Preview").IsChecked=p.Preview;
       C<CheckBox>("Quick").IsChecked=p.Quick;
       C<CheckBox>("Toast").IsChecked=p.UseToast;
    }
    void Save(){
       var p=service.GetSettings();var previous=p.Copy();
       string who=C<TextBox>("Target").Text.Trim();if(who!="")p.Contact=who;
       if(!MatchRules.Valid(p.Contact)){Tell("请填写完整的微信备注名。");C<TextBox>("Target").Focus();return;}
       p.Active=true;p.Quick=C<CheckBox>("Quick").IsChecked==true;p.Preview=C<CheckBox>("Preview").IsChecked==true;p.UseToast=C<CheckBox>("Toast").IsChecked==true;
       if(previous.Active && previous.Quick==p.Quick && previous.Contact==p.Contact && previous.Preview==p.Preview && previous.UseToast==p.UseToast){LoadFields();Tell("设置已保存。");return;}
       if(!service.Apply(p)){Tell("无法保存，请把完整文件夹放在可写的本机目录。");return;}
       LoadFields();
       Update(service.GetState());
       Tell(service.GetState().Host?"已保存。连接后只提醒新消息，点 × 收到托盘。":"备注已在本机保存，请完成上方的岛仔连接步骤。");
    }
    internal async void Test(){
       if(opening)return;
       opening=true;C<Button>("Test").IsEnabled=false;
       try{
         bool success=await Task.Run(()=>service.Test());
         Tell(success?"请看收起的岛。测试文字会自动消失。":"请先连上岛仔并开启常驻显示。测试不会盖住当前来信。");
       }finally{opening=false;C<Button>("Test").IsEnabled=true;}
    }
    internal void Show(){
       if(Exiting)return;
       if(!Win.IsVisible){LoadFields();Win.Show();}
       if(Win.WindowState==WindowState.Minimized)Win.WindowState=WindowState.Normal;
       Win.Activate();Win.Topmost=true;Win.Topmost=false;
       Update(service.GetState());
    }
    internal void Update(State s){
       bool linked=s.Plugin=="ready";
       bool host=s.Host;
       bool source=host||s.SourceFound;
       bool alert=false;
       string title="只等一个人的消息",desc="新消息直接显示在岛上，平时不显示文字。";
       switch(s.Phase){
         case "paused":title="提醒已暂停";desc="恢复时从新消息开始，暂停期间的消息不会补发。";break;
         case "warm":title="正在连接微信";desc="正在检查会话列表，首次连接只记住当前未读数。";break;
         case "toast":title="系统通知已接通";desc="会话列表暂不可用，依靠微信发送给 Windows 的新通知。";break;
         case "system":title="尚未连上微信";desc="请打开微信的聊天列表，等待会话匹配。暂未收到可用的系统通知。";alert=true;break;
         case "unavailable":case "silent":title="等待连接会话";desc="打开微信主窗口并切回聊天列表，偏爱会自动重新连接。";alert=true;break;
         case "install":case "enable":case "grant":title="等你接入岛仔";desc="请完成下方第一步，再测试偏爱提醒。";alert=true;break;
         case "offline":case "host":title="等待岛仔授权";desc="在「消息提醒」里授权本机通知来源，偏爱将自动连接。";alert=true;break;
         case "waiting":title="等待微信登录";desc="启动电脑版微信并登录，偏爱会自动重试。";break;
         case "duplicate":title="找到多个同名会话";desc="已暂停本次匹配。请给联系人设置一个独有备注。";alert=true;break;
         case "disabled":title="通知总开关已关闭";desc="在岛仔设置里打开消息提醒总开关即可恢复。";alert=true;break;
         case "missing":title="还没找到这个会话";desc="核对备注，让该聊天出现在微信主窗口的最近列表。无需打开对话。";alert=true;break;
         case "ready":
            title=s.Recent?"有一条新消息":s.InTray?"托盘中 · 正在等来信":s.Hidden?"最小化中 · 正在等来信":"正在等来信";
            desc=s.InTray?"微信窗口已隐藏，仍在检查指定会话的新增未读。":s.Hidden?"微信仍在任务栏。想收进托盘，打开微信后点 ×。":
               s.Anchored?"已匹配 1 个会话。现在可以点微信的 ×。":"已匹配 1 个会话，正在检查未读变化。";break;
       }
       if(s.Active && s.TrayHidden && s.Host && s.Phase!="toast"){
          title="还没连上指定会话";alert=true;
          desc="打开微信聊天列表，等这里显示「正在等来信」后点 ×。";
       }
       if(s.Active && s.Host && s.DeliveryFailed && s.ListReady){
          title="暂时无法显示消息";alert=true;
          desc="请确认岛仔中偏爱已开启常驻显示，且只授权了一个偏爱数据源。";
       }
       if(s.Active && s.EmptyMain && s.Host){
          title="微信窗口未显示聊天列表";alert=true;
          desc="点下方按钮重新打开微信。等这里显示「正在等来信」后，就可以点 ×。";
       }
       Visible("RecoverTray",s.Active&&(s.TrayHidden||s.EmptyMain)&&s.Host);
       string trayHint=s.InTray?"偏爱不会把微信拉回任务栏。":
          s.Anchored?"点 × 后不拉回微信。自动标为已读的消息不会触发提醒。":
          s.ListReady?"已匹配会话，暂时无法保留托盘连接。":
          "先让指定会话出现在微信聊天列表中，连接后再点 ×。";
       Txt("TrayHint",s.Active?trayHint:"连接后，微信收进托盘时仍会检查指定会话的未读变化。");
       bool receipt=s.Active && s.Host && (s.DeliveryFailed||s.AcknowledgedMs>=0);
       Visible("Receipt",receipt);
       if(receipt){
          Txt("Receipt",s.DeliveryFailed?"暂时无法显示消息，请检查岛仔连接。":
              "岛仔上次读取提醒 · 从检测到读取用时 "+s.AcknowledgedMs+" 毫秒");
          C<TextBlock>("Receipt").Foreground=Color(s.DeliveryFailed?"#F6C780":"#8DE6BB");
       }
       Visible("PluginInfo",!linked);
       Visible("SourceInfo",!host);
       Txt("Headline",title);Txt("Caption",desc);
       C<System.Windows.Shapes.Ellipse>("Dot").Fill=Color(alert?"#F6C780":s.Phase=="ready"||s.Phase=="toast"?"#8DE6BB":"#C9ADFE");
       Txt("StepOne",linked?"✓   插件已连接":s.Plugin=="grant"?"1   授权插件数据源":s.Plugin=="enable"?"1   启用偏爱":"1   添加插件");
       Txt("PluginInfo",linked?"独立状态页与本机控制已启用。":s.Plugin=="grant"?"偏爱 → 授权数据源。保留预填地址，点「授权读取和本机动作」。":s.Plugin=="enable"?"打开「偏爱」开关，并在页面管理中启用状态详情。":"在「插件 → 已安装 → 开发者工具」选择「安装本地插件」，粘贴清单路径并启用。");
       Visible("CopyPath",!linked);
       C<Button>("CopyPath").Content=s.Plugin=="grant"?"复制地址":s.Plugin=="enable"?"打开岛仔":"复制路径";
       Txt("StepTwo",host?"✓   通知来源已连接":source?"2   核对连接":"2   授权本机通知");
       Txt("SourceInfo",host?"收起岛仔后，最新消息会显示在常驻位。":source?"已找到授权，请检查岛仔、提醒总开关和插件是否开启。":"在「消息提醒 → 本机通知来源」填入 ID，名称填「偏爱」，再点「授权来源」。");
       Visible("CopyId",!source);
       bool preview=C<CheckBox>("Preview").IsChecked==true;
       Txt("PreviewHint",!preview?"关闭后只提示来信，不显示姓名和内容。":!s.HostPreview?"还需在岛仔「消息提醒」开启「显示通知正文」。":
          s.NoSummary?"微信暂时只提供未读数，收到摘要后会补上正文。":"岛上只留最新一条，验证码等敏感内容会遮住。");
       bool toast=C<CheckBox>("Toast").IsChecked==true;
       Visible("Permit",toast&&!s.ToastAllowed);
       Txt("ToastHint",!toast?"仅留意指定会话的新增未读。":s.ToastSeen?"已收到过 Windows 提供的微信通知。":"仅取微信通知文字作为补充，其他应用的正文不读取。");
       Visible("Pause",s.Bound);Visible("Forget",s.Bound);
       C<Button>("Pause").Content=s.Active?"暂停":"恢复";
       C<Button>("Save").Content=s.Active?"保存设置":"保存并开启";
       Visible("Extra",s.ListReady&&s.Active);
       Txt("ExtraText",s.ListReady&&s.Active?"偏爱点 × 收进托盘，右键心形图标可退出。":"不保存聊天记录。点 × 收进托盘，右键心形图标可退出。");
       if(DateTime.Now>=hintExpiry){
          string msg=s.ReadError?"无法解密旧配置，请重新填写本机备注。":!s.Serving?"插件状态端口不可用，请退出多开的接入端。":s.Fullscreen&&s.AvoidBrowser?"看视频时请关「全屏时隐藏」和「常用浏览器」避让。":s.Fullscreen?"看全屏视频时，需在岛仔里关闭「全屏时隐藏」。":s.AvoidBrowser?"网页上只剩细线时，请关「常用浏览器」避让。":s.Active?"后台仅处理新消息，不会自动发送或回复。":"备注只保存到这台电脑，随时可以清除。";
          Txt("Feedback",msg);
          C<TextBlock>("Feedback").Foreground=Color(s.ReadError||!s.Serving||s.Fullscreen||s.AvoidBrowser?"#F2D19E":"#BEB9CD");
       }
    }
 }
 internal static class AppMain {
    static Service bridge;
    static QuickStrip quick;
    static Forms.NotifyIcon tray;
    static SettingsUI form;
    static Application app;
    static Mutex mutex;
    static EventWaitHandle activate;
    static IconHolder art;
    sealed class IconHolder:IDisposable{
      readonly Stream stream;internal System.Drawing.Icon Value;
      internal IconHolder(){stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Heart.ico");Value=new System.Drawing.Icon(stream,32,32);}
      public void Dispose(){Value.Dispose();stream.Dispose();}
    }
    static void Invoke(Action f){if(app!=null && !app.Dispatcher.HasShutdownStarted)app.Dispatcher.BeginInvoke(f);}
    static void Exit(){form.Exiting=true;app.Shutdown();}
    static void OnSession(object sender,SessionSwitchEventArgs e){
       if(e.Reason==SessionSwitchReason.SessionLock || e.Reason==SessionSwitchReason.RemoteDisconnect || e.Reason==SessionSwitchReason.ConsoleDisconnect){
          bridge.LockScreen(true);Invoke(()=>form.Win.Hide());
       }else if(e.Reason==SessionSwitchReason.SessionUnlock || e.Reason==SessionSwitchReason.RemoteConnect || e.Reason==SessionSwitchReason.ConsoleConnect)bridge.LockScreen(false);
    }
    static void Tray(){
       art=new IconHolder();tray=new Forms.NotifyIcon{Icon=art.Value,Text="偏爱 · 岛仔插件"};
       var menu=new Forms.ContextMenuStrip();
       menu.Items.Add("偏爱设置",null,(s,e)=>Invoke(form.Show));
       menu.Items.Add("测试显示",null,(s,e)=>Invoke(()=>{form.Show();form.Test();}));
       var toggle=menu.Items.Add("暂停提醒",null,(s,e)=>Invoke(()=>{var p=bridge.GetSettings();if(!bridge.SetActive(!p.Active))form.Show();}));
       menu.Opening+=(s,e)=>{var st=bridge.GetState();toggle.Enabled=st.Bound;toggle.Text=st.Active?"暂停提醒":"恢复提醒";};
       menu.Items.Add(new Forms.ToolStripSeparator());menu.Items.Add("退出接入端",null,(s,e)=>Invoke(Exit));
       tray.ContextMenuStrip=menu;tray.MouseClick+=(s,e)=>{if(e.Button==Forms.MouseButtons.Left)Invoke(form.Show);};
       tray.Visible=true;
    }
    // One-way health signals for the upgrader. Never expose a name or a
    // line in diagnostics. These events carry only connection state.
    static void ReportStartup(string[] args){
       if(args.Length!=3 || args[0]!="--background" || args[1]!="--verify" ||
          !System.Text.RegularExpressions.Regex.IsMatch(args[2],@"\A[a-f0-9]{32}\z"))return;
       string key=@"Local\PianAi.Line.Start."+args[2];
       Task.Run(()=>{
          try{
             using(var loaded=EventWaitHandle.OpenExisting(key))
             using(var linked=EventWaitHandle.OpenExisting(key+".match")){
                EventWaitHandle ready=null;
                try{
                   EventWaitHandle.TryOpenExisting(key+".quick",out ready);
                   for(int i=0;i<750;i++){
                      var s=bridge.GetState();
                      if(s.Serving && s.Host && s.Preview && s.HostPreview && s.Active && s.Bound){
                         if(ready!=null && bridge.GetSettings().Quick)ready.Set();
                         bool matched=s.ListReady || s.Phase=="toast";
                         if(matched)linked.Set();
                         if(bridge.PanelReads>0){loaded.Set();if(matched)return;}
                      }
                      Thread.Sleep(100);
                   }
                }finally{if(ready!=null)ready.Dispose();}
             }
          }catch(WaitHandleCannotBeOpenedException){}catch(UnauthorizedAccessException){}catch(ObjectDisposedException){}
       });
    }
    [STAThread] static void Main(string[] args){
       string dir=AppDomain.CurrentDomain.BaseDirectory;
       try{
          app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
#if RENDER
          var demo=new Service(Path.GetFullPath("tmp/no-profile"),Path.GetFullPath("tmp/no-config.bin"));
          form=new SettingsUI(demo,dir);
          RenderUI.Run(form);return;
#else
          bool first;
          mutex=new Mutex(true,@"Local\PianAi.Island.Reader.v1",out first);
          activate=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\PianAi.Island.Open.v1");
          if(!first){activate.Set();return;}
          bridge=new Service(Island.StandardHome,Path.Combine(dir,"pianai.user.bin"));
          form=new SettingsUI(bridge,dir);
          bridge.ShowSettings=()=>Invoke(form.Show);
          bridge.Changed=()=>Invoke(()=>form.Update(bridge.GetState()));
          Tray();
          form.Win.Icon=System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(art.Value.Handle,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
          var events=ThreadPool.RegisterWaitForSingleObject(activate,(s,t)=>Invoke(form.Show),null,-1,false);
          SystemEvents.SessionSwitch+=OnSession;
          bridge.Start();quick=new QuickStrip(bridge);ReportStartup(args);
          if(Array.IndexOf(args,"--background")<0)form.Show();
          app.Run();
          events.Unregister(null);
          SystemEvents.SessionSwitch-=OnSession;
#endif
       }catch(Exception e){
#if RENDER
          Console.WriteLine(e.ToString());Environment.ExitCode=1;
#else
          MessageBox.Show("偏爱暂时无法启动。请确认文件夹已完整解压，且当前账户可以写入。\n错误类型  "+e.GetType().Name,"偏爱");
#endif
       }finally{
          if(quick!=null)quick.Dispose();
          if(bridge!=null)bridge.Dispose();
          if(tray!=null){tray.Visible=false;tray.Dispose();}
          if(art!=null)art.Dispose();
          if(activate!=null)activate.Dispose();
          if(mutex!=null)mutex.Dispose();
       }
    }
 }
}
