using System;
using System.Threading.Tasks;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Interop;
namespace PianAi {
 internal sealed class StubCell:ContentControl {
    internal StubCell(string id,string text){
       AutomationProperties.SetAutomationId(this,"session_item_"+id);
       AutomationProperties.SetName(this,text);
       Content="test";Height=48;
    }
    protected override AutomationPeer OnCreateAutomationPeer(){return new CellPeer(this);}
    sealed class CellPeer:FrameworkElementAutomationPeer{
       public CellPeer(StubCell c):base(c){}
       protected override string GetClassNameCore(){return "mmui::ChatSessionCell";}
       protected override AutomationControlType GetAutomationControlTypeCore(){return AutomationControlType.ListItem;}
    }
 }
 // Simulate Qt removing the subtree from enumeration on close, while
 // properties of a previously obtained element can still be queried.
 internal sealed class FixtureMain:Window {
    internal bool SuppressChildren;
    protected override AutomationPeer OnCreateAutomationPeer(){return new MainPeer(this);}
    sealed class MainPeer:WindowAutomationPeer {
       readonly FixtureMain window;
       internal MainPeer(FixtureMain w):base(w){window=w;}
       protected override string GetClassNameCore(){return "mmui::MainWindow";}
       protected override System.Collections.Generic.List<AutomationPeer> GetChildrenCore(){
          return window.SuppressChildren?null:base.GetChildrenCore();
       }
    }
    internal void CollapseTree(bool hidden){
       SuppressChildren=hidden;
       var peer=UIElementAutomationPeer.FromElement(this);
       if(peer!=null){peer.ResetChildrenCache();peer.InvalidatePeer();}
    }
 }
 internal class SimulatedWindow {
    static Application app;
    static FixtureMain w;
    static StackPanel list;
    static StubCell cell;
    static IntPtr hwnd;
    static ChangeFilter filter=new ChangeFilter();
    static WechatReader bridge=new WechatReader();
    static async Task Read(string label,int expected,string phase,bool linked=false){
       await Task.Delay(200);
       ChatSnapshot state=await Task.Run(()=>bridge.Scan("小满",new IntPtr[]{hwnd},true));
       int d=filter.Delta(state.Row);
       Console.WriteLine("{0}: {1}, delta {2}, background {3}, direct {4}, unlinked tray {5}",label,state.Phase,d,state.Hidden,state.Linked,state.TrayWindow!=IntPtr.Zero);
       if(state.Phase!=phase || d!=expected || state.Linked!=linked)throw new Exception(label+" incorrect");
       if(state.Phase=="ready" && state.InTray==w.IsVisible)throw new Exception(label+" hidden vs minimized");
       if(state.InTray && !state.Hidden)throw new Exception("tray state cannot represent a visible window");
    }
    [STAThread]static void Main(){
       app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
       list=new StackPanel();AutomationProperties.SetAutomationId(list,"session_list");
       list.Children.Add(new StubCell("小满家人群","小满家人群\n[13条]\n小满: tonight"));
       cell=new StubCell("小满","小满\n[2条]\nold\n16:00");list.Children.Add(cell);
       var container=new GroupBox{Content=list};AutomationProperties.SetAutomationId(container,"session_list");
       w=new FixtureMain{Title="PianAi — local synthetic fixture",Content=container,Width=320,Height=260,ShowInTaskbar=false,ShowActivated=false,WindowStyle=WindowStyle.None,Left=-6000,Top=-6000};
       w.Loaded+=async (o,e)=>{
          try{
            hwnd=new WindowInteropHelper(w).Handle;
            await Read("old baseline",0,"ready");
            AutomationProperties.SetName(cell,"小满\n[3条]\nHello\n16:03");
            await Read("one received",1,"ready");
            await Read("unchanged",0,"ready");
            w.WindowState=WindowState.Minimized;
            AutomationProperties.SetName(cell,"小满\n[4条]\ntext\n16:04");
            await Read("minimized",1,"ready");
            w.Hide();AutomationProperties.SetName(cell,"小满\n[6条]\nlast\n16:05");
            await Read("hidden",2,"ready");
            AutomationProperties.SetAutomationId(container,"tray_stub");
            AutomationProperties.SetAutomationId(list,"tray_stack");
            AutomationProperties.SetName(cell,"小满\n[7条] 隐藏后的变化\n16:05");
            await Read("hidden no list wrapper",1,"ready");
            w.Show();w.WindowState=WindowState.Normal;
            var elsewhere=await Task.Run(()=>bridge.Scan("别的名字",new[]{hwnd},true));
            if(elsewhere.EmptyWindow!=IntPtr.Zero || elsewhere.TrayWindow!=IntPtr.Zero)throw new Exception("populated tab is not empty");
            w.Hide();
            AutomationProperties.SetAutomationId(container,"session_list");
            AutomationProperties.SetName(cell,"小满\nreply\n16:06");
            await Read("no unread",0,"ready");
            list.Children.Add(new StubCell("小满","小满\n[20条]\nother"));
            await Read("duplicate blocks",0,"duplicate");
            list.Children.RemoveAt(2);list.Children.RemoveAt(1);
            await Read("group only",0,"missing");
            list.Children.Add(cell);
            w.Show();w.WindowState=WindowState.Normal;
            await Read("reattach visible list",0,"ready");
            w.CollapseTree(true);
            await Task.Delay(150);
            var between=await Task.Run(()=>bridge.Scan("小满",new IntPtr[]{hwnd},true));
            if(between.Row!=null || between.Anchored || between.Linked)throw new Exception("premature read while hiding");
            if(between.EmptyWindow!=hwnd || between.TrayWindow!=IntPtr.Zero)throw new Exception("empty visible main has no recovery");
            var emptyDuplicate=await Task.Run(()=>bridge.Scan("小满",new[]{hwnd,hwnd},true));
            if(emptyDuplicate.EmptyWindow!=IntPtr.Zero)throw new Exception("ambiguous empty window");
            w.CollapseTree(false);
            await Read("relink after empty window",0,"ready");
            w.CollapseTree(true);
            var transition=await Task.Run(()=>bridge.Scan("小满",new[]{hwnd},true));
            if(transition.Linked || transition.Row!=null)throw new Exception("transition cannot read");
            Console.WriteLine("visible empty main offers recovery only for a unique window");
            w.Hide();
            AutomationProperties.SetName(cell,"小满\n[2条]\nfirst in tray\n16:07");
            await Read("tray with no tree",2,"ready",true);
            await Read("same live value",0,"ready",true);
            AutomationProperties.SetName(cell,"小满\n[3条]\nsecond in tray\n16:08");
            await Read("second update in tray",1,"ready",true);
            bridge.PreviewAllowed=()=>true;
            AutomationProperties.SetName(cell,"小满\n[4条]\n16:09");
            await Read("badge only before body",1,"ready",true);
            AutomationProperties.SetName(cell," ");
            await Read("blank label during a verified redraw",0,"silent",true);
            AutomationProperties.SetName(cell,"小满\n[4条]\n16:09");
            AutomationProperties.SetItemStatus(cell,"消息预览：回家见");
            await Task.Delay(250);
            var extra=await Task.Run(()=>bridge.Scan("小满",new[]{hwnd},true));
            if(!extra.Linked || extra.Row==null || extra.Row.Brief!="回家见")throw new Exception("restore same row after redraw");
            bridge.PreviewAllowed=()=>false;
            var optOut=await Task.Run(()=>bridge.Scan("小满",new[]{hwnd},true));
            if(!optOut.Linked || optOut.Row==null || !MatchRules.Placeholder(optOut.Row.Brief))throw new Exception("alternate value read after opt out");
            AutomationProperties.SetItemStatus(cell,"");
            AutomationProperties.SetName(cell,"小满\n[4条] 新文字\n16:09");
            await Read("verified body update",0,"ready",true);
            var cold=await Task.Run(()=>new WechatReader().Scan("小满",new[]{hwnd},true));
            if(cold.Phase=="ready" || cold.Row!=null || cold.TrayWindow!=hwnd)throw new Exception("cold tray must not manufacture a row");
            Console.WriteLine("cold tray has no cached content");
            AutomationProperties.SetAutomationId(cell,"session_item_小满家人群");
            await Read("recycled element rejected",0,"unavailable");
            AutomationProperties.SetAutomationId(cell,"session_item_小满");
            await Read("discarded element stays invalid",0,"unavailable");
            w.CollapseTree(false);w.Show();await Read("new baseline",0,"ready");
            w.CollapseTree(true);w.Hide();
            var stale=await Task.Run(()=>bridge.Scan("小满",new[]{hwnd},true,()=>false));
            if(stale.Row!=null || stale.Linked)throw new Exception("revoked link leaked");
            await Read("revocation clears saved row",0,"unavailable");
            w.CollapseTree(false);w.Show();await Read("rebind original",0,"ready");
            w.CollapseTree(true);w.Hide();
            var other=await Task.Run(()=>bridge.Scan("小满2",new[]{hwnd},true));
            if(other.Row!=null || other.Linked)throw new Exception("wrong row");
            await Read("contact change drops saved row",0,"unavailable");
            w.CollapseTree(false);w.Show();await Read("reconnect",0,"ready");
            w.CollapseTree(true);w.Hide();
            var stopped=await Task.Run(()=>bridge.Scan("小满",new IntPtr[0],false));
            if(stopped.Row!=null || stopped.Phase!="waiting")throw new Exception("wrong client state");
            await Read("exit forgets link",0,"unavailable");
            await Task.Run(()=>bridge.Clear());
            Console.WriteLine("PASS UI Automation synthetic transitions.");app.Shutdown(0);
          } catch(Exception x){Console.WriteLine(x.GetType().Name+" "+x.Message);app.Shutdown(1);}
       };
       w.Show();Environment.ExitCode=app.Run();
    }
 }
}
