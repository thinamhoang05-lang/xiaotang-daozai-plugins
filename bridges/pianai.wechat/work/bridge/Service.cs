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
       lock(gate){locked=value;epoch++;state.Recent=false;}
       wake.Set();
    }
    void SetState(Preferences p){
       state.Bound=p.Contact!="";
       state.Active=state.Bound&&p.Active;
       state.Preview=p.Preview;state.UseToast=p.UseToast;
       state.Phase=!state.Bound?"first":!p.Active?"paused":"warm";
       state.Recent=state.ListReady=state.ToastSeen=false;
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
       long nextWidget=0,nextInbox=0,nextHost=0,nextPoll=0,lastAlert=-999999,jobBegan=0,lastDelivery=-999999;
       string session="",phase="warm",revision="";bool toastSeen=false,access=false,hostOk=false,hostPreview=false;
       bool listReady=false,hidden=false,failed=false,hasBadge=false;int offlineSamples=0;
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
             failed=false;
             bool connected=ret.Flag("ok")&&prefs.Alerts&&prefs.Plugin=="ready" && generation!="" && generation==host.Generation(directory);
             reset=reset||connected!=hostOk;
             hostOk=connected;hostPreview=hostOk&&ret.Flag("preview");
             nextHost=now+(enabled?3000:1800);
          }
          if(reset){
             seenEpoch=ep;revision=generation;filter.Reset();merge.Reset();toasts=new WindowsReader();
             phase="warm";session=Guid.NewGuid().ToString("N");window=IntPtr.Zero;
             toastSeen=listReady=hidden=failed=hasBadge=false;access=WindowsReader.Allowed();
             lastAlert=lastDelivery=-999999;nextWidget=nextPoll=nextInbox=0;offlineSamples=0;
             // Queries already in flight cannot dispatch, even on a fast pause/resume.
             job=null;inbox=null;reader=new WechatReader();
          }
          if(hostOk && enabled){
             Func<bool> current=()=>Authorize(ep,generation,false).HasValue;
             if(job!=null && job.IsCompleted){
                var row=job.Status==TaskStatus.RanToCompletion?job.Result:new ChatSnapshot();
                job=null;
                phase=row.Phase;hidden=row.Hidden;listReady=phase=="ready";
                bool previousBadge=hasBadge;
                hasBadge=listReady && row.Row!=null && row.Row.Count>0;
                if(previousBadge && listReady && !hasBadge)lastAlert=-999999;
                if(row.Handle!=IntPtr.Zero)window=row.Handle;
                if(phase=="duplicate"){merge.Reset();filter.Reset();window=IntPtr.Zero;}
                else if(row.Row!=null){
                   offlineSamples=0;
                   int count=filter.Delta(row.Row);
                   if(count>0)merge.Add("list",row.Row.Brief,count,now);
                } else {
                   // Avoid re-alerts after a long gap. Preserve a baseline for short Qt redraws.
                   if(phase=="missing"){
                      filter.Missing(DateTime.Now);
                   }else if(++offlineSamples>10 || !row.IsRunning)filter.Reset();
                   if(!row.IsRunning)window=IntPtr.Zero;
                }
             }
             if(job!=null && now-jobBegan>3200){phase="silent"; listReady=false;}
             if(job==null && now>=nextWidget){
                var target=opt.Contact;var currentReader=reader;jobBegan=now;
                job=Task.Run(()=>{try{
                   if(!current())return new ChatSnapshot();
                   return scan==null?currentReader.Check(target,current):scan(currentReader,target);
                }catch{return new ChatSnapshot();}});
                nextWidget=now+(phase=="waiting"?3000:phase=="unavailable"?2000:1150);
             }
             if(inbox!=null && inbox.IsCompleted){
                if(inbox.Status==TaskStatus.RanToCompletion){
                   var item=inbox.Result;access=item.Access;toastSeen|=item.FoundWeChat;
                   if(phase!="duplicate" && phase!="waiting")foreach(var b in item.Fresh)merge.Add("toast",b,1,now);
                }
                inbox=null;
             }
             if(opt.UseToast && inbox==null && now>=nextInbox){
                string target=opt.Contact;var currentInbox=toasts;
                inbox=Task.Run(()=>{try{return currentInbox.Check(target,current);}catch{return new ToastRead();}});
                nextInbox=now+(access?1550:10000);
             }
             var batch=merge.Pop(now);
             if(batch!=null && phase!="duplicate"&&phase!="waiting"&&!locked&&!stop && ep==Volatile.Read(ref epoch)){
                failed=!Deliver(batch,session,ep,generation,false);
                if(failed){
                   nextHost=0;
                   if(!current()){seenEpoch=-1;continue;}
                }else lastAlert=lastDelivery=now;
             }
             if(now>=nextPoll && lastDelivery>=0 && !locked && ep==Volatile.Read(ref epoch)){
                host.Click(session,window,current);nextPoll=now+1200;
             }
          }
          lock(gate){
             if(epoch==ep && !stop){
               state.Plugin=prefs.Plugin;state.Host=hostOk;state.HostPreview=hostPreview;state.Fullscreen=prefs.FullScreen;state.AvoidBrowser=prefs.AvoidBrowser;
               state.Serving=panelUp;state.ToastAllowed=access;state.ToastSeen=toastSeen;
               state.ListReady=listReady;state.Hidden=hidden;
               state.Recent=enabled&&hostOk&&lastAlert>=0&&(hasBadge||now-lastAlert<30000);
               state.Phase=!state.Bound?"first":!enabled?"paused":prefs.Plugin!="ready"?prefs.Plugin:!prefs.Alerts?"disabled":
                 !host.HasCredential?"host":!hostOk?"offline":failed&&now<nextHost?"silent":
                 (phase=="missing"||phase=="unavailable"||phase=="silent") && opt.UseToast && access ?
                 (toastSeen?"toast":phase=="missing"?"missing":"system"):phase;
             }
          }
          wake.WaitOne((enabled&&hostOk)?180:1000);
        }catch{lock(gate)state.Phase="silent";wake.WaitOne(1200);}
       }
    }
 }
}
