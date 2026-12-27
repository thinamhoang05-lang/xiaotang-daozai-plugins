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
       queue.Add("list","晚安",1,0);queue.Add("toast","晚安",1,300);
       Check(queue.Pop(500)==null,"throttle");
       Check(queue.Pop(700).Count==1,"cross-channel");
       queue.Add("list","晚安",1,1000);queue.Add("list","晚安",1,1100);queue.Add("list","明天见",1,1300);
       var a=queue.Pop(2000);Check(a.Count==3 && a.Brief=="明天见","batch");
       queue.Add("list","重复",1,3000);queue.Reset();Check(queue.Pop(4000)==null,"pause drops");
       queue.Add("list","失效",1,5000);Check(queue.Pop(15000)==null,"never replay stale");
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
    static void MockHost(string root){
       var d=Path.Combine(root,"plugin-notices");Directory.CreateDirectory(d);
       var path=Path.Combine(d,Island.Id+".json");var tmp=Guid.NewGuid().ToString("N");
       var socket=new TcpListener(IPAddress.Loopback,0);socket.Start();
       int port=((IPEndPoint)socket.LocalEndpoint).Port;
       Action<string> set=(host)=>File.WriteAllText(path,Codec.Pack(new{version=1,source=Island.Id,host=host,port=port,token=tmp}));
       set("192.0.2.1");
       var h=new Island(root,c=>true);
       Check(h.Call("status")==null,"loopback only");
       set("127.0.0.1");
       var fake=Task.Run(()=>{
          Json prev=null;
          for(int i=0;i<3;i++)using(var c=socket.AcceptTcpClient())using(var io=c.GetStream()){
             var req=Codec.Parse(Wire.Line(io,4096));
             if(req.Str("token")!=tmp || req.Str("source")!=Island.Id)throw new Exception("transport shape");
             if(i==0 && req.Str("method")!="status")throw new Exception("status first");
             if(i==1)prev=req;
             if(i==2 && (prev.Str("id")!=req.Str("id")||req.Str("method")!="notify"||req.ContainsKey("markdown")||Codec.Pack(req).Contains("小秘密")))throw new Exception("privacy or idempotence");
             Wire.Send(io,(i==1?"{\"ok\":false,\"error\":\"busy\"}":"{\"ok\":true,\"preview\":false}")+"\n");
          }
       });
       try{Check(h.Push(new Batch{Count=1,Brief="小秘密"},true,false,"receipt"),"retry busy");Check(fake.Wait(3500),"transport");}
       finally{socket.Stop();File.Delete(path);}
    }
    static void Main(string[] args){
       try{
          string root=Path.GetFullPath(args[0]);Directory.CreateDirectory(root);
          Rules();Server();MockHost(root);
          var p=new Preferences{Active=true,Contact="青禾",Preview=true};
          string path=Path.Combine(root,"synthetic.bin");p.Save(path);p.Save(path);
          Check(Preferences.Load(path).Contact=="青禾" && !File.ReadAllText(path).Contains("青禾"),"local protect");
          File.Delete(path);
          Check(HostPrefs.Status(root)=="install","no plugin");
          Console.WriteLine("PASS "+tested+" checks; synthetic data only.");
       }catch(Exception e){Console.WriteLine(e.GetType().Name+" "+e.Message);Environment.ExitCode=1;}
    }
 }
}
