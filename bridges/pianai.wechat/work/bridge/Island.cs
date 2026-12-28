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
    internal static bool IsIsland(int pid) {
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
    internal static string Record(string dir){return Path.Combine(dir,"local-plugins","local-"+Island.Id+".json");}
    static Json Child(Json obj,string name){
       object x;return obj!=null && obj.TryGetValue(name,out x)?x as Json:null;
    }
    internal bool Keep;
    internal const string ScriptHash="F28A01EC1B9144B5056096EC408387E9B53FA37DB29F5648EF075BB0A93B33A8";
    static bool ScriptMatches(Json j){
       var package=Child(j,"package");
       if(Child(package,"manifest").Str("version")!="1.1.0")return false;
       var script=package.Str("source").Replace("\r\n","\n");
       using(var sha=System.Security.Cryptography.SHA256.Create()){
          string hash=BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(script))).Replace("-","");
          // The original local preview build used the same manifest version.
          // It was never distributed by the marketplace. No other script is eligible.
          return hash==ScriptHash || (!j.Flag("from_market") &&
              hash=="EB412CADEAE4E190B62CCFD1BDD0B8FEEB1FA79487428065C50B5249C164C9A9");
       }
    }
    // Daozai multiplexes local readers. Only the pinned, known script may
    // receive text, and only while this loopback grant is exclusive.
    internal static bool CanDisplay(string dir){
       try{
          string file=Record(dir),folder=Path.GetDirectoryName(file);
          var pins=new System.Web.Script.Serialization.JavaScriptSerializer()
             .Deserialize<string[]>(Codec.Read(Path.Combine(folder,"island-pinned.json"),65536));
          if(pins==null || Array.IndexOf(pins,Island.Id)<0)return false;
          var parser=new System.Web.Script.Serialization.JavaScriptSerializer{MaxJsonLength=2500000,RecursionLimit=34};
          foreach(string other in Directory.EnumerateFiles(folder,"local-*.json")){
             if(String.Equals(other,file,StringComparison.OrdinalIgnoreCase))continue;
             // Inspect only grant addresses, never load other accounts' credentials.
             string raw=Codec.Read(other,2300000);
             if(raw.IndexOf(PanelServer.Port.ToString(),StringComparison.Ordinal)<0 && raw.IndexOf("\\u",StringComparison.Ordinal)<0)continue;
             var grant=Child(parser.Deserialize<Json>(raw),"source_grant");
             if(grant==null)continue;
             string[] addresses={grant.Str("Loopback"),Child(grant,"Loopback").Str("url"),Child(grant,"LoopbackActions").Str("url")};
             foreach(string url in addresses){
                Uri endpoint;
                if(Uri.TryCreate(url,UriKind.Absolute,out endpoint) && endpoint.IsLoopback && endpoint.Port==PanelServer.Port)return false;
             }
          }
          return true;
       }catch{return false;}
    }
    internal static string Status(string dir) {bool keep;return Status(dir,out keep);}
    static string Status(string dir,out bool keep) {
       keep=false;
       // Resolve the complete grant for every sensitive operation. A time stamp
       // can invalidate a batch early, but cannot grant access by itself.
       try{
          string p=Record(dir);
          if(!File.Exists(p))return "install";
          var reader=new System.Web.Script.Serialization.JavaScriptSerializer{MaxJsonLength=2500000,RecursionLimit=30};
          var j=reader.Deserialize<Json>(Codec.Read(p,2300000));
          if(Child(Child(j,"package"),"manifest").Str("id")!=Island.Id)return "install";
          if(!j.Flag("enabled") || j.Flag("status_page_disabled") || j.Flag("market_revoked"))return "enable";
          if(!ScriptMatches(j))return "install";
          keep=Child(j,"values").Str("compact")=="keep";
          var action=Child(Child(j,"source_grant"),"LoopbackActions");
          object raw,bearer;
          if(action.Str("url")!="http://127.0.0.1:"+PanelServer.Port+"/pianai/status"
              || !action.TryGetValue("bearer",out bearer) || !(bearer is bool) || (bool)bearer
              || !action.TryGetValue("sources",out raw))return "grant";
          var sources=raw as System.Collections.IList;
          if(sources==null || sources.Count!=1)return "grant";
          var target=sources[0] as Json;
          return target.Str("key")=="control" && target.Str("path")=="/pianai/action"?"ready":"grant";
       }catch{return "enable";}
    }
    internal static HostPrefs Read(string dir) {
       var p=new HostPrefs();p.Plugin=Status(dir,out p.Keep);
       try {
          foreach(string s in Codec.Read(Path.Combine(dir,"settings.txt"),1024*1024).Split('\n')){
            var t=s.Trim();
            if(t=="notifications=0")p.Alerts=false;
            if(t=="hide_fullscreen=0")p.FullScreen=false;
            if(t=="browser_minimal=1")p.browser=true;
            if(t=="avoid_browsers=0")p.avoid=false;
            if(t.StartsWith("notification_preview=",StringComparison.Ordinal))p.Preview=t=="notification_preview=1";
          }
       }catch{p.Alerts=false;p.Preview=false;}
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
    static string Revision(string file){
       var info=new FileInfo(file);
       if(!info.Exists || info.Length<1)return "";
       return info.CreationTimeUtc.Ticks+"-"+info.LastWriteTimeUtc.Ticks+"-"+info.Length;
    }
    internal string Generation(string directory){
       try{
          string grant=Revision(HostPrefs.Record(directory)),auth=Revision(path);
          return grant.Length==0||auth.Length==0?"":grant+"/"+auth;
       }catch{return "";}
    }
    Json Credential(){
       try{
         var k=Codec.Parse(Codec.Read(path,16384));
         int port=k.Int("port");string token=k.Str("token");
         if(k.Int("version")!=1||k.Str("host")!="127.0.0.1"||k.Str("source")!=Id||port<1||port>65535||token.Length<12||token.Length>1024)return null;
         return k;
       }catch{return null;}
    }
    internal bool CredentialValid {get{return Credential()!=null;}}
    // Status only. Neither the local notice queue nor its sidebar is used.
    internal Json Status(){
       try{
         var link=Credential();if(link==null)return null;
         int port=link.Int("port");string token=link.Str("token");
         using(var client=new TcpClient(AddressFamily.InterNetwork)){
           client.NoDelay=true;client.SendTimeout=700;client.ReceiveTimeout=850;
           var attempt=client.BeginConnect(IPAddress.Loopback,port,null,null);
           using(var wait=attempt.AsyncWaitHandle){if(!wait.WaitOne(400))return null;client.EndConnect(attempt);}
           if(!verify(client))return null;
           using(var stream=client.GetStream()){
              var current=Credential();
              if(current.Int("port")!=port||current.Str("token")!=token)return null;
              Wire.Send(stream,Codec.Pack(new{version=1,source=Id,token=token,method="status"})+"\n");
              return Codec.Parse(Wire.Line(stream,128*1024));
           }
         }
       }catch{return null;}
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
                   if(first=="GET /pianai/status HTTP/1.1" && size==0){
                      var projection=reply("status");
                      if(!peer(c)){Respond(s,403,null);continue;}
                      Respond(s,200,projection);continue;
                   }
                   if(first!="POST /pianai/action HTTP/1.1" || size<=0 || type!="application/json"){Respond(s,400,null);continue;}
                   byte[] raw=new byte[size];int off=0;
                   while(off<size){int n=s.Read(raw,off,size-off);if(n<=0)throw new EndOfStreamException();off+=n;}
                   Json args=Codec.Parse(Encoding.UTF8.GetString(raw));string cmd=args.Str("command");
                   if(cmd=="dismiss" && args.Count==2 && System.Text.RegularExpressions.Regex.IsMatch(args.Str("serial"),@"\A[a-f0-9]{32}\z")){
                      cmd+=":"+args.Str("serial");
                   }else if(args.Count!=1 || (cmd!="test"&&cmd!="setup"&&cmd!="resume"&&cmd!="pause")){Respond(s,400,null);continue;}
                   var response=reply(cmd);
                   Respond(s,response==null?403:200,response);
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
