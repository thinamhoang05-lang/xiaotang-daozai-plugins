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
 internal class SimulatedWindow {
    static Application app;
    static Window w;
    static StackPanel list;
    static StubCell cell;
    static IntPtr hwnd;
    static ChangeFilter filter=new ChangeFilter();
    static WechatReader bridge=new WechatReader();
    static async Task Read(string label,int expected,string phase){
       await Task.Delay(200);
       ChatSnapshot state=await Task.Run(()=>bridge.Scan("小满",new IntPtr[]{hwnd},true));
       int d=filter.Delta(state.Row);
       Console.WriteLine("{0}: {1}, delta {2}, background {3}",label,state.Phase,d,state.Hidden);
       if(state.Phase!=phase || d!=expected)throw new Exception(label+" incorrect");
    }
    [STAThread]static void Main(){
       app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
       list=new StackPanel();AutomationProperties.SetAutomationId(list,"session_list");
       list.Children.Add(new StubCell("小满家人群","小满家人群\n[13条]\n小满: tonight"));
       cell=new StubCell("小满","小满\n[2条]\nold\n16:00");list.Children.Add(cell);
       var container=new GroupBox{Content=list};AutomationProperties.SetAutomationId(container,"session_list");
       w=new Window{Title="PianAi — local synthetic fixture",Content=container,Width=320,Height=260,ShowInTaskbar=false,ShowActivated=false,WindowStyle=WindowStyle.None,Left=-6000,Top=-6000};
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
            AutomationProperties.SetAutomationId(container,"session_list");
            AutomationProperties.SetName(cell,"小满\nreply\n16:06");
            await Read("no unread",0,"ready");
            list.Children.Add(new StubCell("小满","小满\n[20条]\nother"));
            await Read("duplicate blocks",0,"duplicate");
            list.Children.RemoveAt(2);list.Children.RemoveAt(1);
            await Read("group only",0,"missing");
            Console.WriteLine("PASS UI Automation synthetic transitions.");app.Shutdown(0);
          } catch(Exception x){Console.WriteLine(x.GetType().Name+" "+x.Message);app.Shutdown(1);}
       };
       w.Show();Environment.ExitCode=app.Run();
    }
 }
}
