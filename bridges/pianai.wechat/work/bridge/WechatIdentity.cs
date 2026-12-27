using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;
namespace PianAi {
 // This verifier consumes application metadata only. A notification title or body
 // must never be requested until the exact Windows app identity has been resolved.
 internal static class WechatIdentity {
    const string Publisher="Tencent Technology (Shenzhen) Company Limited";
    static readonly Guid Authenticode=new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");
    static readonly Regex IdCharacters=new Regex(@"\A[A-Za-z0-9_.!{}-]{1,128}\z",RegexOptions.CultureInvariant);
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    struct FileData {
       internal uint Size;
       internal IntPtr FilePath,Handle,Subject;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct TrustData {
       internal uint Size;
       internal IntPtr Policy,Client;
       internal uint UI,Revocation,Kind;
       internal IntPtr File;
       internal uint StateAction;
       internal IntPtr State,URL;
       internal uint Flags,UIContext;
       internal IntPtr SignatureSettings;
    }
    [DllImport("wintrust.dll", ExactSpelling=true)]
    static extern int WinVerifyTrust(IntPtr hwnd,ref Guid action,ref TrustData request);
    static bool SignedByTencent(string path){
       IntPtr name=IntPtr.Zero, pointer=IntPtr.Zero;
       try {
          using(var file=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
             name=Marshal.StringToCoTaskMemUni(path);
             var item=new FileData {Size=(uint)Marshal.SizeOf(typeof(FileData)),FilePath=name,Handle=file.SafeFileHandle.DangerousGetHandle()};
             pointer=Marshal.AllocHGlobal((int)item.Size);
             Marshal.StructureToPtr(item,pointer,false);
             // WTD_UI_NONE, WTD_CHOICE_FILE, WTD_CACHE_ONLY_URL_RETRIEVAL.
             // Use the Windows Authenticode policy with a pinned file handle, offline.
             var query=new TrustData{Size=(uint)Marshal.SizeOf(typeof(TrustData)),UI=2,Kind=1,File=pointer,Flags=0x1000};
             Guid action=Authenticode;
             if(WinVerifyTrust(new IntPtr(-1),ref action,ref query)!=0)return false;
             using(var signer=new X509Certificate2(X509Certificate.CreateFromSignedFile(path))){
                if(!String.Equals(signer.GetNameInfo(X509NameType.SimpleName,false),Publisher,StringComparison.Ordinal))return false;
             }
             var info=FileVersionInfo.GetVersionInfo(path);
             string product=Path.GetFileNameWithoutExtension(path);
             return (info.CompanyName=="Tencent" || info.CompanyName==Publisher)
                  && String.Equals(info.ProductName,product,StringComparison.OrdinalIgnoreCase);
          }
       }catch{return false;}finally{
          if(pointer!=IntPtr.Zero)Marshal.FreeHGlobal(pointer);
          if(name!=IntPtr.Zero)Marshal.FreeCoTaskMem(name);
       }
    }
    static bool LocalClient(string path){
       if(String.IsNullOrWhiteSpace(path)||path.Length<7||path[1]!=':'||path[2]!='\\')return false;
       if(new DriveInfo(path.Substring(0,3)).DriveType!=DriveType.Fixed)return false;
       var stem=Path.GetFileName(path);
       return String.Equals(stem,"Weixin.exe",StringComparison.OrdinalIgnoreCase)
          || String.Equals(stem,"WeChat.exe",StringComparison.OrdinalIgnoreCase);
    }
    static void Free(object value){
       try{if(value!=null && Marshal.IsComObject(value))Marshal.ReleaseComObject(value);}catch{}
    }
    internal static bool IsVerified(string id) {
       if(String.IsNullOrEmpty(id)||!IdCharacters.IsMatch(id))return false;
       object shell=null,folder=null,item=null;
       try{
          shell=Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application",true));
          folder=((dynamic)shell).NameSpace("shell:AppsFolder");
          if(folder==null)return false;
          item=((dynamic)folder).ParseName(id);
          if(item==null)return false;
          string canonical=((dynamic)item).ExtendedProperty("System.AppUserModel.ID") as string;
          if(!String.Equals(canonical,id,StringComparison.Ordinal))return false;
          string path=((dynamic)item).ExtendedProperty("System.Link.TargetParsingPath") as string;
          if(!LocalClient(path))return false;
          path=Path.GetFullPath(path);
          var processes=Process.GetProcessesByName(Path.GetFileNameWithoutExtension(path));
          try{
             using(var self=Process.GetCurrentProcess()){
                foreach(var p in processes){
                   try {
                      if(p.SessionId==self.SessionId && !p.HasExited && String.Equals(Path.GetFullPath(p.MainModule.FileName),path,StringComparison.OrdinalIgnoreCase)
                         && SignedByTencent(path) && !p.HasExited)return true;
                   }catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
                }
             }
          }finally{foreach(var p in processes)p.Dispose();}
          return false;
       }catch{return false;}finally{Free(item);Free(folder);Free(shell);}
    }
    // Used only as an additional safeguard for accessibility lookups. Never
    // reuse this cache to bind a fresh Windows notification to a publisher.
    static readonly object mutex=new object();
    static readonly System.Collections.Generic.Dictionary<string,long> checkedAt=new System.Collections.Generic.Dictionary<string,long>(StringComparer.OrdinalIgnoreCase);
    static readonly Stopwatch timer=Stopwatch.StartNew();
    internal static bool CheckWindowProcess(Process p){
       try{
          string file=p.MainModule.FileName;
          if(!LocalClient(file))return false;
          long born=p.StartTime.ToUniversalTime().Ticks;
          lock(mutex){
             string key=p.Id+"|"+born+"|"+file;
             long when;
             if(checkedAt.TryGetValue(key,out when) && timer.ElapsedMilliseconds-when<30000)return true;
             if(!SignedByTencent(file)||p.HasExited)return false;
             if(checkedAt.Count>=32)checkedAt.Clear();
             checkedAt[key]=timer.ElapsedMilliseconds;return true;
          }
       }catch{return false;}
    }
 }
}
