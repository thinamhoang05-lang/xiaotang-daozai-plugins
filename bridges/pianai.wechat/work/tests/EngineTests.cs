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
    static string entry;
    static int tested;
    static void Check(bool ok,string label){
       if(!ok)throw new Exception("FAIL: "+label);
       tested++;
    }
    static Reading Sample(string label){return MatchRules.Row("青禾","session_item_青禾",label,"");}
    static System.Collections.Generic.IEnumerable<string> OtherParty(){
       yield return "另一个联系人";throw new Exception("unrelated body read");
    }
    static void LateText(){
       const string generic="收到一条新消息";
       var stub=Sample("青禾\n[1条]\n新消息\n20:11");
       var ready=Sample("青禾\n[1条]\n一会图书馆见\n20:11");
       Check(MatchRules.Placeholder(stub.Brief),"missing text");
       Check(Sample("青禾\n新消息\n[1条]\n一会图书馆见").Brief==ready.Brief,"generic before body");
       Check(Sample("青禾\n[1条] 新消息\n一会图书馆见").Brief==ready.Brief,"placeholder after count");
       Check(Sample("青禾[1条] 一会图书馆见\n20:11").Brief==ready.Brief,"inline preview");
       Check(Sample("青禾\n[1条]\n18:30\n20:11").Brief=="18:30","time as message");
       Check(MatchRules.Row("青禾","session_item_青禾","青禾\n[1条]\n20:11","消息预览：一会图书馆见").Brief==ready.Brief,"preview metadata");
       foreach(var item in new[]{"[草稿] 不要显示","双击打开聊天","已置顶","青禾","[5条] 别的消息","无关一\n无关二","18:23","[1条]","新消息"})
          Check(!MatchRules.Supplement(stub,"青禾",item,true),"reject unrelated supplemental material");
       Check(!MatchRules.Supplement(stub,"青禾","未确认属性",false),"unlabelled help");
       Check(MatchRules.Supplement(stub,"青禾","消息预览：验证码 123456",true) && !stub.Brief.Contains("123456"),"late OTP blocked");
       string t;
       Check(MatchRules.Toast("青禾","微信",new[]{"青禾","新消息","周末见"},out t) && t=="周末见","toast skip boilerplate");
       foreach(string source in new[]{"list","toast"}){
          var q=new Batcher();
          var id=q.Add(source,generic,1,100);
          var initial=q.Pop(100);
          Check(!initial.Upgrade && initial.EventId==id,"generic first");
          q.Add(source=="list"?"toast":"list","周末见",1,350);
          var late=q.Pop(350);
          Check(late!=null && late.Upgrade && late.EventId==id && late.Brief=="周末见","second source completes first");
          q.Reset();q.Add(source,generic,1,200);q.Add(source=="list"?"toast":"list","周末见",1,202);
          var combined=q.Pop(202);
          Check(combined.Count==1 && !combined.Upgrade && combined.Brief=="周末见","one cycle merges before paint");
       }
       foreach(string mode in new[]{"normal","hidden","read","keep","off","dismiss","wrong-rev","newer","draft","dropped","later","unseen","count-changed"}){
          var q=new Batcher();var f=new ChangeFilter();
          f.Delta(Sample("青禾\n已读"));
          var missing=Sample("青禾\n[1条]\n20:11");
          q.Observe(missing,f.Delta(missing),200);
          var first=q.Pop(200);
          var slot=new MessageLine();
          Check(slot.Replace(first.Brief,mode!="off","rev",first.Opened,false,first.EventId),"first alert");
          string serial=slot.Serial;
          Check(slot.Text=="新消息" || mode=="off","initial placeholder");
          if(mode=="hidden")slot.ForgetText();
          if(mode=="read" || mode=="keep")slot.Read(mode=="keep");
          if(mode=="dismiss")slot.Dismiss(serial);
          if(mode=="newer")slot.Replace("更新一条",true,"rev",300,false,first.EventId+1);
          if(mode=="dropped")q.LoseRow();
          if(mode=="unseen")q.Reset();
          if(mode=="count-changed")q.Observe(Sample("青禾\n[2条]"),0,300);
          long now=mode=="later"?31500:421;
          var row=mode=="draft"?Sample("青禾\n[1条]\n[草稿] 新内容"):ready;
          q.Observe(row,f.Delta(row),now);
          var update=q.Pop(now);
          bool completed=update!=null && slot.Supply(update,mode=="wrong-rev"?"other":"rev");
          Check(completed==(mode=="normal"),mode+" eligibility");
          if(completed)Check(slot.Text==ready.Brief&&slot.Serial==serial && slot.Opened==200,"inline text stable id/time");
          else Check(slot.Text!=ready.Brief,"no stale restoration");
          q.Observe(row,0,now+20);Check(q.Pop(now+20)==null,"at most one update");
       }
       var order=new Batcher();
       order.Add("list",generic,1,10);order.Pop(10);
       order.Add("list","新到的",1,50);order.Pop(50);
       order.Add("toast","迟到的",1,80);Check(order.Pop(80)==null,"older text cannot replace latest");
    }
    static void Rules(){
       Check(WechatReader.RenderOnly(50033,false,true,"FixtureRender",true,true),"single bare native renderer");
       Check(!WechatReader.RenderOnly(50000,false,true,"FixtureRender",true,true),"normal button");
       Check(!WechatReader.RenderOnly(50033,false,true,"QWidget",true,true),"normal pane");
       Check(!WechatReader.RenderOnly(50033,true,true,"FixtureRender",true,true),"named surface");
       Check(!WechatReader.RenderOnly(50033,false,false,"FixtureRender",true,true),"populated tab");
       Check(!WechatReader.RenderOnly(50033,false,true,"FixtureRender",false,true),"another window");
       Check(!WechatReader.RenderOnly(50033,false,true,"FixtureRender",true,false),"small child");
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
       Check(MatchRules.DisplayText("[图片]")=="[图片]","image label");
       Check(MatchRules.DisplayText("{amount}")=="｛amount｝","inert canvas");
       Check(!MatchRules.DisplayText("收到验证码 987654").Contains("987654"),"codes");
       Check(MatchRules.DisplayText("[草稿] 给家里").Length==0,"no draft preview");
       Check(MatchRules.DisplayText("第一行\r\n第二行")=="第一行 第二行","single line");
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
       Check(queue.Pop(370).Count==2 && queue.Pop(480)==null,"tail coalesces without delaying first");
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
       var slot=new MessageLine();
       Check(!slot.Visible&&!slot.Dismiss(""),"slot empty");
       Check(slot.Replace("晚安",true,"r1",0,false) && slot.Text=="晚安","message");
       var original=slot.Serial;
       slot.Tick(99999999);Check(slot.Visible && slot.Text=="晚安","unread no auto expiry");
       Check(!slot.Replace("测试",true,"r1",200,true),"no demo over message");
       Check(slot.Replace("再见",true,"r1",10,false) && slot.Text=="再见","only latest");
       Check(!slot.Dismiss(original) && slot.Visible,"delayed click does not clear a newer line");
       slot.Read(true);Check(slot.Visible,"keep until replacement");
       slot.Read(false);Check(!slot.Visible && slot.Text=="","read clears text");
       Check(slot.Replace("测试",true,"r1",100,true),"demo");
       slot.Read(false);slot.Tick(13099);Check(slot.Visible,"test holds");
       slot.Tick(13100);Check(!slot.Visible,"demo cleanup");
       Check(!slot.Replace(" ",true,"r1",0,false) && !slot.Replace("[草稿] 文字",true,"r1",0,false),"reject blank or drafts");
       Check(slot.Replace("秘密",false,"r1",100,false) && slot.Visible && slot.Text=="","no text while disabled");
       Check(slot.Dismiss(slot.Serial) && !slot.Visible,"manual dismiss");
       queue.Reset();queue.Add("list","不要重放",1,40);queue.CancelPending();queue.Add("toast","不要重放",1,60);
       Check(queue.Pop(70)==null,"no delayed duplicate after read");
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
          foreach(string invalid in new[]{"", "f", new string('Z',32),new string('a',31)+"\n",new string('a',33)})
            Check(Send(p,Cmd("POST","action",p,"",Codec.Pack(new{command="dismiss",serial=invalid}))).Contains("400"),"invalid dismissal");
          string serial=Guid.NewGuid().ToString("N");
          Check(Send(p,Cmd("POST","action",p,"",Codec.Pack(new{command="dismiss",serial=serial}))).Contains("200") && last=="dismiss:"+serial,"exact dismissal");
          Check(Send(p,Cmd("POST","action",p,"",Codec.Pack(new{command="test",serial=serial}))).Contains("400"),"extra control parameters");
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
    static void DisplayCase(string root,string scenario){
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
       string code=File.ReadAllText(entry);
       string pins=Path.Combine(grants,"island-pinned.json"),other=Path.Combine(grants,"local-other.json");
       File.WriteAllText(pins,Codec.Pack(new[]{Island.Id}));
       Action<bool,bool> grant=(allow,enable)=>File.WriteAllText(record,Codec.Pack(new{
          package=new{manifest=new{id=Island.Id,version="1.1.0"},source=code},enabled=enable,values=new{compact="new"},
          source_grant=allow?(object)new{LoopbackActions=new{url="http://127.0.0.1:"+PanelServer.Port+"/pianai/status",
              sources=new[]{new{key="control",path="/pianai/action"}},bearer=false}}:null})); 
       global(true);grant(true,true);set("192.0.2.1");
       int connections=0;
       var host=new Island(folder,c=>{
          if(Interlocked.Increment(ref connections)==2 && scenario=="at-write")grant(false,true);
          return scenario!="bad-peer";
       });
       Check(host.Status()==null,"refuse non-loopback");
       set("127.0.0.1");
       using(var svc=new Service(folder,config,host)){
          var settings=new Preferences{Active=true,Contact="青禾",Preview=scenario!="local-off",UseToast=false};
          Check(svc.Apply(settings) && HostPrefs.Status(folder)=="ready","paired");
          int status=0,done=0;
          var server=Task.Run(()=>{
             while(Volatile.Read(ref done)==0){
                if(!listener.Pending()){Thread.Sleep(2);continue;}
                using(var socket=listener.AcceptTcpClient())using(var io=socket.GetStream()){
                   socket.ReceiveTimeout=1600;
                   Json req;
                   try{req=Codec.Parse(Wire.Line(io,4096));}catch(IOException){continue;}
                   if(req.Str("token")!=token || req.Str("source")!=Island.Id || req.Str("method")!="status" || req.Count!=4)
                      throw new Exception("only host status queries, never notices");
                   status++;
                   if(status==2 && scenario=="mid-lock")svc.LockScreen(true);
                   if(status==2 && scenario=="mid-off")global(false);
                   if(status==2 && scenario=="mid-disable")grant(true,false);
                   Wire.Send(io,Codec.Pack(new{ok=!(scenario=="lost" && status>=2),preview=!(scenario=="live-off" && status>=2)})+"\n");
                }
             }
          });
          try{
             bool sent=svc.CheckBatch(new Batch{Count=1,Brief="小秘密"});
             Check(sent==(scenario!="bad-peer"),scenario+" publish");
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
                case "unpin":File.WriteAllText(pins,"[]");break;
                case "unknown-script":code+="\n// edited";grant(true,true);break;
                case "other":File.WriteAllText(other,Codec.Pack(new{source_grant=new{Loopback="http://127.0.0.1:"+PanelServer.Port+"/pianai/status"}}));break;
                case "other-write":File.WriteAllText(other,Codec.Pack(new{source_grant=new{LoopbackActions=new{url="http://localhost:"+PanelServer.Port+"/pianai/status"}}}));break;
             }
             var reply=svc.CheckPanel("status") as Json;
             Check(reply!=null && !Codec.Pack(reply).Contains("青禾") && !Codec.Pack(reply).Contains(token),scenario+" no identity or secrets");
             Check(reply.ContainsKey("line")== (scenario=="normal") && (scenario!="normal" || reply.Str("line")=="小秘密"),scenario+" text policy");
             var quick=svc.LocalFrame();
             if(scenario=="normal"){
                Check(quick!=null && quick.Text=="小秘密" && svc.StillValid(quick),"live preview in-process");
             }else{
                Check(quick==null || quick.Text=="新消息",scenario+" no sensitive strip");
             }
             if(scenario=="normal"){
                string id=reply.Str("serial");
                Check(id.Length==32 && !svc.Test(),"demo cannot replace normal");
                Check(svc.CheckBatch(new Batch{Count=1,Brief="再来一条"}),"replace");
                Check(!svc.StillValid(quick),"stale preview rejected on replacement");
                Check(!(svc.CheckPanel("dismiss:"+id) as Json).Flag("accepted"),"stale serial");
                var recent=svc.CheckPanel("status") as Json;
                Check(recent.Str("line")=="再来一条" && !Codec.Pack(recent).Contains("小秘密"),"no history");
                var dismissed=svc.CheckPanel("dismiss:"+recent.Str("serial")) as Json;
                Check(dismissed.Flag("accepted") && !dismissed.Flag("recent") && !dismissed.ContainsKey("line"),"dismiss by serial");
                Check(!svc.WantsQuick() && svc.LocalFrame()==null,"manual dismissal clears local strip");
                Check(!Codec.Pack(svc.CheckPanel("status")).Contains("再来一条"),"no redisplay");
                Check(svc.Test() && (svc.CheckPanel("status") as Json).Str("line")=="今晚月亮很好看。","demo isolated");
                var generic=new Batch{Brief="收到一条新消息",EventId=7,Count=1};
                var late=new Batch{Brief="迟到的正文",EventId=7,Upgrade=true};
                Check(svc.CheckBatch(generic) && svc.GetState().NoSummary,"summarize absent body");
                var mark=svc.CheckPanel("status") as Json;
                var oldFrame=svc.LocalFrame();
                Check(oldFrame!=null && oldFrame.Text=="新消息" && mark.Str("line")=="新消息","badge fallback on both routes");
                Check(svc.CheckBatch(late) && !svc.GetState().NoSummary,"late text accepted");
                var improved=svc.CheckPanel("status") as Json;
                Check(!svc.StillValid(oldFrame) && svc.LocalFrame().Text=="迟到的正文","obsolete generic frame invalid");
                Check(improved.Str("line")=="迟到的正文" && improved.Str("serial")==mark.Str("serial"),"fill same serial");
                Check(svc.CheckBatch(generic),"second badge");
                global(false);svc.LocalFrame();global(true);
                Check(svc.CheckBatch(late) && !(svc.CheckPanel("status") as Json).ContainsKey("line"),"no re-entry after preview disabled");
                Check(svc.CheckBatch(generic),"new badge after toggle");
                Check(svc.CheckBatch(new Batch{Brief="最新正文",Count=1,EventId=8}),"replacement wins");
                Check(svc.CheckBatch(late) && svc.LocalFrame().Text=="最新正文","prior event cannot supply current");
                var control=svc.CheckPanel("setup") as Json;
                Check(!control.ContainsKey("line") && !Codec.Pack(control).Contains("月亮"),"never return a preview on POST");
             }
             if(scenario=="global-off" || scenario=="mid-off"){
                global(true);Check(!(svc.CheckPanel("status") as Json).ContainsKey("line"),"don't resurrect private body");
             }
             if(scenario=="revoke" || scenario=="disable" || scenario=="remove" || scenario=="lock"){
                bool opened=false;svc.ShowSettings=()=>opened=true;
                using(var panel=new PanelServer(svc.CheckPanel,c=>true)){
                   Check(panel.Start(0),"control fixture");
                   int p=panel.ListeningPort;
                   foreach(var cmd in new[]{"setup","test","pause","resume"})
                      Check(Send(p,Cmd("POST","action",p,"",Codec.Pack(new{command=cmd}))).Contains("403"),"revoked POST "+cmd);
                }
                Check(!opened && svc.GetSettings().Active,"no side effect");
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
                foreach(var file in new[]{key,record,prefs,config,pins,other})if(File.Exists(file))File.Delete(file);
                Directory.Delete(keys);Directory.Delete(grants);Directory.Delete(folder);
             }
          }
       }
    }
    static void Quick(){
       Check(!QuickFrame.Regular(0,-1),"first read proves no cadence");
       Check(QuickFrame.Regular(5100,100),"visible cadence");
       Check(!QuickFrame.Regular(60020,20),"suppressed cadence");
       Check(!QuickFrame.Regular(1300,1000),"bursts do not imply visibility");
       Check(QuickFrame.CanHandOff(5370,80,4950,true),"routine handoff after render delay");
       Check(!QuickFrame.CanHandOff(5100,80,4950,true),"allow a frame before handing off");
       Check(!QuickFrame.CanHandOff(5500,80,4950,false),"background read is not a paint");
       Check(!QuickFrame.CanHandOff(14000,80,4950,true),"resume overdue preview");
       Check(!QuickFrame.CanHandOff(9000,6000,4950,true),"no stale handoff");
       var monitor=new System.Drawing.Rectangle(-1920,0,1920,1080);
       Check(QuickDock.Covers(monitor,monitor),"fullscreen on left screen");
       Check(!QuickDock.Covers(new System.Drawing.Rectangle(-1920,0,1920,1040),monitor),"ordinary window");
       foreach(int x in new[]{-1920,-1100,-155})foreach(int y in new[]{0,455,1010})
       foreach(int width in new[]{96,180,456})foreach(int size in new[]{32,56,80}){
          var island=new System.Drawing.Rectangle(x,y,140,33);
          var a=QuickDock.Place(island,monitor,width,size,9);
          var frame=new System.Drawing.Rectangle(a.X,a.Y,width,size);
          Check(monitor.Contains(frame) && !frame.IntersectsWith(island),"strip on screen");
       }
       foreach(int x in new[]{-1920,-42}){
          var island=new System.Drawing.Rectangle(x,260,42,292);
          var a=QuickDock.Place(island,monitor,312,38,6);
          var frame=new System.Drawing.Rectangle(a.X,a.Y,312,38);
          Check(monitor.Contains(frame) && !frame.IntersectsWith(island),"side dock");
       }
    }
    static void MockHost(string root){
       Sources();
       foreach(var test in new[]{"normal","pause","lock","unlock","resume","contact","revoke","remove","disable","muted",
          "local-off","local-change","live-off","global-off","rotate","at-write","lost","unpin","unknown-script","other","other-write","mid-lock","mid-off","mid-disable","bad-peer"})DisplayCase(root,test);
    }
    static void Main(string[] args){
        entry=Path.GetFullPath(args[1]);
       try{
          string root=Path.GetFullPath(args[0]);Directory.CreateDirectory(root);
          Quick();Rules();LateText();Server();MockHost(root);
          var p=new Preferences{Active=true,Contact="青禾",Preview=true};
          string path=Path.Combine(root,"synthetic.bin");p.Save(path);p.Save(path);
          Check(Preferences.Load(path).Contact=="青禾" && !File.ReadAllText(path).Contains("青禾"),"local protect");
          p.Preview=true;p.Save(path);
          Check(Preferences.Load(path).Preview && Preferences.Load(path).Quick,"preferences retained");
          p.Quick=false;p.Save(path);Check(!Preferences.Load(path).Quick,"local opt out");
          var old=Encoding.UTF8.GetBytes(Codec.Pack(new{contact="青禾",active=true,preview=true,toast=true}));
          File.WriteAllText(path,Convert.ToBase64String(System.Security.Cryptography.ProtectedData.Protect(old,null,System.Security.Cryptography.DataProtectionScope.CurrentUser)));
          var prior=Preferences.Load(path);
          Check(!prior.Quick && prior.Preview && prior.Active && prior.UseToast && prior.Contact==p.Contact,"previous opt-in untouched");
          Check(typeof(Preferences).GetField("KeepMinimized",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)==null,"no automatic window manipulation");
          File.Delete(path);
          Check(HostPrefs.Status(root)=="install","no plugin");
          Console.WriteLine("PASS "+tested+" checks; synthetic data only.");
       }catch(Exception e){Console.WriteLine(e.GetType().Name+" "+e.Message);Environment.ExitCode=1;}
    }
 }
}
