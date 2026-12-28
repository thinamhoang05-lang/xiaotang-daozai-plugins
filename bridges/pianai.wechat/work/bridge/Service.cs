using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Json=System.Collections.Generic.Dictionary<string,object>;
namespace PianAi {
 internal sealed class State {
    internal bool Active,Bound,Host,Preview,HostPreview,Fullscreen,AvoidBrowser,Recent,ToastAllowed,ToastSeen,UseToast,Hidden,ListReady,Serving,ReadError;
    internal string Phase="first",Plugin="install";
    internal bool TrayHidden,EmptyMain,SourceFound,Linked,Anchored,InTray,DeliveryFailed,NoSummary;
    internal long AcknowledgedMs=-1;
    internal Json ForPanel(bool accepted) {
       // This must remain an allow-list: no name, text, access tokens or settings paths.
       return new Json{{"v",1},{"phase",Phase},{"active",Active},{"bound",Bound},{"host",Host},{"preview",Preview},{"hostPreview",HostPreview},{"fullscreen",Fullscreen},{"avoidBrowser",AvoidBrowser},{"recent",Recent},{"accepted",accepted}};
    }
    internal State Copy(){return (State)MemberwiseClone();}
 }
 internal sealed partial class Service:IDisposable {
    readonly object gate=new object();
    readonly MessageLine latest=new MessageLine();
    void ClearLine(){
       lastLineRead=-1;latest.Clear();state.Recent=false;state.AcknowledgedMs=-1;state.DeliveryFailed=false;
    }
    readonly AutoResetEvent wake=new AutoResetEvent(false);
    readonly Island host;
    readonly string directory,config;
    readonly PanelServer panel;
    readonly Func<WechatReader,string,ChatSnapshot> scan;
    int panelReads;
    internal int PanelReads {get{return Volatile.Read(ref panelReads);}}
    readonly Stopwatch watch=Stopwatch.StartNew();
    Preferences settings;
    State state=new State();
    int epoch;
    volatile bool stop,locked;
    bool panelUp;
    IntPtr reconnectMain;
    int widgetTicket;
    public Action ShowSettings;
    public Action Changed;
    public Service(string dir,string configPath, Func<WechatReader,string,ChatSnapshot> readList=null) {
       scan=readList;
       directory=dir;config=configPath;host=new Island(dir,LocalPeer.Check);
       try{settings=Preferences.Load(config);}catch{state.ReadError=true;settings=new Preferences();}
       panel=new PanelServer(PanelCommand,LocalPeer.Check);
       SetState(settings);
    }
    internal Preferences GetSettings(){lock(gate)return settings.Copy();}
    internal State GetState(){
       lock(gate){
          var result=state.Copy();
          result.NoSummary=latest.Visible && !latest.Demo && state.Preview && state.HostPreview &&
             String.Equals(latest.Text,"新消息",StringComparison.Ordinal);
          return result;
       }
    }
    internal void Start(){
       panelUp=panel.Start();
       var t=new Thread(Work);t.IsBackground=true;t.Name="PianAi dispatcher";t.SetApartmentState(ApartmentState.MTA);t.Start();
    }
    internal void LockScreen(bool value){
       lock(gate){locked=value;epoch++;ClearLine();state.Recent=state.TrayHidden=state.EmptyMain=state.ListReady=state.Linked=state.Anchored=state.InTray=state.DeliveryFailed=false;state.AcknowledgedMs=-1;reconnectMain=IntPtr.Zero;}
       wake.Set();
    }
    void SetState(Preferences p){
       ClearLine();
       state.Bound=p.Contact!="";
       state.Active=state.Bound&&p.Active;
       state.Preview=p.Preview;state.UseToast=p.UseToast;
       state.Phase=!state.Bound?"first":!p.Active?"paused":"warm";
       state.Recent=state.ListReady=state.ToastSeen=state.TrayHidden=state.EmptyMain=state.Linked=state.Anchored=state.InTray=state.DeliveryFailed=false;state.AcknowledgedMs=-1;reconnectMain=IntPtr.Zero;
    }
    internal bool Apply(Preferences p){
       try{
          lock(gate){
             if(p.Contact==""){if(File.Exists(config))File.Delete(config);}
             else p.Save(config);
             settings=p.Copy();epoch++;SetState(settings);state.ReadError=false;
          }
          wake.Set();if(Changed!=null)Changed();return true;
       }catch{return false;}
    }
    internal bool SetActive(bool value){
       lock(gate){
          var s=settings.Copy();if(s.Contact=="")return false;s.Active=value;return Apply(s);
       }
    }
    // The revision only invalidates work. Never rely on matching metadata to
    // authorize a read, a preview or an action. Read both grants afresh.
    bool Granted(string revision){
       return !locked && !stop && !String.IsNullOrEmpty(revision) && host.CredentialValid
           && HostPrefs.Status(directory)=="ready" && host.Generation(directory)==revision;
    }
    bool? Authorize(int ep,string revision){
       lock(gate){
          if(locked||stop||epoch!=ep || !settings.Active||settings.Contact=="")return null;
          var p=HostPrefs.Read(directory);
          if(p.Plugin!="ready"||!p.Alerts||String.IsNullOrEmpty(revision)||!host.CredentialValid||host.Generation(directory)!=revision)return null;
          return settings.Preview && p.Preview;
       }
    }
    bool Publish(Batch batch,int ep,string revision,bool demo){
       var initial=Authorize(ep,revision);
       if(!initial.HasValue)return false;
       if(batch.Upgrade)lock(gate){if(!latest.Awaiting(batch.EventId,revision))return true;}
       var live=host.Status();
       lock(gate){
          bool? permit=Authorize(ep,revision);
          if(!permit.HasValue || !live.Flag("ok") || !HostPrefs.CanDisplay(directory))return false;
          bool show=initial.Value && permit.Value && live.Flag("preview");
          if(settings.Preview)state.HostPreview=show;
          if(batch.Upgrade){
             if(!latest.Awaiting(batch.EventId,revision))return true;
             if(!show){latest.ForgetText();return true;}
             if(latest.Supply(batch,revision)){
                // The island may have consumed the placeholder only.
                lastLineRead=-1;state.DeliveryFailed=false;
             }
             return true;
          }
          if(!latest.Replace(batch.Brief,show,revision,batch.Opened,demo,batch.EventId))return false;
          lastLineRead=-1;state.Recent=true;state.AcknowledgedMs=-1;state.DeliveryFailed=false;
          return true;
       }
    }
    // Only a status GET from the installed host may carry a line. All
    // controls, diagnostics and UI snapshots stay free of the message body.
    object Display(){
       Interlocked.Increment(ref panelReads);
       int ep;string revision;
       lock(gate){
          if(locked||stop)return new State{Phase="paused"}.ForPanel(false);
          PanelArrived();
          latest.Tick(watch.ElapsedMilliseconds);state.Recent=latest.Visible;
          if(!latest.Visible)return state.ForPanel(true);
          ep=epoch;revision=latest.Revision;
          var entered=Authorize(ep,revision);
          if(!entered.HasValue){ClearLine();return state.ForPanel(false);}
          if(!entered.Value)latest.ForgetText();
       }
       var live=host.Status();
       lock(gate){
          if(locked||stop||ep!=epoch)return new State{Phase="paused"}.ForPanel(false);
          latest.Tick(watch.ElapsedMilliseconds);
          var permit=Authorize(ep,revision);
          if(!permit.HasValue || !live.Flag("ok") || !HostPrefs.CanDisplay(directory)){
             ClearLine();return state.ForPanel(false);
          }
          if(!latest.Visible || latest.Revision!=revision || !state.Host || !state.Active || !state.Bound){
             var noText=state.ForPanel(false);noText["recent"]=false;return noText;
          }
          if(!permit.Value || !live.Flag("preview"))latest.ForgetText();
          state.Recent=true;
          var result=state.ForPanel(true);
          result["serial"]=latest.Serial;
          var prefs=HostPrefs.Read(directory);
          if(prefs.Plugin!="ready" || !prefs.Alerts || !Granted(revision)){
             ClearLine();return state.ForPanel(false);
          }
          result["hostPreview"]=live.Flag("preview")&&prefs.Preview;
          if(!result.Flag("hostPreview"))latest.ForgetText();
          if(latest.Demo)result["phase"]="ready";
          if(result.Str("phase")=="ready" || result.Str("phase")=="toast"){
             if(permit.Value && result.Flag("hostPreview") && latest.Text.Length>0)result["line"]=latest.Text;
             lastLineRead=watch.ElapsedMilliseconds;
             if(state.AcknowledgedMs<0)state.AcknowledgedMs=Math.Max(0,lastLineRead-latest.Opened);
          }else result["recent"]=false;
          return result;
       }
    }
    // Release retained COM objects after a pending poll returns. No COM call
    // can race Clear on the same reader, even if a stalled poll is replaced.
    static void Retire(WechatReader reader,Task pending){
       if(pending==null || pending.IsCompleted)reader.Clear();
       else pending.ContinueWith(t=>reader.Clear(),CancellationToken.None,
          TaskContinuationOptions.ExecuteSynchronously,TaskScheduler.Default);
    }
    internal bool RecoverHidden(){
       int ep;string revision;IntPtr handle;bool empty;
       lock(gate){
          if(!state.Host||!state.Active||!(state.TrayHidden||state.EmptyMain))return false;
          empty=state.EmptyMain;
          ep=epoch;revision=host.Generation(directory);handle=reconnectMain;
       }
       bool ok=WechatReader.ShowForLink(handle,gate,()=>{
          lock(gate)return reconnectMain==handle && state.EmptyMain==empty && Authorize(ep,revision).HasValue;
       },empty);
       if(ok)wake.Set();
       return ok;
    }
    // Keep the cycle quiet between scheduled checks. As soon as either reader
    // completes, wake the dispatcher instead of waiting out its old polling tick.
    void SignalOnCompletion(Task job){
       job.ContinueWith(completed=>wake.Set(),CancellationToken.None,
          TaskContinuationOptions.ExecuteSynchronously,TaskScheduler.Default);
    }
    internal bool Test(){
       int ep;string revision;
       lock(gate){ep=epoch;revision=host.Generation(directory);}
       return Publish(new Batch{Count=1,Brief="今晚月亮很好看。",Opened=watch.ElapsedMilliseconds},ep,revision,true);
    }
    object PanelCommand(string command){
       if(command=="status")return Display();
       int ep;string revision;bool ok=false;
       lock(gate){
          ep=epoch;revision=host.Generation(directory);
          if(!Granted(revision))return null;
       }
       if(!host.Status().Flag("ok"))return null;
       lock(gate){
          if(ep!=epoch||!Granted(revision))return null;
          switch(command){
            case "setup":if(ShowSettings!=null){ShowSettings();ok=true;}break;
            case "pause":ok=SetActive(false);break;
            case "resume":ok=SetActive(true);break;
            case "test":break;
            default:
              if(!command.StartsWith("dismiss:",StringComparison.Ordinal))return null;
              ok=latest.Dismiss(command.Substring(8));if(ok)ClearLine();break;
          }
       }
       if(command=="test")ok=Publish(new Batch{Count=1,Brief="今晚月亮很好看。",Opened=watch.ElapsedMilliseconds},ep,revision,true);
       lock(gate){
          if(!Granted(revision))return null;
          var result=state.ForPanel(ok);
          if(latest.Visible)result["serial"]=latest.Serial;
          return result;
       }
    }
#if CHECKS
    internal Service(string dir,string local,Island test):this(dir,local){host=test;}
    internal object CheckPanel(string cmd){return PanelCommand(cmd);}
    internal bool CheckBatch(Batch batch){
       lock(gate){state.Host=true;state.HostPreview=true;state.Serving=true;state.Phase="ready";}
       return Publish(batch,epoch,host.Generation(directory),false);
    }
#endif
    public void Dispose(){lock(gate){stop=true;epoch++;ClearLine();}panel.Dispose();wake.Set();}
    void Work(){
       int seenEpoch=-1;
       var filter=new ChangeFilter();var merge=new Batcher();var toasts=new WindowsReader();
       Task<ChatSnapshot> job=null;Task<ToastRead> inbox=null;
       var reader=new WechatReader();
       Task<ChatSnapshot> stalled=null;
       IntPtr trayWindow=IntPtr.Zero,emptyWindow=IntPtr.Zero;
       long nextWidget=0,nextInbox=0,nextHost=0,jobBegan=0;
       string phase="warm",revision="";bool toastSeen=false,access=false,hostOk=false,hostPreview=false;
       bool listReady=false,hidden=false,inTray=false,failed=false,hasBadge=false,linked=false,anchored=false;
       long unavailableSince=-1;
       HostPrefs prefs=new HostPrefs();
       while(!stop){
        try {
          int ep;Preferences opt;
          lock(gate){ep=epoch;opt=settings.Copy();}
          long now=watch.ElapsedMilliseconds;
          bool enabled=opt.Active&&opt.Contact.Length>0&&!locked;
          string generation=host.Generation(directory);
          bool reset=ep!=seenEpoch || generation!=revision;
          if(reset||now>=nextHost){
             prefs=HostPrefs.Read(directory);
             var ret=prefs.Plugin=="ready"&&!locked?host.Status():null;
             bool connected=ret.Flag("ok")&&prefs.Alerts&&prefs.Plugin=="ready" && generation!="" && generation==host.Generation(directory);
             reset=reset||connected!=hostOk;
             hostOk=connected;hostPreview=hostOk&&prefs.Preview&&ret.Flag("preview");
             lock(gate){
                if(epoch==ep){
                   state.HostPreview=hostPreview;
                   if(!hostPreview)latest.ForgetText();
                }
             }
             nextHost=now+(enabled?3000:1800);
          }
          if(reset){
             seenEpoch=ep;revision=generation;filter.Reset();merge.Reset();toasts=new WindowsReader();
             phase="warm";lock(gate){if(epoch==ep)ClearLine();}
             toastSeen=listReady=hidden=inTray=failed=hasBadge=false;access=WindowsReader.Allowed();
             nextWidget=nextInbox=0;unavailableSince=-1;
             trayWindow=emptyWindow=IntPtr.Zero;linked=anchored=false;
             Interlocked.Increment(ref widgetTicket);
             // Queries already in flight cannot dispatch, even on a fast pause/resume.
             Retire(reader,job);job=null;inbox=null;reader=new WechatReader();
          }
          if(hostOk && enabled){
             Func<bool> current=()=>Authorize(ep,generation).HasValue;
             if(job!=null && job.IsCompleted){
                var row=job.Status==TaskStatus.RanToCompletion?job.Result:new ChatSnapshot();
                job=null;
                phase=row.Phase;hidden=row.Hidden;listReady=phase=="ready";
                trayWindow=row.TrayWindow;emptyWindow=row.EmptyWindow;
                linked=row.Linked;anchored=row.Anchored;inTray=listReady && row.InTray;
                bool previousBadge=hasBadge;
                if(listReady && row.Row!=null){
                   hasBadge=row.Row.Count>0;
                   bool clearRead=previousBadge;
                   // A toast can precede a row change or the phone can mark a
                   // message read between polls. Confirm a stable zero count.
                   lock(gate){
                      if(epoch==ep && !hasBadge && latest.Visible && !latest.Demo && now-latest.Opened>=2200)clearRead=true;
                   }
                   if(clearRead && !hasBadge){
                      merge.CancelPending();
                      lock(gate){if(epoch==ep){latest.Read(prefs.Keep);state.Recent=latest.Visible;}}
                   }
                }
                if(phase=="duplicate"){
                   merge.Reset();filter.Reset();hasBadge=toastSeen=failed=false;
                   lock(gate){if(epoch==ep)ClearLine();}
                }
                else if(row.Row!=null){
                   unavailableSince=-1;
                   int count=filter.Delta(row.Row);
                   merge.Observe(row.Row,count,now);
                } else {
                   if(!(row.Linked && row.Anchored && phase=="silent"))merge.LoseRow();
                   // Avoid re-alerts after a long gap. Preserve a baseline for short Qt redraws.
                   if(phase=="missing"){
                      filter.Missing(DateTime.Now);
                   }else if(row.IsRunning){
                      // Bridge only short redraws. Do not replay changes after an extended outage.
                      if(unavailableSince<0)unavailableSince=now;
                      if(now-unavailableSince>30000)filter.Reset();
                   }
                   if(!row.IsRunning){
                      filter.Reset();merge.Reset();hasBadge=toastSeen=failed=false;
                      lock(gate){if(epoch==ep)ClearLine();}
                   }
                }
             }
             if(stalled!=null && stalled.IsCompleted)stalled=null;
             if(job!=null && now-jobBegan>3200){
                phase="silent";listReady=linked=anchored=inTray=false;trayWindow=emptyWindow=IntPtr.Zero;
                // One replacement at most. An abandoned UIA call cannot publish
                // a late result, or finish reading after a session was changed.
                if(stalled==null){
                   Interlocked.Increment(ref widgetTicket);
                   Retire(reader,job);stalled=job;job=null;reader=new WechatReader();nextWidget=now+180;
                }
             }
             if(job==null && now>=nextWidget){
                var target=opt.Contact;var currentReader=reader;jobBegan=now;
                int ticket=Interlocked.Increment(ref widgetTicket);
                Func<bool> active=()=>ticket==Volatile.Read(ref widgetTicket) && current();
                job=Task.Run(()=>{try{
                   if(!active())return new ChatSnapshot();
                   currentReader.PreviewAllowed=()=>active() && GetState().HostPreview && Authorize(ep,generation)==true;
                   return scan==null?currentReader.Check(target,active):scan(currentReader,target);
                }catch{return new ChatSnapshot();}});
                SignalOnCompletion(job);
                nextWidget=now+(phase=="waiting"?1800:trayWindow!=IntPtr.Zero?360:
                  phase=="unavailable"?390:phase=="missing"?365:260);
             }
             if(inbox!=null && inbox.IsCompleted){
                if(inbox.Status==TaskStatus.RanToCompletion){
                   var item=inbox.Result;access=item.Access;
                   toastSeen=access && phase!="waiting" && phase!="duplicate" && (toastSeen || item.Fresh.Count>0);
                   if(phase!="duplicate" && phase!="waiting")foreach(var b in item.Fresh)merge.Add("toast",b,1,now);
                }
                inbox=null;
             }
             if(opt.UseToast && inbox==null && now>=nextInbox){
                string target=opt.Contact;var currentInbox=toasts;
                inbox=Task.Run(()=>{try{return currentInbox.Check(target,current);}catch{return new ToastRead();}});
                SignalOnCompletion(inbox);
                nextInbox=now+(access?(listReady?950:550):10000);
             }
             var batch=merge.Pop(now);
             if(batch!=null && phase!="duplicate"&&phase!="waiting"&&!locked&&!stop && ep==Volatile.Read(ref epoch)){
                failed=!Publish(batch,ep,generation,false);
                if(failed){
                   nextHost=0;
                   if(!current()){seenEpoch=-1;continue;}
                }
             }
          }
          lock(gate){
             if(epoch==ep && !stop){
               state.Plugin=prefs.Plugin;state.Host=hostOk;state.Fullscreen=prefs.FullScreen;state.AvoidBrowser=prefs.AvoidBrowser;
               state.Serving=panelUp;state.SourceFound=host.HasCredential;state.ToastAllowed=access;state.ToastSeen=toastSeen;
               state.ListReady=listReady;state.Hidden=hidden;
               state.Linked=linked;state.Anchored=anchored;state.InTray=inTray;
               state.DeliveryFailed=failed;
               state.TrayHidden=enabled&&hostOk&&trayWindow!=IntPtr.Zero;
               state.EmptyMain=enabled&&hostOk&&emptyWindow!=IntPtr.Zero;
               reconnectMain=state.TrayHidden?trayWindow:state.EmptyMain?emptyWindow:IntPtr.Zero;
               latest.Tick(now);state.Recent=enabled&&hostOk&&latest.Visible;
               state.Phase=!state.Bound?"first":!enabled?"paused":prefs.Plugin!="ready"?prefs.Plugin:!prefs.Alerts?"disabled":
                 !host.HasCredential?"host":!hostOk?"offline":
                 state.TrayHidden?(toastSeen && access?"toast":"unavailable"):
                 (phase=="missing"||phase=="unavailable"||phase=="silent") && opt.UseToast && access ?
                 (toastSeen?"toast":phase=="missing"?"missing":"system"):phase;
             }
          }
          long due=nextHost;
          if(enabled&&hostOk){
             if(job==null)due=Math.Min(due,nextWidget);
             if(opt.UseToast&&inbox==null)due=Math.Min(due,nextInbox);
             due=Math.Min(due,merge.Due);
          }
          int maxWait=enabled&&hostOk?320:900;
          int wait=(int)Math.Max(1,Math.Min(maxWait,due-watch.ElapsedMilliseconds));
          wake.WaitOne(wait);
        }catch{lock(gate){ClearLine();state.Phase="silent";}wake.WaitOne(1200);}
       }
       Retire(reader,job);
    }
 }
}
