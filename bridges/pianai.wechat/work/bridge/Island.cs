using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Json=System.Collections.Generic.Dictionary<string,object>;

namespace PianAi {
 // Authenticate a local IPC peer by its end of the already established connection.
 // Only the installed Daozai binary in this logon session can control the helper.
 internal static class LocalPeer {
    [DllImport("iphlpapi.dll")] static extern uint GetExtendedTcpTable(IntPtr table,ref int size,bool sort,int family,int kind,int reserved);
    static bool IsIsland(int pid) {
       try {
         using(var p=Process.GetProcessById(pid))using(var self=Process.GetCurrentProcess()){
           if(p.SessionId!=self.SessionId || !String.Equals(p.ProcessName,"daozai",StringComparison.OrdinalIgnoreCase))return false;
           string path=p.MainModule.FileName;
           foreach(var root in new[]{Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs"),Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)}){
              if(root.Length>0 && String.Equals(Path.Combine(root,"Daozai","daozai.exe"),path,StringComparison.OrdinalIgnoreCase))return true;
           }
         }
       }catch{}
       return false;
    }
    static int Port(IntPtr row,int offset){return 256*Marshal.ReadByte(row,offset)+Marshal.ReadByte(row,offset+1);}
    internal static bool Check(TcpClient c) {
       try{
         var remote=(IPEndPoint)c.Client.RemoteEndPoint;var local=(IPEndPoint)c.Client.LocalEndPoint;
         if(!IPAddress.Loopback.Equals(remote.Address)||!IPAddress.Loopback.Equals(local.Address))return false;
         int bytes=0;
         GetExtendedTcpTable(IntPtr.Zero,ref bytes,false,2,5,0);
         if(bytes<4||bytes>16000000)return false;
         bytes+=4096;
         IntPtr data=Marshal.AllocHGlobal(bytes);
         try {
           if(GetExtendedTcpTable(data,ref bytes,false,2,5,0)!=0)return false;
           int n=Marshal.ReadInt32(data);
           if(n<0||n>(bytes-4)/24)return false;
           for(int i=0;i<n;i++){
             var r=IntPtr.Add(data,4+24*i);
             if(Marshal.ReadInt32(r,0)==5 && Port(r,8)==remote.Port && Port(r,16)==local.Port
               && Marshal.ReadInt32(r,4)==0x0100007f && Marshal.ReadInt32(r,12)==0x0100007f)
               return IsIsland(Marshal.ReadInt32(r,20));
           }
         }finally{Marshal.FreeHGlobal(data);}
       }catch{}
       return false;
    }
 }
 internal static class Wire {
    internal static string Line(Stream stream,int max){
       using(var mem=new MemoryStream()){
          while(mem.Length<max){int ch=stream.ReadByte();if(ch<0)throw new EndOfStreamException();if(ch==10)return Encoding.UTF8.GetString(mem.ToArray()).TrimEnd('\r');mem.WriteByte((byte)ch);}
          throw new InvalidDataException();
       }
    }
    internal static void Send(Stream stream,string msg){var raw=Encoding.UTF8.GetBytes(msg);stream.Write(raw,0,raw.Length);}
 }
 internal sealed class HostPrefs {
    internal bool Alerts=true,FullScreen=true,Preview,AvoidBrowser;
    bool browser,avoid=true;
    internal string Plugin="install";
    static long stamp;
    static string lastPath="",lastState="";
    internal static string Status(string dir) {
       string p=Path.Combine(dir,"local-plugins","local-"+Island.Id+".json");
       lock(typeof(HostPrefs))try{
          if(!File.Exists(p))return "install";
          long ts=File.GetLastWriteTimeUtc(p).Ticks;
          if(ts==stamp && lastPath==p)return lastState;
          var reader=new System.Web.Script.Serialization.JavaScriptSerializer{MaxJsonLength=2500000,RecursionLimit=30};
          var j=reader.Deserialize<Json>(Codec.Read(p,2300000));object pack,grant;
          string code;
          if(!j.TryGetValue("package",out pack)||pack==null)code="install";
          else if(!j.Flag("enabled") || j.Flag("status_page_disabled") || j.Flag("market_revoked"))code="enable";
          else if(!j.TryGetValue("source_grant",out grant)||grant==null || !(grant is Json) || !((Json)grant).ContainsKey("LoopbackActions"))code="grant";
          else {
             var action=((Json)grant)["LoopbackActions"] as Json;
             code=(action.Str("url")=="http://127.0.0.1:39782/pianai/status" && !action.Flag("bearer"))?"ready":"grant";
          }
          stamp=ts;lastPath=p;lastState=code;return code;
       }catch{return "enable";}
    }
    internal static HostPrefs Read(string dir) {
       var p=new HostPrefs();p.Plugin=Status(dir);
       try {
          foreach(string s in Codec.Read(Path.Combine(dir,"settings.txt"),1024*1024).Split('\n')){
            var t=s.Trim();
            if(t=="notifications=0")p.Alerts=false;
            if(t=="hide_fullscreen=0")p.FullScreen=false;
            if(t=="browser_minimal=1")p.browser=true;
            if(t=="avoid_browsers=0")p.avoid=false;
            if(t=="notification_preview=1")p.Preview=true;
          }
       }catch{}
       p.AvoidBrowser=p.browser&&p.avoid;
       return p;
    }
 }
 internal sealed class Island {
    internal const string Id="pianai.wechat";
    internal static readonly string StandardHome=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"Daozai");
    readonly string path;
    readonly Func<TcpClient,bool> verify;
    internal Island(string dir,Func<TcpClient,bool> validation){
       path=Path.Combine(dir,"plugin-notices",Id+".json");verify=validation;
    }
    internal bool HasCredential{get{return File.Exists(path);}}
    internal Json Call(string method,Json fields=null){
       try{
         if(!HasCredential)return null;
         var link=Codec.Parse(Codec.Read(path,16384));
         int port=link.Int("port");string token=link.Str("token");
         if(link.Int("version")!=1||link.Str("host")!="127.0.0.1"||link.Str("source")!=Id||port<1||port>65535||token.Length<12||token.Length>1024)return null;
         var frame=fields==null?new Json():new Json(fields);
         frame["version"]=1;frame["source"]=Id;frame["token"]=token;frame["method"]=method;
         using(var client=new TcpClient(AddressFamily.InterNetwork)){
           client.NoDelay=true;client.SendTimeout=900;client.ReceiveTimeout=1100;
           var attempt=client.BeginConnect(IPAddress.Loopback,port,null,null);
           using(var wait=attempt.AsyncWaitHandle){if(!wait.WaitOne(450))return null;client.EndConnect(attempt);}
           if(!verify(client))return null;
           using(var stream=client.GetStream()){
              Wire.Send(stream,Codec.Pack(frame)+"\n");
              return Codec.Parse(Wire.Line(stream,128*1024));
           }
         }
       }catch{return null;}
    }
    internal static string Short(string s) {
       StringBuilder b=new StringBuilder();
       var iter=System.Globalization.StringInfo.GetTextElementEnumerator(s);
       int room=116;
       while(iter.MoveNext()){
         string piece=iter.GetTextElement();
         room-=Encoding.UTF8.GetByteCount(piece);
         if(room<0){b.Append("…");break;}
         b.Append(piece);
       }
       return b.Length==0?"收到新消息":b.ToString();
    }
    internal static Json Payload(Batch b,bool preview,bool demo,string session) {
       string title=b.Count>1?("收到 "+b.Count+" 条新消息"):"收到一条新消息";
       var result=new Json{{"id",b.Id}};
       if(demo)title="偏爱 · 这是一条测试提醒";
       if(preview){
          string detail=MatchRules.PlainBody(MatchRules.Summarize(b.Brief));
          if(!demo)title=(b.Count>1?(b.Count+" 条 · "):"")+detail;
          if(!String.IsNullOrWhiteSpace(detail))result["markdown"]=detail;
       }
       result["title"]=Short(title);
       if(!demo && !String.IsNullOrEmpty(session)){result["session"]=session;result["action_label"]="打开微信";}
       return result;
    }
    internal bool Push(Batch batch,bool show,bool demo,string session){
       var state=Call("status");
       if(!state.Flag("ok"))return false;
       bool preview=show && state.Flag("preview");
       for(int i=0;i<3;i++){
         var r=Call("notify",Payload(batch,preview,demo,session));
         if(r.Flag("ok"))return true;
         if(r.Str("error")!="busy")break;
         Thread.Sleep(200*(i+1));
       }
       return false;
    }
    internal void Click(string session,IntPtr hwnd){
       var r=Call("poll_open");object value;
       if(!r.Flag("ok")||!r.TryGetValue("open",out value))return;
       Json open=value as Json;string id=open.Str("request_id");
       if(id.Length==0||id.Length>128)return;
       bool ok=session!=""&&open.Str("session")==session&&WechatReader.Open(hwnd);
       Call("ack_open",new Json{{"request_id",id},{"opened",ok}});
    }
 }
 // A tiny, fixed loopback interface. There is no generic file, shell, URL or message endpoint.
 internal sealed class PanelServer:IDisposable {
    internal const int Port=39782;
    TcpListener listener;
    readonly Func<string,object> reply;
    readonly Func<TcpClient,bool> peer;
    internal PanelServer(Func<string,object> handler,Func<TcpClient,bool> validator){reply=handler;peer=validator;}
    internal bool Start(int port=Port){
       try{
          var tcp=new TcpListener(IPAddress.Loopback,port);tcp.ExclusiveAddressUse=true;
          tcp.Start(5);listener=tcp;
          var thread=new Thread(()=>Serve(tcp));thread.IsBackground=true;thread.Start();return true;
       }catch{return false;}
    }
    internal int ListeningPort {get{return ((IPEndPoint)listener.LocalEndpoint).Port;}}
    void Serve(TcpListener tcp){
       while(listener==tcp){
          try{
             using(var c=tcp.AcceptTcpClient()){
                c.ReceiveTimeout=900;c.SendTimeout=900;
                using(var s=c.GetStream()){
                   if(!peer(c)){Respond(s,403,null);continue;}
                   string first=Wire.Line(s,160);
                   int size=0;string host="",type="";bool refused=false,hasLength=false;int budget=6400;
                   for(;;){
                      var h=Wire.Line(s,2048); if(h=="")break;
                      budget-=h.Length+2;if(budget<0)throw new InvalidDataException();
                      int j=h.IndexOf(':');if(j<=0)throw new InvalidDataException();
                      string name=h.Substring(0,j).Trim().ToLowerInvariant(),value=h.Substring(j+1).Trim();
                      switch(name){
                         case "host": if(host!="")refused=true;host=value;break;
                         case "content-type": type=value.Split(';')[0].Trim();break;
                         case "content-length": if(hasLength || !int.TryParse(value,out size) || size<0||size>256)refused=true;hasLength=true;break;
                         case "origin":case "referer":case "transfer-encoding":case "upgrade":case "sec-fetch-mode":refused=true;break;
                      }
                   }
                   if(host!="127.0.0.1:"+ListeningPort || refused){Respond(s,403,null);continue;}
                   if(first=="GET /pianai/status HTTP/1.1" && size==0){Respond(s,200,reply("status")); continue;}
                   if(first!="POST /pianai/action HTTP/1.1" || size<=0 || type!="application/json"){Respond(s,400,null);continue;}
                   byte[] raw=new byte[size];int off=0;
                   while(off<size){int n=s.Read(raw,off,size-off);if(n<=0)throw new EndOfStreamException();off+=n;}
                   Json args=Codec.Parse(Encoding.UTF8.GetString(raw));string cmd=args.Str("command");
                   if(args.Count!=1 || (cmd!="test"&&cmd!="setup"&&cmd!="resume"&&cmd!="pause")){Respond(s,400,null);continue;}
                   Respond(s,200,reply(cmd));
                }
             }
          }catch(ObjectDisposedException){if(listener==null)break;}catch(Exception){if(listener==tcp)Thread.Sleep(60);}
       }
    }
    static void Respond(Stream s,int code,object payload){
       string text=Codec.Pack(payload??new{ok=false});
       Wire.Send(s,"HTTP/1.1 "+code+(code==200?" OK":" Error")+"\r\nConnection: close\r\nContent-Type: application/json; charset=utf-8\r\nCache-Control: no-store\r\nContent-Length: "+Encoding.UTF8.GetByteCount(text)+"\r\n\r\n"+text);
    }
    public void Dispose(){var t=listener;listener=null;if(t!=null)t.Stop();}
 }
}
