using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AccessApi;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace PianAi {
 internal sealed class ChatSnapshot {
    internal string Phase="unavailable";
    internal Reading Row;
    internal IntPtr Handle,TrayWindow,EmptyWindow;
    internal bool Hidden,InTray,Linked,Anchored;
    internal bool IsRunning;
 }
 internal sealed partial class WechatReader {
    IUIAutomation api;
    IntPtr matchedWindow;
    const int AutomationId=30011,ClassName=30012;
    const TreeScope Below=TreeScope.TreeScope_Descendants;
    internal delegate bool WindowCallback(IntPtr handle,IntPtr param);
    [DllImport("user32.dll")] static extern bool EnumThreadWindows(int tid,WindowCallback fn,IntPtr data);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd,StringBuilder buf,int max);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr hwnd,out int pid);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd,out Rect box);
    [StructLayout(LayoutKind.Sequential)]struct Rect {internal int Left,Top,Right,Bottom;}
    static IList<IntPtr> Windows(out bool running,IntPtr previous=default(IntPtr)) {
       var result = new List<IntPtr>();running=false;
       foreach(string name in new[]{"Weixin","WeChat"}){
          foreach(var p in Process.GetProcessesByName(name))using(p){
             try {
                if(p.SessionId!=OwnSession||!WechatIdentity.CheckWindowProcess(p))continue;
                running=true;
                foreach(ProcessThread thread in p.Threads)using(thread) {
                   EnumThreadWindows(thread.Id,delegate(IntPtr w,IntPtr param){
                      var b=new StringBuilder(150);GetClassName(w,b,b.Capacity);
                      string s=b.ToString();
                      if(!(s.StartsWith("Qt",StringComparison.Ordinal)&&s.EndsWith("QWindowIcon",StringComparison.Ordinal)) && s!="WeChatMainWndForPC" && s!="WeChatMainFrame")return true;
                      Rect r; if(!GetWindowRect(w,out r))return true;
                      if((r.Right-r.Left>=250 && r.Bottom-r.Top>=200)||IsIconic(w)||w==previous||!IsWindowVisible(w))result.Add(w);
                      return true;
                   },IntPtr.Zero);
                }
             }catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
          }
       }
       return result;
    }
    static readonly int OwnSession=Process.GetCurrentProcess().SessionId;
    static void Release(object v){if(v!=null&&Marshal.IsComObject(v))try{Marshal.ReleaseComObject(v);}catch{}}
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr window,uint kind);
    [DllImport("user32.dll")] static extern IntPtr GetLastActivePopup(IntPtr window);
    [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr window);
    [DllImport("user32.dll")] static extern bool IsHungAppWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr window);
    static bool CanRestore(IntPtr w){
       var popup=GetLastActivePopup(w);
       return IsWindowEnabled(w) && !IsHungAppWindow(w) &&
          (popup==IntPtr.Zero || popup==w || !IsWindowVisible(popup));
    }
    // A stale native restore can leave one drawing surface with no Qt controls.
    // Never treat an interactive tab, a child from a different process, or an
    // arbitrary empty pane as a candidate. This test reads no UI text.
    internal static bool RenderOnly(int kind,bool hasId,bool leaf,string nativeClass,bool own,bool fullSize){
       return kind==50033 && !hasId && leaf && own && fullSize && !String.IsNullOrEmpty(nativeClass) &&
          nativeClass.IndexOf("Render",StringComparison.Ordinal)>=0;
    }
    static bool EmptyTree(IUIAutomation automation,IUIAutomationElement root,IntPtr w){
       IUIAutomationCondition title=null,content=null,any=null;
       IUIAutomationElementArray direct=null;
       IUIAutomationElement child=null,nested=null;
       try{
          title=automation.CreatePropertyCondition(30003,50037);
          content=automation.CreateNotCondition(title);
          direct=root.FindAll(TreeScope.TreeScope_Children,content);
          if(direct==null || direct.Length==0)return true;
          if(direct.Length!=1)return false;
          child=direct.GetElement(0);
          if(child==null || child.CurrentControlType!=50033)return false;
          var pane=child.CurrentNativeWindowHandle;
          if(pane==IntPtr.Zero || pane==w || GetAncestor(pane,1)!=w || !IsWindowVisible(pane))return false;
          int pid,other;
          if(GetWindowThreadProcessId(w,out pid)==0 || GetWindowThreadProcessId(pane,out other)==0 ||
             pid!=other || root.CurrentProcessId!=pid || child.CurrentProcessId!=pid)return false;
          Rect top,inner;
          if(!GetWindowRect(w,out top) || !GetWindowRect(pane,out inner))return false;
          var cls=new StringBuilder(160);
          if(GetClassName(pane,cls,cls.Capacity)==0)return false;
          any=automation.CreateTrueCondition();
          nested=child.FindFirst(TreeScope.TreeScope_Children,any);
          return RenderOnly(child.CurrentControlType,!String.IsNullOrEmpty(child.CurrentAutomationId),
            nested==null,cls.ToString(),GetAncestor(pane,2)==w && child.CurrentIsOffscreen==0,
            top.Right>top.Left && top.Bottom>top.Top &&
            (inner.Right-inner.Left)>.75*(top.Right-top.Left) && (inner.Bottom-inner.Top)>.75*(top.Bottom-top.Top));
       }finally{Release(nested);Release(any);Release(child);Release(direct);Release(content);Release(title);}
    }
    // No desktop name scan. Every lookup starts at a WeChat top-level handle; the
    // session row is resolved using the exact accessibility ID, never by OCR or scrolling.
    internal ChatSnapshot Check(string who,Func<bool> active=null) {
       bool running;
       var windows=Windows(out running,matchedWindow);
       var snap=Scan(who,windows,running,active);
       if(!running||!windows.Contains(matchedWindow)||snap.Phase=="duplicate")matchedWindow=IntPtr.Zero;
       if(snap.Phase=="ready")matchedWindow=snap.Handle;
       return snap;
    }
    internal ChatSnapshot Scan(string who,IList<IntPtr> windows,bool running,Func<bool> active=null) {
       var snap=new ChatSnapshot{Phase=running?"unavailable":"waiting",IsRunning=running};
       if(!running||!MatchRules.Valid(who)){DropLink();return snap;}
       if(api==null)api=new CUIAutomation();
       IUIAutomationCondition listById=null,cellById=null,cellByType=null,filter=null;
       int found=0,mainCount=0;
       IntPtr hiddenRoot=IntPtr.Zero,emptyRoot=IntPtr.Zero;
       bool canLink=false,hasList=false,uncertain=false;
       try {
          listById=api.CreatePropertyCondition(AutomationId,"session_list");
          cellById=api.CreatePropertyCondition(AutomationId,"session_item_"+who);
          cellByType=api.CreatePropertyCondition(ClassName,"mmui::ChatSessionCell");
          filter=api.CreateAndCondition(cellById,cellByType);
          foreach(var w in windows){
             IUIAutomationElement root=null,list=null,cell=null;IUIAutomationElementArray cells=null;
             try {
               root=api.ElementFromHandle(w);
               if(root==null)continue;
               bool visible=IsWindowVisible(w);
               bool main=root.CurrentClassName=="mmui::MainWindow";
               if(main){
                  mainCount++;
                  if(!visible || IsIconic(w))hiddenRoot=w;
               }
               list=root.FindFirst(Below,listById);
               bool hidden=!visible||IsIconic(w);
               // Some minimized Qt trees drop the list wrapper but still expose the exact cell.
               // Keep the same class, complete ID and name checks. Never substitute a cached value.
               if(list==null && !main)continue;
               if(list!=null)hasList=true;
               if(list!=null&&found==0 && snap.Phase!="silent")snap.Phase="missing";
               cells=(list??root).FindAll(Below,filter);
               if(cells==null||cells.Length==0){
                  if(main && !hidden && list==null && CanRestore(w) && EmptyTree(api,root,w))emptyRoot=w;
                  continue;
               }
               found+=cells.Length;
               if(found>1){DropLink();snap.Phase="duplicate";snap.Row=null;snap.Handle=IntPtr.Zero;return snap;}
               cell=cells.GetElement(0);
               string check=cell.CurrentAutomationId;
               if(check!="session_item_"+who || cell.CurrentClassName!="mmui::ChatSessionCell" ||
                  cell.CurrentProcessId!=root.CurrentProcessId || (active!=null && !active()))continue;
               string label=cell.CurrentName, help=cell.CurrentHelpText;
               // Recheck if the list moved while it was being read.
               if(cell.CurrentAutomationId!=check || cell.CurrentClassName!="mmui::ChatSessionCell" ||
                  cell.CurrentProcessId!=root.CurrentProcessId || (active!=null && !active()))continue;
               var reading=ReadCell(cell,root.CurrentProcessId,who,check,label,help,active);
               if(reading==null){snap.Phase="silent";continue;}
               snap.Phase="ready";snap.Row=reading;snap.Handle=w;snap.Hidden=hidden;snap.InTray=!visible;
               if(main && list!=null){
                  Link(w,root,ref cell);canLink=cell==null;
               }
             }catch(COMException){uncertain=true;}catch(InvalidComObjectException){uncertain=true;}finally{
               Release(cell);Release(cells);Release(list);Release(root);
             }
          }
       }finally{ Release(filter);Release(cellByType);Release(cellById);Release(listById); }
       if(active!=null && !active()){
          DropLink();return new ChatSnapshot{IsRunning=running};
       }
       if(mainCount>1 || !windows.Contains(linkedWindow))DropLink();
       else if(!canLink){
          // Qt can remove the children just before Windows marks the owner
          // hidden. During this transition retain the handle briefly, without
          // reading it while the window is still visible.
          bool absent=!hasList && found==0 && snap.Row==null;
          if(!uncertain && mainCount==1 && absent && hiddenRoot==linkedWindow){
             if(TryLinked(hiddenRoot,who,active,snap))return snap;
             DropLink();
          }else if(!absent || !LinkGrace())DropLink();
       }
       snap.Anchored=canLink && linkedCell!=null;
       if(mainCount==1 && hiddenRoot!=IntPtr.Zero && !hasList && snap.Row==null && snap.Phase!="duplicate"){
          snap.TrayWindow=hiddenRoot;snap.Hidden=true;
       }else if(!uncertain && mainCount==1 && emptyRoot!=IntPtr.Zero && !hasList && found==0 && snap.Row==null){
          snap.EmptyWindow=emptyRoot;
       }
       return snap;
    }
    // Only an explicit click in the local settings can request a visible
    // window. Ask the verified client itself to show its main window. A
    // successful request alone says nothing about whether the row is readable.
    internal static bool ShowForLink(IntPtr expected,object gate,Func<bool> allowed,bool empty=false){
       if(expected==IntPtr.Zero || gate==null || allowed==null || !allowed())return false;
       IUIAutomation check=null;
       IUIAutomationElement main=null;
       IUIAutomationWindowPattern pattern=null;
       try{
          bool running;var list=Windows(out running,expected);
          if(!running||!list.Contains(expected))return false;
          check=new CUIAutomation();
          int pid;
          if(GetWindowThreadProcessId(expected,out pid)==0 || pid<=0)return false;
          foreach(var h in list){
             IUIAutomationElement root=null;
             try{
                root=check.ElementFromHandle(h);
                if(root!=null && root.CurrentClassName=="mmui::MainWindow"){
                   if(h!=expected || main!=null || root.CurrentProcessId!=pid)return false;
                   main=root;root=null;
                }
             }finally{Release(root);}
          }
          if(main==null || !CanRestore(expected) || (empty && (IsZoomed(expected) || !EmptyTree(check,main,expected))))return false;
          pattern=main.GetCurrentPattern(10009) as IUIAutomationWindowPattern;
          if(pattern==null)return false;
          using(var process=Process.GetProcessById(pid)){
             if(process.SessionId!=OwnSession || !WechatIdentity.CheckWindowProcess(process))return false;
             lock(gate){
                int current;
                if(!allowed() || process.HasExited || GetWindowThreadProcessId(expected,out current)==0 ||
                   current!=pid || !CanRestore(expected) || (IsWindowVisible(expected) && !IsIconic(expected))!=empty)return false;
                pattern.SetWindowVisualState(WindowVisualState.WindowVisualState_Normal);
             }
          }
          return true;
       }catch{return false;}
       finally{Release(pattern);Release(main);Release(check);}
    }
    // Only called for an authenticated island click on the current session.
    internal static bool Open(IntPtr handle,object gate,Func<bool> allowed) {
       if(gate==null || allowed==null || !allowed())return false;
       try{
          bool running;var windows=Windows(out running,handle);
          if(!running || windows.Count==0)return false;
          if(handle==IntPtr.Zero && windows.Count==1)handle=windows[0];
          if(handle==IntPtr.Zero || !windows.Contains(handle))return false;
          int pid;
          if(GetWindowThreadProcessId(handle,out pid)==0 || pid<=0)return false;
          using(var p=Process.GetProcessById(pid)){
             if(p.SessionId!=OwnSession || !WechatIdentity.CheckWindowProcess(p))return false;
             if(IsIconic(handle)||!IsWindowVisible(handle)){
                if(!ShowForLink(handle,gate,allowed))return false;
                for(int i=0;i<12 && (IsIconic(handle)||!IsWindowVisible(handle));i++)Thread.Sleep(40);
             }
             lock(gate){
                int current;
                if(!allowed() || p.HasExited || GetWindowThreadProcessId(handle,out current)==0 ||
                   pid!=current || IsIconic(handle) || !IsWindowVisible(handle))return false;
                SetForegroundWindow(handle);
             }
          }
          Thread.Sleep(65);
          return GetForegroundWindow()==handle;
       }catch{return false;}
    }
 }
 internal sealed class ToastRead {
    internal bool Access,FoundWeChat;
    internal readonly List<string> Fresh = new List<string>();
 }
 internal sealed class WindowsReader {
    HashSet<string> known;
    DateTimeOffset since=DateTimeOffset.UtcNow;
    internal static bool Allowed(){
       try{return UserNotificationListener.Current.GetAccessStatus()==UserNotificationListenerAccessStatus.Allowed;}catch{return false;}
    }
    internal static async Task<bool> Ask(){
       try{var operation=UserNotificationListener.Current.RequestAccessAsync();
          for(int i=0;i<300 && operation.Status==Windows.Foundation.AsyncStatus.Started;i++)await Task.Delay(110);
          return operation.Status==Windows.Foundation.AsyncStatus.Completed && operation.GetResults()==UserNotificationListenerAccessStatus.Allowed;}catch{return false;}
    }
    // Lazy field access is part of the contract. Reject an unrelated notification
    // before asking the WinRT visual for even the first text element.
    internal static bool Consume(ToastRead result,string who,string brand,string appId,Func<string,bool> verify,
       Func<bool> stillActive,Func<IEnumerable<string>> readText) {
       if(!MatchRules.IsWechat(brand)||String.IsNullOrEmpty(appId)||!stillActive())return false;
       try {
          if(!verify(appId)||!stillActive())return false;
          result.FoundWeChat=true;
          string brief;
          if(!MatchRules.Toast(who,brand,readText(),out brief)||!stillActive())return false;
          result.Fresh.Add(brief);return true;
       }catch{return false;}
    }
    internal ToastRead Check(string who,Func<bool> stillActive) {
       var result=new ToastRead();
       if(!MatchRules.Valid(who)||!stillActive()||!Allowed()){known=null;return result;}
       try{
          var listener=UserNotificationListener.Current;
          var get=listener.GetNotificationsAsync(NotificationKinds.Toast);
          for(int i=0;i<85 && get.Status==Windows.Foundation.AsyncStatus.Started;i++)Thread.Sleep(20);
          if(get.Status!=Windows.Foundation.AsyncStatus.Completed){known=null;return result;}
          result.Access=true;
          var batch=new HashSet<string>(StringComparer.Ordinal);
          foreach(var n in get.GetResults().OrderBy(x=>x.CreationTime)){
             try {
                string id=n.Id.ToString()+"-"+n.CreationTime.UtcTicks;
                if(!batch.Add(id)||known==null||known.Contains(id)||n.CreationTime<since||n.CreationTime<DateTimeOffset.UtcNow.AddSeconds(-20))continue;
                var info=n.AppInfo;
                if(info==null)continue;
                Consume(result,who,info.DisplayInfo.DisplayName,info.AppUserModelId,WechatIdentity.IsVerified,stillActive,()=>{
                   var binding=n.Notification.Visual.GetBinding(KnownNotificationBindings.ToastGeneric);
                   return binding==null?null:binding.GetTextElements().Select(x=>x.Text).Take(13);
                });
             }catch(COMException){}catch(InvalidOperationException){}
          }
          known=batch;
       }catch{known=null;result.Access=false;}
       return result;
    }
 }
}
