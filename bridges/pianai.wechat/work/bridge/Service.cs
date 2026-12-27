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
    internal bool TrayHidden,SourceFound,Linked,Anchored,DeliveryFailed;
    internal long AcknowledgedMs=-1;
    internal object ForPanel(bool accepted) {
       // This must remain an allow-list: no name, text, access tokens or settings paths.
       return new {v=1,phase=Phase,active=Active,bound=Bound,host=Host,preview=Preview,hostPreview=HostPreview,fullscreen=Fullscreen,avoidBrowser=AvoidBrowser,recent=Recent,accepted=accepted};
    }
    internal State Copy(){return (State)MemberwiseClone();}
 }
 internal sealed class Service:IDisposable {
    readonly object gate=new object();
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
    IntPtr hiddenMain;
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
    internal State GetState(){lock(gate)return state.Copy();}
    internal void Start(){
       panelUp=panel.Start();
       var t=new Thread(Work);t.IsBackground=true;t.Name="PianAi dispatcher";t.SetApartmentState(ApartmentState.MTA);t.Start();
    }
    internal void LockScreen(bool value){
       lock(gate){locked=value;epoch++;state.Recent=state.TrayHidden=state.ListReady=state.Linked=state.Anchored=state.DeliveryFailed=false;state.AcknowledgedMs=-1;hiddenMain=IntPtr.Zero;}
       wake.Set();
    }
    void SetState(Preferences p){
       state.Bound=p.Contact!="";
       state.Active=state.Bound&&p.Active;
       state.Preview=p.Preview;state.UseToast=p.UseToast;
       state.Phase=!state.Bound?"first":!p.Active?"paused":"warm";
       state.Recent=state.ListReady=state.ToastSeen=state.TrayHidden=state.Linked=state.Anchored=state.DeliveryFailed=false;state.AcknowledgedMs=-1;hiddenMain=IntPtr.Zero;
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
    // authorize a read, a notification or an action. Read both grants afresh.
    bool Granted(string revision){
       return !locked && !stop && !String.IsNullOrEmpty(revision) && host.CredentialValid
           && HostPrefs.Status(directory)=="ready" && host.Generation(directory)==revision;
    }
    bool? Authorize(int ep,string revision,bool demo){
       lock(gate){
          if(locked||stop||epoch!=ep || (!settings.Active||settings.Contact=="") && !(demo && settings.Contact==""))return null;
          var p=HostPrefs.Read(directory);
          if(p.Plugin!="ready"||!p.Alerts||String.IsNullOrEmpty(revision)||!host.CredentialValid||host.Generation(directory)!=revision)return null;
          return settings.Preview && p.Preview;
       }
    }
    bool Deliver(Batch batch,string session,int ep,string revision,bool demo){
       return host.Push(batch,demo,session,gate,()=>Authorize(ep,revision,demo));
    }
    // Release retained COM objects after a pending poll returns. No COM call
    // can race Clear on the same reader, even if a stalled poll is replaced.
    static void Retire(WechatReader reader,Task pending){
       if(pending==null || pending.IsCompleted)reader.Clear();
       else pending.ContinueWith(t=>reader.Clear(),CancellationToken.None,
          TaskContinuationOptions.ExecuteSynchronously,TaskScheduler.Default);
    }
    internal bool RecoverHidden(){
       int ep;string revision;IntPtr handle;
       lock(gate){
          if(!state.Host||!state.Active||!state.TrayHidden)return false;
          ep=epoch;revision=host.Generation(directory);handle=hiddenMain;
       }
       bool ok=WechatReader.ShowForLink(handle,gate,()=>Authorize(ep,revision,false).HasValue);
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
       return Deliver(new Batch{Count=1,Brief="今晚月亮很好看。"},null,ep,revision,true);
    }
    object PanelCommand(string command){
       if(command=="status"){
          Interlocked.Increment(ref panelReads);
          lock(gate)return locked||stop?new State{Phase="paused"}.ForPanel(false):state.ForPanel(true);
       }
       int ep;string revision;bool ok=false;
       lock(gate){
          ep=epoch;revision=host.Generation(directory);
          if(!Granted(revision))return null;
       }
       if(!host.Call("status").Flag("ok"))return null;
       lock(gate){
          if(ep!=epoch||!Granted(revision))return null;
          switch(command){
            case "setup":if(ShowSettings!=null){ShowSettings();ok=true;}break;
            case "pause":ok=SetActive(false);break;
            case "resume":ok=SetActive(true);break;
            case "test":break;
            default:return null;
          }
       }
       if(command=="test")ok=Deliver(new Batch{Count=1,Brief="今晚月亮很好看。"},null,ep,revision,true);
       lock(gate)return Granted(revision)?state.ForPanel(ok):null;
    }
#if CHECKS
    internal Service(string dir,string local,Island test):this(dir,local){host=test;}
    internal object CheckPanel(string cmd){return PanelCommand(cmd);}
    internal bool CheckBatch(Batch batch){return Deliver(batch,"synthetic",epoch,host.Generation(directory),false);}
#endif
    public void Dispose(){lock(gate){stop=true;epoch++;state.Recent=false;}panel.Dispose();wake.Set();}
    void Work(){
       int seenEpoch=-1;
       var filter=new ChangeFilter();var merge=new Batcher();var toasts=new WindowsReader();
       Task<ChatSnapshot> job=null;Task<ToastRead> inbox=null;
       var reader=new WechatReader();
       Task<ChatSnapshot> stalled=null;
       IntPtr trayWindow=IntPtr.Zero;
       long nextWidget=0,nextInbox=0,nextHost=0,nextPoll=0,lastAlert=-999999,jobBegan=0,lastDelivery=-999999;
       string session="",phase="warm",revision="";bool toastSeen=false,access=false,hostOk=false,hostPreview=false;
       bool listReady=false,hidden=false,failed=false,hasBadge=false,linked=false,anchored=false;
       long acknowledged=-1;
       long unavailableSince=-1;
       IntPtr window=IntPtr.Zero;HostPrefs prefs=new HostPrefs();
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
             var ret=prefs.Plugin=="ready"&&!locked?host.Call("status"):null;
             bool connected=ret.Flag("ok")&&prefs.Alerts&&prefs.Plugin=="ready" && generation!="" && generation==host.Generation(directory);
             reset=reset||connected!=hostOk;
             hostOk=connected;hostPreview=hostOk&&ret.Flag("preview");
             nextHost=now+(enabled?3000:1800);
          }
          if(reset){
             seenEpoch=ep;revision=generation;filter.Reset();merge.Reset();toasts=new WindowsReader();
             phase="warm";session=Guid.NewGuid().ToString("N");window=IntPtr.Zero;
             toastSeen=listReady=hidden=failed=hasBadge=false;access=WindowsReader.Allowed();
             lastAlert=lastDelivery=-999999;nextWidget=nextPoll=nextInbox=0;unavailableSince=-1;
             trayWindow=IntPtr.Zero;linked=anchored=false;acknowledged=-1;
             Interlocked.Increment(ref widgetTicket);
             // Queries already in flight cannot dispatch, even on a fast pause/resume.
             Retire(reader,job);job=null;inbox=null;reader=new WechatReader();
          }
          if(hostOk && enabled){
             Func<bool> current=()=>Authorize(ep,generation,false).HasValue;
             if(job!=null && job.IsCompleted){
                var row=job.Status==TaskStatus.RanToCompletion?job.Result:new ChatSnapshot();
                job=null;
                phase=row.Phase;hidden=row.Hidden;listReady=phase=="ready";
                trayWindow=row.TrayWindow;
                linked=row.Linked;anchored=row.Anchored;
                bool previousBadge=hasBadge;
                hasBadge=listReady && row.Row!=null && row.Row.Count>0;
                if(previousBadge && listReady && !hasBadge)lastAlert=-999999;
                if(row.Handle!=IntPtr.Zero)window=row.Handle;
                if(phase=="duplicate"){merge.Reset();filter.Reset();window=IntPtr.Zero;lastAlert=lastDelivery=-999999;acknowledged=-1;toastSeen=false;failed=false;}
                else if(row.Row!=null){
                   unavailableSince=-1;
                   int count=filter.Delta(row.Row);
                   if(count>0)merge.Add("list",row.Row.Brief,count,now);
                } else {
                   // Avoid re-alerts after a long gap. Preserve a baseline for short Qt redraws.
                   if(phase=="missing"){
                      filter.Missing(DateTime.Now);
                   }else if(row.IsRunning){
                      // Bridge only short redraws. Do not replay changes after an extended outage.
                      if(unavailableSince<0)unavailableSince=now;
                      if(now-unavailableSince>30000)filter.Reset();
                   }
                   if(!row.IsRunning){window=IntPtr.Zero;filter.Reset();merge.Reset();lastAlert=lastDelivery=-999999;acknowledged=-1;toastSeen=false;failed=false;}
                }
             }
             if(stalled!=null && stalled.IsCompleted)stalled=null;
             if(job!=null && now-jobBegan>3200){
                phase="silent";listReady=linked=anchored=false;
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
                failed=!Deliver(batch,session,ep,generation,false);
                if(failed){
                   nextHost=0;
                   if(!current()){seenEpoch=-1;continue;}
                }else{
                   lastAlert=lastDelivery=watch.ElapsedMilliseconds;
                   acknowledged=lastDelivery-batch.Opened;
                }
             }
             if(now>=nextPoll && lastDelivery>=0 && !locked && ep==Volatile.Read(ref epoch)){
                host.Click(session,window,gate,current);nextPoll=now+1200;
             }
          }
          lock(gate){
             if(epoch==ep && !stop){
               state.Plugin=prefs.Plugin;state.Host=hostOk;state.HostPreview=hostPreview;state.Fullscreen=prefs.FullScreen;state.AvoidBrowser=prefs.AvoidBrowser;
               state.Serving=panelUp;state.SourceFound=host.HasCredential;state.ToastAllowed=access;state.ToastSeen=toastSeen;
               state.ListReady=listReady;state.Hidden=hidden;
               state.Linked=linked;state.Anchored=anchored;
               state.DeliveryFailed=failed;state.AcknowledgedMs=acknowledged;
               hiddenMain=enabled&&hostOk?trayWindow:IntPtr.Zero;
               state.TrayHidden=hiddenMain!=IntPtr.Zero;
               state.Recent=enabled&&hostOk&&lastAlert>=0&&(hasBadge||now-lastAlert<30000);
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
        }catch{lock(gate)state.Phase="silent";wake.WaitOne(1200);}
       }
       Retire(reader,job);
    }
 }
}
