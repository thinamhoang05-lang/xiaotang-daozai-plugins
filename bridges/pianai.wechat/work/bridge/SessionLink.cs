using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using AccessApi;

namespace PianAi {
 // A Qt main window can stop enumerating its children when it moves to the
 // notification area. A live reference to the exact row may still be valid.
 // Keep an element, never an old name, preview or unread count as a reading.
 internal sealed partial class WechatReader {
    IUIAutomationElement linkedCell;
    IntPtr linkedWindow;
    int linkedPid;
    long linkedStart;
    int[] linkedRootId,linkedCellId;
    long linkAt;
    bool LinkGrace(){return linkedCell!=null && Stopwatch.GetTimestamp()-linkAt<2*Stopwatch.Frequency;}

    void DropLink(){
       var old=linkedCell;
       linkedCell=null;linkedWindow=IntPtr.Zero;linkedPid=0;linkedStart=0;
       linkedRootId=linkedCellId=null;
       Release(old);
    }
    // The caller owns the cell unless this method explicitly transfers it.
    void Link(IntPtr w,IUIAutomationElement root,ref IUIAutomationElement cell){
       try{
          int pid;
          if(GetWindowThreadProcessId(w,out pid)==0 || pid<=0 || root.CurrentProcessId!=pid
              || cell.CurrentProcessId!=pid)return;
          int[] windowId=root.GetRuntimeId(),rowId=cell.GetRuntimeId();
          if(windowId==null || rowId==null || windowId.Length<2 || rowId.Length<2)return;
          long start;
          using(var p=Process.GetProcessById(pid)){
             if(p.SessionId!=OwnSession || p.HasExited)return;
             start=p.StartTime.ToUniversalTime().Ticks;
          }
          DropLink();
          linkedWindow=w;linkedPid=pid;linkedStart=start;linkedRootId=windowId;linkedCellId=rowId;
          linkedCell=cell;cell=null;linkAt=Stopwatch.GetTimestamp();
       }catch(COMException){}catch(InvalidOperationException){}catch(ArgumentException){}
        catch(System.ComponentModel.Win32Exception){}
    }
    static bool SameId(int[] wanted,int[] now){
       return wanted!=null && now!=null && wanted.SequenceEqual(now);
    }
    bool LinkedIdentity(IntPtr w,IUIAutomationElement root,string id){
       int pid;
       return w!=IntPtr.Zero && w==linkedWindow && linkedCell!=null &&
              GetWindowThreadProcessId(w,out pid)!=0 && pid==linkedPid &&
              (!IsWindowVisible(w) || IsIconic(w)) &&
              root.CurrentProcessId==pid && root.CurrentClassName=="mmui::MainWindow" &&
              SameId(linkedRootId,root.GetRuntimeId()) &&
              linkedCell.CurrentProcessId==pid && linkedCell.CurrentClassName=="mmui::ChatSessionCell" &&
              SameId(linkedCellId,linkedCell.GetRuntimeId()) && linkedCell.CurrentAutomationId==id;
    }
    // Only for the same signed process and a single main window after the
    // normal scan found neither a session list nor a competing row.
    bool TryLinked(IntPtr w,string who,Func<bool> active,ChatSnapshot snap){
       if(linkedCell==null || w==IntPtr.Zero || w!=linkedWindow || (active!=null && !active()))return false;
       IUIAutomationElement root=null;
       try{
          string id="session_item_"+who;
          using(var p=Process.GetProcessById(linkedPid)){
             if(p.HasExited || p.SessionId!=OwnSession || p.StartTime.ToUniversalTime().Ticks!=linkedStart)return false;
             root=api.ElementFromHandle(w);
             if(root==null || !LinkedIdentity(w,root,id) || (active!=null && !active()))return false;
             string label=linkedCell.CurrentName,help=linkedCell.CurrentHelpText;
             if(p.HasExited || !LinkedIdentity(w,root,id) || (active!=null && !active()))return false;
             var reading=ReadCell(linkedCell,linkedPid,who,id,label,help,active);
             if(p.HasExited || !LinkedIdentity(w,root,id) || (active!=null && !active()))return false;
             if(reading==null){
                // A redraw can briefly leave an empty Name. Keep the verified
                // COM reference for at most two seconds, never its old content.
                if(!LinkGrace() || !String.IsNullOrWhiteSpace(linkedCell.CurrentName))return false;
                snap.Phase="silent";snap.Handle=w;snap.Hidden=true;
                snap.Anchored=snap.Linked=true;snap.TrayWindow=IntPtr.Zero;
                return true;
             }
             snap.Phase="ready";snap.Row=reading;snap.Handle=w;snap.Hidden=true;snap.InTray=!IsWindowVisible(w);
             linkAt=Stopwatch.GetTimestamp();snap.Anchored=snap.Linked=true;snap.TrayWindow=IntPtr.Zero;
             return true;
          }
       }catch(COMException){}catch(InvalidOperationException){}catch(ArgumentException){}
        catch(System.ComponentModel.Win32Exception){}catch(InvalidComObjectException){}
       finally{Release(root);}
       return false;
    }
    internal void Clear(){
       DropLink();matchedWindow=IntPtr.Zero;
       Release(api);api=null;
    }
 }
}
