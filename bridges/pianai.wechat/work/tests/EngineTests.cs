using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Json=System.Collections.Generic.Dictionary<string,object>;
namespace PianAi {
 internal class CheckAll {
    static int tested;
    static void Check(bool ok,string label){
       if(!ok)throw new Exception("FAIL: "+label);
       tested++;
    }
    static Reading Sample(string label){return MatchRules.Row("青禾","session_item_青禾",label,"");}
    static System.Collections.Generic.IEnumerable<string> OtherParty(){
       yield return "另一个联系人";throw new Exception("unrelated body read");
    }
    static void Rules(){
       Check(!MatchRules.Valid("  ")&&!MatchRules.Valid("小\n林")&&!MatchRules.Valid("\u202E例"),"invalid name");
       Check(MatchRules.Valid("青禾 💫"),"realistic name");
       Check(Sample("已置顶\n青禾\n[1条]\n在吗\n20:31").Count==1,"single");
       Check(Sample("青禾\r\n[3条] 刚到家\r\n22:00").Brief=="刚到家","prefix");
       Check(Sample("消息免打扰\n青禾\n今天吃什么\n2条未读消息\n晚上 8:10").Count==2,"trailing");
       Check(Sample("青禾\n[99+条]\n[图片]\n9:40").Brief=="[图片]","media");
       Check(Sample("青禾\n20:10\n[2条]\n小雨").Stamp=="20:10","time");
       Check(Sample("[2条]\n青禾\n今天 20:11\n晚安").Count==2,"badge first");
       Check(Sample("青禾2条新消息已置顶\n🌷").Count==2,"joined title");
       Check(Sample("青禾\n[1] 今晚看电影吗").Count==1,"short tag");
       Check(Sample("青禾\n[7]\n原地等我").Count==7,"separate short tag");
       Check(Sample("青禾\n1条新消息\n周末好").Count==1,"new message mark");
       Check(Sample("青禾\n24小时\n21:10").Count==0,"not count");
       Check(Sample("青禾\n[草稿] 你好\n20:00").Brief=="","draft");
       Check(Sample("青禾家人群\n[1条]\n青禾: 小猫") ==null,"group");
       Check(MatchRules.Row("青禾","session_item_青禾2","青禾\n[1条]\n嗨","")==null,"exact id");
       Check(MatchRules.Row("青禾","session_item_青禾","青禾\n早安","2条未读").Count==2,"help");
       string t;
       Check(MatchRules.Toast("青禾","微信",new[]{"微信","青禾","今晚要一起吃饭吗"},out t)&&t=="今晚要一起吃饭吗","three part");
       Check(MatchRules.Toast("青禾","WeChat",new[]{"青禾","在吗"},out t),"two part");
       Check(!MatchRules.Toast("青禾","微信",new[]{"青禾工作群","青禾: 在吗"},out t),"group ignored");
       Check(!MatchRules.Toast("青禾","微信",new[]{"阿绿","青禾","001"},out t),"sender in body");
       Check(!MatchRules.Toast("青禾","微信",OtherParty(),out t),"skip unrelated body");
       Check(!MatchRules.Toast("青禾","微信",new[]{"青禾"}.Concat(Enumerable.Repeat("过长",12)),out t),"long notification");
       Check(!MatchRules.Toast("青禾","企业微信",new[]{"青禾","001"},out t),"bad app");
       Check(!MatchRules.Toast("青禾","微信",new[]{"微信","你收到一条消息"},out t),"anonymous");
       Check(!MatchRules.Toast("青禾","微信",new[]{"青禾♥","test"},out t),"substring");
       Check(!MatchRules.Summarize("您的验证码为 123456").Contains("123456"),"sensitive");
       Check(!MatchRules.Summarize("11112222").Contains("11112222"),"numeric");
       Check(MatchRules.PlainBody("[地址](https://invalid)").IndexOf("://",StringComparison.Ordinal)<0,"markdown inert");
       var f=new ChangeFilter();
       Check(f.Delta(Sample("青禾\n[3条]\n旧内容"))==0,"no backlog");
       Check(f.Delta(Sample("青禾\n[3条]\n旧内容"))==0,"same");
       Check(f.Delta(Sample("青禾\n[4条]\n旧内容"))==1,"repeated body");
       Check(f.Delta(Sample("青禾\n[7条]\n嗨"))==3,"count leaps");
       Check(f.Delta(Sample("青禾\n已读"))==0,"read");
       Check(f.Delta(Sample("青禾\n我发的"))==0,"outgoing");
       Check(f.Delta(Sample("青禾\n[1条]\n对方发的"))==1,"incoming");
       f.Reset();Check(f.Delta(Sample("青禾\n[2条]\n重连"))==0,"resume");
       Check(f.Delta(Sample("青禾\n[1条]\n变少"))==0,"counter reset");
       var now=new DateTime(2026,12,27,20,15,30);
       f.Reset(); f.Missing(now.AddSeconds(-8));Check(f.Delta(Sample("青禾\n[4条]\n旧\n19:52"),now)==0,"old unseen");
       f.Reset(); f.Missing(now.AddSeconds(-8));Check(f.Delta(Sample("青禾\n[1条]\n新\n20:15"),now)==1,"enters list");
       f.Reset(); Check(f.Delta(Sample("青禾\n[1条]\n已有\n20:15"),now)==0,"startup quiet");
       var queue=new Batcher();
       queue.Add("list","晚安",1,0);
       Check(queue.Due==0 && queue.Pop(0).Count==1,"first message flushes immediately");
       queue.Add("toast","晚安",1,300);
       Check(queue.Pop(300)==null,"late secondary source suppressed");
       queue.Add("list","又一条",1,310);
       queue.Add("list","下一条",1,345);
       Check(queue.Pop(370)==null && queue.Pop(480).Count==2,"tail coalesces without delaying first");
       queue.Reset();queue.Add("toast","先到",1,510);queue.Add("list","先到",1,510);
       Check(queue.Pop(510).Count==1,"same turn counted once");queue.Reset();
       queue.Add("list","晚安",1,1000);queue.Add("list","晚安",1,1100);queue.Add("list","明天见",1,1300);
       var a=queue.Pop(2000);Check(a.Count==3 && a.Brief=="明天见","batch");
       queue.Add("list","重复",1,3000);queue.Reset();Check(queue.Pop(4000)==null,"pause drops");
       queue.Add("list","失效",1,5000);Check(queue.Pop(15000)==null,"never replay stale");
       queue.Reset();
       queue.Add("list","第一条",1,4200);Check(queue.Pop(4200)!=null,"first message after reset");
       for(int j=1;j<=10;j++)queue.Add("list","连发",1,4200+50*j);
       Check(queue.Due<=4790 && queue.Pop(4790).Count==10,"bounded trailing burst");
       queue.Add("list","单条",1,7000);Check(queue.Pop(7000).Count==1,"fresh burst no delay");
       Check(!WechatReader.ShowForLink(IntPtr.Zero,new object(),()=>true),"no window action without a verified target");
       Check(!WechatReader.ShowForLink(new IntPtr(1),new object(),()=>false),"no window action after revocation");
       Check(!WechatReader.Open(new IntPtr(1),new object(),()=>false),"blocked island click after revocation");
       Check(!WechatReader.Open(IntPtr.Zero,null,()=>true),"no open without a guard");
       var first=new State{Linked=true,Anchored=true,AcknowledgedMs=310,DeliveryFailed=false,Phase="ready"};
       var projected=Codec.Parse(Codec.Pack(first.ForPanel(true)));
       Check(projected.Count==11 && projected.Str("phase")=="ready","diagnostics stay in local settings");
       Check(!projected.ContainsKey("linked") && !projected.ContainsKey("acknowledgedMs"),"no timing in plugin source");
       Check(Encoding.UTF8.GetByteCount(Island.Short(new string('花',150)))<=120,"title bound");
       Check(Encoding.UTF8.GetByteCount(Island.Short(String.Concat(Enumerable.Repeat("🌷",125))))<=120,"emoji");
       var b=new Batch{Brief="小秘密",Count=1};var msg=Island.Payload(b,false,false,"open");
       Check(!Codec.Pack(msg).Contains("小秘密") && !msg.ContainsKey("markdown"),"private");
       Check(Island.Payload(b,true,false,"open").Str("markdown")=="小秘密","preview");
       Check(!Island.Payload(b,true,true,null).ContainsKey("session"),"fake not clickable");
       Check(!Codec.Pack(new State{Bound=true,Host=true,Active=true}.ForPanel(true)).Contains("contact"),"public projection");
    }
    static string Cmd(string method,string name,int port,string extra,string content){
       return method+" /pianai/"+name+" HTTP/1.1\r\nHost: 127.0.0.1:"+port+"\r\nContent-Type: application/json\r\nContent-Length: "+Encoding.UTF8.GetByteCount(content)+"\r\n"+extra+"\r\n"+content;
    }
    static string Send(int p,string raw){
       using(var client=new TcpClient("127.0.0.1",p)){
          client.ReceiveTimeout=2000;
          using(var stream=client.GetStream()){
             Wire.Send(stream,raw);return Wire.Line(stream,1024);
          }
       }
    }
    static void Server(){
       string last=null;
       using(var panel=new PanelServer(cmd=>{last=cmd;return new{ok=true};},c=>true)){
          Check(panel.Start(0),"port");int p=panel.ListeningPort;
          Check(Send(p,Cmd("GET","status",p,"","")).Contains("200")&&last=="status","read");
          Check(Send(p,Cmd("POST","action",p,"","{\"command\":\"test\"}")).Contains("200")&&last=="test","test");
          Check(Send(p,Cmd("POST","action",p,"","{\"command\":\"unknown\"}")).Contains("400")&&last=="test","allowlist");
          Check(Send(p,Cmd("GET","status",p,"Origin: https://invalid.test\r\n","")).Contains("403"),"browser");
          Check(Send(p,Cmd("GET","status",p+1,"","")).Contains("403"),"strict host");
       }
       using(var panel=new PanelServer(cmd=>new{ok=true},LocalPeer.Check)){
          Check(panel.Start(0),"port real");
          try {Check(Send(panel.ListeningPort,Cmd("GET","status",panel.ListeningPort,"","")).Contains("403"),"reject non-Daozai");}
          catch(IOException){Check(true,"peer rejected by disconnect");}
       }
    }
    static void Sources(){
       var sink=new ToastRead();
       int reads=0;
       Func<string,bool> trusted=app=>app=="fixture.verified";
       Func<System.Collections.Generic.IEnumerable<string>> body=()=>{reads++;return new[]{"青禾","周末见"};};
       Check(!WindowsReader.Consume(sink,"青禾","微信","fixture.other",trusted,()=>true,body)
           && reads==0 && !sink.FoundWeChat && sink.Fresh.Count==0,"same name: reject before title");
       Check(!WindowsReader.Consume(sink,"青禾","Weixin","",trusted,()=>true,body)&&reads==0,"missing app id");
       Check(!WindowsReader.Consume(sink,"青禾","WeChat","bad",x=>{throw new InvalidOperationException();},()=>true,body)
          && reads==0,"unresolved app id");
       Check(!WindowsReader.Consume(sink,"青禾","微信","fixture.verified",trusted,()=>false,body)&&reads==0,"stale before read");
       Check(!WindowsReader.Consume(sink,"青禾","微信","fixture.verified",trusted,()=>true,()=>OtherParty())
          && reads==0 && sink.Fresh.Count==0,"verified, other conversation");
       Check(WindowsReader.Consume(sink,"青禾","微信","fixture.verified",trusted,()=>true,body)
           && reads==1 && sink.FoundWeChat && sink.Fresh.Single()=="周末见","verified notification");
       Check(!WechatIdentity.IsVerified("") && !WechatIdentity.IsVerified(@"..\fake.exe"),"illegal identity");
    }
    static void Retry(string root,string scenario){
       string folder=Path.Combine(root,"run-"+Guid.NewGuid().ToString("N"));
       string grants=Path.Combine(folder,"local-plugins"),keys=Path.Combine(folder,"plugin-notices");
       Directory.CreateDirectory(grants);Directory.CreateDirectory(keys);
       string record=HostPrefs.Record(folder),key=Path.Combine(keys,Island.Id+".json");
       string config=Path.Combine(folder,"fixture.bin"),prefs=Path.Combine(folder,"settings.txt");
       string token=Guid.NewGuid().ToString("N");
       var listener=new TcpListener(IPAddress.Loopback,0);listener.Start();
       int port=((IPEndPoint)listener.LocalEndpoint).Port;
       Action<string> set=addr=>File.WriteAllText(key,Codec.Pack(new{version=1,source=Island.Id,host=addr,port=port,token=token}));
       Action<bool> global=preview=>File.WriteAllText(prefs,"notifications=1\nnotification_preview="+(preview?"1":"0")+"\n");
       Action<bool,bool> grant=(allow,enable)=>File.WriteAllText(record,Codec.Pack(new{
          package=new{manifest=new{id=Island.Id}},enabled=enable,
          source_grant=allow?(object)new{LoopbackActions=new{url="http://127.0.0.1:"+PanelServer.Port+"/pianai/status",
              sources=new[]{new{key="control",path="/pianai/action"}},bearer=false}}:null}));
       global(true);grant(true,true);set("192.0.2.1");
       int connections=0;
       var host=new Island(folder,c=>{
          if(Interlocked.Increment(ref connections)==4 && scenario=="at-write")grant(false,true);
          return true;
       });
       Check(host.Call("status")==null && host.Call("notify")==null,"credential and guarded method");
       set("127.0.0.1");
       using(var svc=new Service(folder,config,host)){
          var settings=new Preferences{Active=true,Contact="青禾",Preview=scenario!="local-off",UseToast=false};
          Check(svc.Apply(settings) && HostPrefs.Status(folder)=="ready","paired");
          int notices=0,status=0;string firstId=null;bool leak=false,changedId=false;
          int done=0;
          var server=Task.Run(()=>{
             while(Volatile.Read(ref done)==0){
                if(!listener.Pending()){Thread.Sleep(2);continue;}
                using(var socket=listener.AcceptTcpClient())using(var io=socket.GetStream()){
                   socket.ReceiveTimeout=1600;
                   Json req;
                   try{req=Codec.Parse(Wire.Line(io,4096));}catch(IOException){continue;}
                   if(req.Str("token")!=token || req.Str("source")!=Island.Id)throw new Exception("transport shape");
                   if(req.Str("method")=="status"){
                      status++;
                      Wire.Send(io,Codec.Pack(new{ok=true,preview=!(scenario=="live-off" && status>=2)})+"\n");continue;
                   }
                   if(req.Str("method")!="notify" || status==0)throw new Exception("status first");
                   notices++;
                   bool privateMode=scenario=="local-off" || (notices==2 && (scenario=="global-off"||scenario=="live-off"));
                   if(privateMode){
                      if(req.ContainsKey("markdown")||Codec.Pack(req).Contains("小秘密"))leak=true;
                   }else if(req.Str("markdown")!="小秘密")throw new Exception("missing expected preview");
                   if(notices==1){
                      firstId=req.Str("id");
                      switch(scenario){
                         case "pause":svc.SetActive(false);break;
                         case "lock":svc.LockScreen(true);break;
                         case "unlock":svc.LockScreen(true);svc.LockScreen(false);break;
                         case "resume":svc.SetActive(false);svc.SetActive(true);break;
                         case "contact":settings.Contact="另一位";svc.Apply(settings);break;
                         case "remove":File.Delete(key);break;
                         case "revoke":grant(false,true);break;
                         case "disable":grant(true,false);break;
                         case "global-off":global(false);break;
                         case "muted":File.WriteAllText(prefs,"notifications=0\n");break;
                         case "local-change":settings.Preview=false;svc.Apply(settings);break;
                         case "rotate":token=Guid.NewGuid().ToString("N");set("127.0.0.1");File.SetLastWriteTimeUtc(key,DateTime.UtcNow.AddSeconds(1));break;
                      }
                      Wire.Send(io,"{\"ok\":false,\"error\":\"busy\"}\n");
                   }else{
                      if(req.Str("id")!=firstId||firstId=="")changedId=true;
                      Wire.Send(io,"{\"ok\":true}\n");
                   }
                }
             }
          });
          try{
             bool sent=svc.CheckBatch(new Batch{Count=1,Brief="小秘密"});
             bool retry=new[]{"normal","local-off","live-off","global-off"}.Contains(scenario);
             Check(sent==retry && notices==(retry?2:1),scenario+" send count");
             Check(!leak && !changedId && (!retry||status==2),scenario+" privacy and fresh status");
             if(scenario=="revoke" || scenario=="disable" || scenario=="remove" || scenario=="lock"){
                bool opened=false;svc.ShowSettings=()=>opened=true;
                using(var panel=new PanelServer(svc.CheckPanel,c=>true)){
                   Check(panel.Start(0),"control fixture");
                   int p=panel.ListeningPort;
                   foreach(var cmd in new[]{"setup","test","pause","resume"})
                      Check(Send(p,Cmd("POST","action",p,"",Codec.Pack(new{command=cmd}))).Contains("403"),"revoked POST "+cmd);
                }
                Check(!opened && notices==1 && svc.GetSettings().Active,"no side effect");
             }
             if(scenario=="normal"){
                bool opened=false;svc.ShowSettings=()=>opened=true;
                Check(svc.CheckPanel("setup")!=null && opened,"authorized action");
                DateTime stamp=File.GetLastWriteTimeUtc(record);
                File.WriteAllText(record,File.ReadAllText(record).Replace("/pianai/action","/pianai/denied"));
                File.SetLastWriteTimeUtc(record,stamp);
                Check(HostPrefs.Status(folder)=="grant" && svc.CheckPanel("pause")==null && svc.GetSettings().Active,"wrong action path, same mtime");
             }
          }finally{
             Interlocked.Exchange(ref done,1);
             try{Check(server.Wait(3500),"server stopped");}finally{
                listener.Stop();
                foreach(var file in new[]{key,record,prefs,config})if(File.Exists(file))File.Delete(file);
                Directory.Delete(keys);Directory.Delete(grants);Directory.Delete(folder);
             }
          }
       }
    }
    static void MockHost(string root){
       Sources();
       foreach(var test in new[]{"normal","pause","lock","unlock","resume","contact","revoke","remove","disable","muted",
          "local-off","local-change","live-off","global-off","rotate","at-write"})Retry(root,test);
    }
    static void Main(string[] args){
       try{
          string root=Path.GetFullPath(args[0]);Directory.CreateDirectory(root);
          Rules();Server();MockHost(root);
          var p=new Preferences{Active=true,Contact="青禾",Preview=true};
          string path=Path.Combine(root,"synthetic.bin");p.Save(path);p.Save(path);
          Check(Preferences.Load(path).Contact=="青禾" && !File.ReadAllText(path).Contains("青禾"),"local protect");
          p.Preview=true;p.Save(path);
          Check(Preferences.Load(path).Preview,"preview preference retained");
          Check(typeof(Preferences).GetField("KeepMinimized",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)==null,"no automatic window manipulation");
          File.Delete(path);
          Check(HostPrefs.Status(root)=="install","no plugin");
          Console.WriteLine("PASS "+tested+" checks; synthetic data only.");
       }catch(Exception e){Console.WriteLine(e.GetType().Name+" "+e.Message);Environment.ExitCode=1;}
    }
 }
}
