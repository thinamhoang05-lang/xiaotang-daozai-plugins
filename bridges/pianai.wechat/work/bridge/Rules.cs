using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Json = System.Collections.Generic.Dictionary<string,object>;

namespace PianAi {
 internal static class Codec {
    internal static string Pack(object v){ return new JavaScriptSerializer {MaxJsonLength=150000,RecursionLimit=12}.Serialize(v); }
    internal static Json Parse(string v){ return new JavaScriptSerializer {MaxJsonLength=150000,RecursionLimit=12}.Deserialize<Json>(v); }
    internal static string Str(this Json j,string key){object v;return j!=null && j.TryGetValue(key,out v) ? v as string ?? "" : "";}
    internal static bool Flag(this Json j,string key){object v;return j!=null && j.TryGetValue(key,out v) && v is bool && (bool)v;}
    internal static int Int(this Json j,string key){object v;return j!=null && j.TryGetValue(key,out v) && v is int ? (int)v : -1;}
    internal static string Read(string path,int limit) {
       using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
          if(f.Length>limit || f.Length<1)throw new InvalidDataException();
          using(var sr=new StreamReader(f,Encoding.UTF8)) return sr.ReadToEnd();
       }
    }
 }
 internal sealed class Preferences {
    internal string Contact="";
    internal bool Active,Preview,UseToast=true,Quick=true;
    internal Preferences Copy(){return (Preferences)MemberwiseClone();}
    internal static Preferences Load(string path){
       if(!File.Exists(path))return new Preferences();
       byte[] data=Convert.FromBase64String(Codec.Read(path,8192));
       byte[] plain=ProtectedData.Unprotect(data,null,DataProtectionScope.CurrentUser);
       try{
          Json j=Codec.Parse(Encoding.UTF8.GetString(plain));
          string who=j.Str("contact");
          if(!MatchRules.Valid(who))throw new InvalidDataException();
          return new Preferences{Contact=who,Active=j.Flag("active"),Preview=j.Flag("preview"),UseToast=j.Flag("toast"),Quick=j.Flag("quick")};
       }finally{Array.Clear(plain,0,plain.Length);}
    }
    internal void Save(string path){
       if(!MatchRules.Valid(Contact))throw new ArgumentException("contact");
       byte[] plain=Encoding.UTF8.GetBytes(Codec.Pack(new{contact=Contact,active=Active,preview=Preview,toast=UseToast,quick=Quick}));
       string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
       try {
          byte[] bytes=ProtectedData.Protect(plain,null,DataProtectionScope.CurrentUser);
          File.WriteAllText(tmp,Convert.ToBase64String(bytes),new UTF8Encoding(false));
          if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);
       } finally {
          Array.Clear(plain,0,plain.Length);
          if(File.Exists(tmp))File.Delete(tmp);
       }
    }
 }
 internal sealed class Reading {
    internal int Count;
    internal string Brief="";
    internal string Stamp="";
 }
 internal static partial class MatchRules {
    static readonly Regex badge=new Regex(@"^(?:\[(?<n>[0-9]{1,5})\+?\s*条(?:未读(?:消息)?)?\]|\[(?<n>[1-9]\d{0,4})\+?\]|【(?<n>[0-9]{1,5})\+?\s*条(?:未读(?:消息)?)?】|(?:有\s*)?(?<n>[0-9]{1,5})\+?\s*条(?:未读(?:消息)?|新消息)|未读(?:消息)?[：:\s]*(?<n>[0-9]{1,5})|(?<n>[0-9]{1,5})\+?\s*unread(?: messages?)?|\[(?<n>[0-9]{1,5})\+?\s*messages?\])$",RegexOptions.CultureInvariant|RegexOptions.IgnoreCase);
    static readonly Regex stamp=new Regex(@"^(?:(?:今天|昨天|前天|周[一二三四五六日]|星期[一二三四五六日天]|Yesterday|Today)\s*)?(?:(?:上午|下午|清晨|凌晨|晚上|中午)\s*)?[0-2]?[0-9]:[0-5][0-9](?:\s*[AP]M)?$|^(?:昨天|前天|周[一二三四五六日]|星期[一二三四五六日天]|Yesterday|Today|(?:\d{4}[/.-])?\d{1,2}[/.-]\d{1,2})$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static readonly Regex pieces=new Regex(@"^\[(?<n>[1-9]\d{0,4})\+?\s*(?:条(?:未读(?:消息)?)?)?\]\s*(?<text>.+)$",RegexOptions.CultureInvariant);
    static readonly Regex invisible=new Regex(@"[\x00-\x1f\x7f-\x9f\u200B\u202A-\u202E\u2066-\u2069\uFEFF]");
    static readonly Regex codes=new Regex(@"(?:验证码|校验码|动态码|口令|登录码|取件码|verification code|one.time code|passcode|\bOTP\b)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static readonly Regex digit=new Regex(@"(?<![0-9])[0-9]{4,8}(?![0-9])");
    static readonly HashSet<string> filler=new HashSet<string>(new string[]{"已置顶","置顶","已置顶聊天","消息免打扰","免打扰","已开启免打扰","置顶聊天","Pinned","Mute Notifications","Muted","Sticky on Top"},StringComparer.OrdinalIgnoreCase);
    internal static bool Valid(string who){
       return !String.IsNullOrWhiteSpace(who) && who.Trim()==who && who.Length<=80 && !invisible.IsMatch(who);
    }
    internal static bool IsWechat(string name) {
       return String.Equals(name,"微信",StringComparison.Ordinal)||String.Equals(name,"WeChat",StringComparison.OrdinalIgnoreCase)||String.Equals(name,"Weixin",StringComparison.OrdinalIgnoreCase);
    }
    internal static string Summarize(string text){
       if(String.IsNullOrWhiteSpace(text))return "收到一条新消息";
       string s=Regex.Replace(invisible.Replace(text," "),@"\s+"," ").Trim();
       if(codes.IsMatch(s))return "收到一条含敏感信息的消息";
       s=digit.Replace(s,"••••");
       if(s.StartsWith("[草稿]")||s.StartsWith("[Draft]",StringComparison.OrdinalIgnoreCase))return "";
       if(s.Length==0)return "收到一条新消息";
       var info=new StringInfo(s);
       if(info.LengthInTextElements>90)s=info.SubstringByTextElements(0,89)+"…";
       return s;
    }
    internal static string DisplayText(string brief){
       if(String.IsNullOrWhiteSpace(brief))return "";
       string clean=Summarize(brief);
       if(clean=="收到一条含敏感信息的消息")return "含敏感信息的消息";
       if(Placeholder(clean))return "新消息";
       // Keep literals, never allow the canvas binding syntax to expand input.
       return clean.Replace("{","｛").Replace("}","｝");
    }
    internal static int Badge(string line){
       var m=badge.Match((line??"").Trim());int k;return m.Success && int.TryParse(m.Groups["n"].Value,out k)?k:0;
    }
    // Called only for an exact session_item_<contact> match. The automation ID, not the text, selects the target.
    internal static Reading Row(string who,string id,string label,string help) {
       if(!Valid(who) || id!="session_item_"+who || String.IsNullOrWhiteSpace(label)||label.Length>8192) return null;
       var lines=label.Split(new[]{'\n','\r'},StringSplitOptions.RemoveEmptyEntries).Select(s=>s.Trim()).Where(s=>s!=""&&!filler.Contains(s)).ToList();
       if(lines.Count==0)return null;
       int unread=Badge(help);
       bool sawName=false;
       if(lines[0]==who){sawName=true;lines.RemoveAt(0);}
       else if(lines.Count>1 && Badge(lines[0])>0 && lines[1]==who) {
          unread=Math.Max(unread,Badge(lines[0]));lines.RemoveRange(0,2);sawName=true;
       } else if(lines[0].StartsWith(who,StringComparison.Ordinal)){
          string mark=lines[0].Substring(who.Length).Replace("已置顶","").Replace("消息免打扰","").Trim(' ', '，', ',');
          if(mark.Length==0||Badge(mark)>0){
             unread=Math.Max(unread,Badge(mark));lines.RemoveAt(0);sawName=true;
          } else {
             var inline=lines[0].Substring(who.Length).TrimStart(' ', '，', ',');
             if(pieces.IsMatch(inline)){lines[0]=inline;sawName=true;}
          }
       }
       if(!sawName)return null;
       string time="",detail="";
       for(int i=0;i<lines.Count;i++){
          string part=lines[i];
          int n=Badge(part);
          if(n>0){unread=Math.Max(unread,n);continue;}
          var prefix=pieces.Match(part);
          if(prefix.Success && detail.Length==0){unread=Math.Max(unread,int.Parse(prefix.Groups["n"].Value));part=prefix.Groups["text"].Value;}
          if(stamp.IsMatch(part)){
             if(time!="" && detail=="")detail=time;
             time=part;continue;
          }
          if(MatchRules.Placeholder(part))continue;
          if(detail=="")detail=part;
       }
       var confirmed=new Reading{Count=unread,Brief=Summarize(detail),Stamp=time};
       if(confirmed.Count>0 && Placeholder(confirmed.Brief))
          Supplement(confirmed,who,help,false);
       return confirmed;
    }
    internal static bool Toast(string who,string app,IEnumerable<string> lines,out string text){
       text="";
       if(!Valid(who)||!IsWechat(app)||lines==null)return false;
       // Lazily inspect only the title of a non-matching toast. Do not fetch its body.
       using(var values=lines.Take(13).Where(s=>!String.IsNullOrWhiteSpace(s)).Select(s=>s.Trim()).GetEnumerator()){
          if(!values.MoveNext())return false;
          int used=1;
          if(IsWechat(values.Current)){if(!values.MoveNext())return false;used++;}
          if(!String.Equals(values.Current,who,StringComparison.Ordinal))return false;
          var detail=new List<string>();
          while(values.MoveNext()){
             if(++used>12)return false;
             detail.Add(values.Current);
          }
          if(detail.Count>1)detail.RemoveAll(s=>Placeholder(s)||Badge(s)>0);
          text=Summarize(String.Join(" ",detail));
          return text.Length>0;
       }
    }
 }
 internal sealed class ChangeFilter {
    Reading last;
    DateTime? missing;
    internal void Reset(){last=null;missing=null;}
    internal void Missing(DateTime now) {
       if(!missing.HasValue)missing=now;
    }
    internal int Delta(Reading row){return Delta(row,DateTime.Now);}
    internal int Delta(Reading row,DateTime now){
       if(row==null){Reset();return 0;}
       var before=last; last=row;
       var gap=missing;missing=null;
       if(row.Count<=0 || row.Brief.Length==0)return 0;
       if(before==null){
          // A contact previously outside the rendered list may move to its top on the very
          // first message. A fresh timestamp is required so older unread threads stay quiet.
          if(!gap.HasValue || (now-gap.Value).TotalSeconds<2)return 0;
          var time=row.Stamp.Replace("今天","").Trim();
          if(time!=now.ToString("HH:mm") && time!=now.ToString("H:mm"))return 0;
          return 1;
       }
       if(row.Count>before.Count)return Math.Min(999,row.Count-before.Count);
       if(row.Count==before.Count && row.Count>=99 && row.Brief!=before.Brief && !MatchRules.Placeholder(before.Brief))return 1;
       return 0;
    }
 }
 internal sealed class Batch {
    internal int Count;
    internal string Brief="";
    internal long Opened,Due,EventId;
    internal bool Upgrade;
 }
 internal sealed class Batcher {
    private sealed class Seen {internal string Text,Channel;internal long Until,Id;internal int Count;}
    readonly List<Seen> marks=new List<Seen>();
    Batch pending;
    long nextId,activeId,rowId,rowAt;
    int rowCount;
    string rowStamp;
    bool waiting;
    internal void LoseRow(){rowId=0;rowCount=0;rowAt=0;rowStamp=null;}
    internal void CancelPending(){pending=null;activeId=0;waiting=false;LoseRow();}
    internal long Due {get{return pending==null?long.MaxValue:pending.Due;}}
    // Row, toast and action serials are independent. An enrichment is only
    // valid for the last accepted event, and never creates a new alert.
    void Improve(long id,string brief,long now){
       if(!waiting || id==0 || id!=activeId || !MatchRules.HasText(brief))return;
       if(pending==null)pending=new Batch{EventId=id,Upgrade=true,Opened=now,Due=now};
       if(pending.EventId!=id)return;
       pending.Brief=brief;waiting=false;
       foreach(var m in marks)if(m.Id==id)m.Text=brief;
    }
    internal void Observe(Reading row,int delta,long now){
       if(row==null || row.Count<=0 || String.IsNullOrWhiteSpace(row.Brief)){LoseRow();return;}
       if(delta>0){
          var id=Add("list",row.Brief,delta,now);
          LoseRow();
          if(waiting && id!=0 && id==activeId && MatchRules.Placeholder(row.Brief)){
             rowId=id;rowCount=row.Count;rowStamp=row.Stamp;rowAt=now;
          }
          return;
       }
       if(rowId==0)return;
       if(rowId!=activeId || !waiting || row.Count!=rowCount || now<rowAt || now-rowAt>30000 ||
           (now-rowAt>2000 && !String.IsNullOrEmpty(rowStamp) && !String.IsNullOrEmpty(row.Stamp) && rowStamp!=row.Stamp)){
          LoseRow();return;
       }
       if(MatchRules.HasText(row.Brief)){Improve(rowId,row.Brief,now);LoseRow();}
    }
    internal long Add(string from,string brief,int n,long now){
       if(n<=0 || String.IsNullOrWhiteSpace(brief))return 0;
       marks.RemoveAll(x=>x.Until<now||x.Count<=0);
       foreach(var other in marks){
          if(other.Channel==from || other.Count<=0)continue;
          if(other.Text!=brief && !MatchRules.Placeholder(other.Text) && !MatchRules.Placeholder(brief))continue;
          int paired=Math.Min(n,other.Count);other.Count-=paired;n-=paired;
          if(n==0){
             if(other.Count==0 && MatchRules.Placeholder(other.Text) && MatchRules.HasText(brief))
                Improve(other.Id,brief,now);
             return other.Id;
          }
       }
       activeId=++nextId;waiting=MatchRules.Placeholder(brief);LoseRow();
       marks.Add(new Seen{Text=brief,Channel=from,Until=now+5000,Count=n,Id=activeId});
       if(marks.Count>32)marks.RemoveAt(0);
       if(pending==null || pending.Upgrade)pending=new Batch{Opened=now};
       pending.Count=Math.Min(999,pending.Count+n);
       pending.EventId=activeId;pending.Brief=brief;pending.Due=now;
       return activeId;
    }
    internal Batch Pop(long now){
       marks.RemoveAll(x=>x.Until<now || x.Count<=0);
       if(pending==null || now<pending.Due)return null;
       var b=pending;pending=null;
       if(now-b.Due>5000)return null;
       return b;
    }
    internal void Reset(){CancelPending();marks.Clear();}
 }

 // No storage, history or timer for an actual incoming message. Called only
 // while holding Service.gate. Test text expires and cannot cover a real line.
 internal sealed class MessageLine {
    internal string Serial {get;private set;}
    internal string Revision {get;private set;}
    internal string Text {get;private set;}
    internal long Opened {get;private set;}
    internal bool Demo {get;private set;}
    long waiting;
    internal bool Awaiting(long id,string revision){
       return id>0 && Visible && !Demo && Revision==revision && waiting==id;
    }
    internal bool Supply(Batch late,string revision){
       if(!Awaiting(late.EventId,revision) || !late.Upgrade || !MatchRules.HasText(late.Brief))return false;
       string safe=MatchRules.DisplayText(late.Brief);
       if(!MatchRules.HasText(safe))return false;
       Text=safe;waiting=0;return true;
    }
    internal bool Visible {get{return !String.IsNullOrEmpty(Serial);}}
    internal bool Replace(string brief,bool preview,string revision,long now,bool demo,long eventId=0){
       if(demo && Visible && !Demo)return false;
       var safe=MatchRules.DisplayText(brief);
       if(safe.Length==0 || String.IsNullOrEmpty(revision))return false;
       Demo=demo;Serial=Guid.NewGuid().ToString("N");Revision=revision;Opened=now;
       Text=preview?safe:"";
       waiting=(!demo && preview && MatchRules.Placeholder(safe))?eventId:0;
       return true;
    }
    internal void ForgetText(){Text="";waiting=0;}
    internal void Clear(){Serial=Revision=Text="";Demo=false;Opened=0;waiting=0;}
    internal void Tick(long now){if(Demo && now-Opened>=13000)Clear();}
    internal void Read(bool keep){if(!Demo){waiting=0;if(!keep)Clear();}}
    internal bool Dismiss(string serial){
       if(!Visible || Serial!=serial)return false;
       Clear();return true;
    }
 }
}
