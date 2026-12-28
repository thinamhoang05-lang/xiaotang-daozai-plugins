using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using AccessApi;
namespace PianAi {
 internal sealed partial class WechatReader {
    internal Func<bool> PreviewAllowed;
    static readonly Regex field=new Regex(@"(^|[._-])(preview|summary|snippet|message_text|msg_content|last_msg|last_message|digest|brief|session_content)([._-]|$)",RegexOptions.CultureInvariant|RegexOptions.IgnoreCase);
    static bool Extra(Reading row,string who,Func<string> read,bool body){
       try{return MatchRules.Supplement(row,who,read(),body);}
       catch(COMException){}catch(InvalidCastException){}catch(NotSupportedException){}catch(InvalidComObjectException){}
       return false;
    }
    static string ValueOf(IUIAutomationElement cell){
       IUIAutomationValuePattern pattern=null;
       try{
          pattern=cell.GetCurrentPattern(10002) as IUIAutomationValuePattern;
          return pattern==null ? "" : pattern.CurrentValue;
       }finally{Release(pattern);}
    }
    // Only direct, named preview text under this exact session cell.
    // Do not fall back to a conversation window, a sibling, or a screen image.
    string ChildPreview(IUIAutomationElement cell,int pid){
       IUIAutomationCondition type=null;
       IUIAutomationElementArray items=null;
       try{
          type=api.CreatePropertyCondition(30003,50020);
          items=cell.FindAll(TreeScope.TreeScope_Children,type);
          if(items==null || items.Length>16)return "";
          string only=null;
          for(int i=0;i<items.Length;i++){
             IUIAutomationElement part=null;
             try{
                part=items.GetElement(i);
                if(part==null || part.CurrentProcessId!=pid || part.CurrentControlType!=50020)continue;
                string key=part.CurrentAutomationId??"";
                if(!field.IsMatch(key))continue;
                string val=part.CurrentName;
                if(part.CurrentProcessId!=pid || key!=part.CurrentAutomationId)return "";
                if(!String.IsNullOrWhiteSpace(val)){
                   if(only!=null && val!=only)return "";
                   only=val;
                }
             }finally{Release(part);}
          }
          return only??"";
       }finally{Release(items);Release(type);}
    }
    Reading ReadCell(IUIAutomationElement cell,int pid,string who,string id,string label,string help,Func<bool> active){
       var row=MatchRules.Row(who,id,label,help);
       if(row==null || row.Count<=0 || !MatchRules.Placeholder(row.Brief) ||
          PreviewAllowed==null || !PreviewAllowed())return row;
       int[] before=cell.GetRuntimeId();
       if(before==null || before.Length<2)return row;
       if(!Extra(row,who,()=>cell.CurrentItemStatus,false) &&
          !Extra(row,who,()=>((IUIAutomationElement6)cell).CurrentFullDescription,false) &&
          !Extra(row,who,()=>ValueOf(cell),true))
          Extra(row,who,()=>ChildPreview(cell,pid),true);
       // Qt can populate the accessible label between two property reads.
       // Discard supplemental text on that boundary, not the valid tray link.
       string after=cell.CurrentName,afterHelp=cell.CurrentHelpText;
       if((active!=null && !active()) || cell.CurrentProcessId!=pid ||
          !SameId(before,cell.GetRuntimeId()) || cell.CurrentAutomationId!=id ||
          cell.CurrentClassName!="mmui::ChatSessionCell")return null;
       if(after!=label || afterHelp!=help || !PreviewAllowed())
          return MatchRules.Row(who,id,after,afterHelp);
       return row;
    }
 }
}
