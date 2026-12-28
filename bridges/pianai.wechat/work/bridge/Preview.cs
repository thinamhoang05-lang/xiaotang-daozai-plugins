using System;
using System.Linq;
using System.Text.RegularExpressions;
namespace PianAi {
 internal static partial class MatchRules {
    internal static bool Placeholder(string s){
       switch((s??"").Trim()){
          case "新消息":case "[新消息]":case "收到一条新消息":case "你收到一条新消息":
          case "你收到了一条新消息":case "你收到了一条消息":case "你收到一条消息":
          case "收到一条消息":case "收到一条微信消息":case "有一条新消息":return true;
          default:return false;
       }
    }
    internal static bool HasText(string s){return !String.IsNullOrWhiteSpace(s) && !Placeholder(s);}
    static readonly Regex labelled=new Regex(@"^(?:最新消息|消息预览|消息内容|消息摘要|最后一条消息|Preview|Message)\s*[:：]\s*(.+)$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static readonly Regex hints=new Regex(@"^(?:双击|右键|按下|按空格|单击|点击打开|已选中|未选中|会话列表|选中项|列表项|Double[- ]click|Press |Click |未显示消息内容|消息内容已隐藏|内容已隐藏)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    // Only a verified session row is eligible. Never use a name, clock,
    // counter, draft or an ambiguous collection of strings as a preview.
    internal static bool Supplement(Reading row,string who,string value,bool previewField){
       if(row==null || row.Count<=0 || !Placeholder(row.Brief) || String.IsNullOrWhiteSpace(value) || value.Length>8192)return false;
       var lines=value.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries).Select(v=>v.Trim()).ToArray();
       if(lines.Length>20)return false;
       bool structured=previewField || lines.Contains(who);
       string content=null;
       foreach(var line in lines){
          if(line==who || line=="" || filler.Contains(line) || stamp.IsMatch(line) || Placeholder(line))continue;
          int count=Badge(line);
          if(count!=0){if(count!=row.Count)return false;structured=true;continue;}
          string item=line;
          var tagged=pieces.Match(item);
          if(tagged.Success){
             if(tagged.Groups["n"].Value!=row.Count.ToString())return false;
             item=tagged.Groups["text"].Value.Trim();structured=true;
          }
          var named=labelled.Match(item);
          if(named.Success){item=named.Groups[1].Value.Trim();structured=true;}
          if(item==who || item=="" || Placeholder(item) || filler.Contains(item) || stamp.IsMatch(item) || Badge(item)!=0)continue;
          if(hints.IsMatch(item) || (content!=null && content!=item))return false;
          content=item;
       }
       if(!structured || !HasText(content))return false;
       var safe=Summarize(content);
       if(!HasText(safe))return false;
       row.Brief=safe;return true;
    }
 }
}
