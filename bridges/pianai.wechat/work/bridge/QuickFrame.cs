using System;
namespace PianAi {
 // An in-process frame, never sent over HTTP or written to a file.
 internal sealed class QuickFrame {
    internal string Id,Text;
    internal long Age;
    internal bool CanYield;
    internal static bool Regular(long at,long before){
       return before>=0 && at-before>=1500 && at-before<=8000;
    }
    internal static bool CanHandOff(long now,long opened,long readAt,bool regular) {
       return regular && readAt>=opened && now>=readAt+400 && now-readAt<8000 && now-opened>=900;
    }
 }
 internal sealed partial class Service {
    long lastPanel=-1,lastLineRead=-1;
    bool frequent;
    void PanelArrived(){
       long now=watch.ElapsedMilliseconds;
       if(lastPanel<0 || now-lastPanel>=1500){
          frequent=QuickFrame.Regular(now,lastPanel);
          lastPanel=now;
       }
    }
    // The transient view has its own access checks. A successful local
    // draw must never be counted as a read by Daozai.
    internal bool WantsQuick(){
       lock(gate){
          return !stop && !locked && settings.Quick && settings.Active && state.Bound &&
                 state.Host && state.Serving && latest.Visible &&
                 (latest.Demo || state.Phase=="ready" || state.Phase=="toast");
       }
    }
    internal QuickFrame LocalFrame(){
       try{
          string rev,id; int ep;
          lock(gate){
             if(!WantsQuick())return null;
             rev=latest.Revision;id=latest.Serial;ep=epoch;
          }
          bool? before=Authorize(ep,rev);
          if(!before.HasValue || !HostPrefs.CanDisplay(directory))return null;
          var live=host.Status();
          if(!live.Flag("ok"))return null;
          lock(gate){
             if(!WantsQuick() || id!=latest.Serial || ep!=epoch || rev!=latest.Revision)return null;
             bool? enabled=Authorize(ep,rev);
             if(!enabled.HasValue || !HostPrefs.CanDisplay(directory))return null;
             // A cached false from the slower diagnostics poll must not erase
             // a new, freshly authorized line after the preview switch is restored.
             bool allowed=before.Value && enabled.Value && live.Flag("preview");
             if(settings.Preview)state.HostPreview=allowed;
             if(!allowed)latest.ForgetText();
             long now=watch.ElapsedMilliseconds;
             latest.Tick(now);
             if(!latest.Visible)return null;
             return new QuickFrame{
                Id=id,Text=String.IsNullOrWhiteSpace(latest.Text)?"新消息":latest.Text,
                Age=Math.Max(0,now-latest.Opened),
                CanYield=QuickFrame.CanHandOff(now,latest.Opened,lastLineRead,frequent)
             };
          }
       }catch{return null;}
    }
    internal bool StillValid(QuickFrame frame){
       lock(gate){
          return frame!=null && WantsQuick() && latest.Serial==frame.Id &&
                 (frame.Text=="新消息" ? String.IsNullOrEmpty(latest.Text) || latest.Text=="新消息" :
                  state.Preview && state.HostPreview && latest.Text==frame.Text);
       }
    }
 }
}
