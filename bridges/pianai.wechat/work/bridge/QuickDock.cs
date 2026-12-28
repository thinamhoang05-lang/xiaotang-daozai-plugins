using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Drawing;
using System.Windows.Forms;
namespace PianAi {
 // Only measure the verified island's public window bounds. Never capture pixels,
 // titles, browser tabs or the contents of any other window.
 internal static class QuickDock {
    internal delegate bool Callback(IntPtr w,IntPtr arg);
    [DllImport("user32.dll")] static extern bool EnumThreadWindows(int id,Callback action,IntPtr context);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr w);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr w);
    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr w);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr w,out int pid);
    [DllImport("user32.dll",EntryPoint="GetWindowLongPtrW")] internal static extern IntPtr GetStyle(IntPtr w,int index);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr w,StringBuilder b,int max);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr w,out Box rect);
    [DllImport("user32.dll")] static extern int GetWindowRgnBox(IntPtr w,out Box rect);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr w);
    [StructLayout(LayoutKind.Sequential)] struct Box {
       public int x,y,r,b;
       public Rectangle Rect(){return Rectangle.FromLTRB(x,y,r,b);}
    }
    internal sealed class Anchor {
       internal Rectangle Bounds,ScreenBox;
       internal double Scale;
       internal bool Full,Small;
    }
    static string ClassOf(IntPtr w){
       var b=new StringBuilder(120);return GetClassName(w,b,b.Capacity)==0?"":b.ToString();
    }
    internal static bool Covers(Rectangle fg,Rectangle screen){
       return fg.Width>0 && fg.Height>0 && fg.Left<=screen.Left+1 && fg.Top<=screen.Top+1 &&
              fg.Right>=screen.Right-1 && fg.Bottom>=screen.Bottom-1;
    }
    static bool FullScreen(Rectangle screen){
       IntPtr w=GetForegroundWindow();Box box;
       if(w==IntPtr.Zero || w==GetShellWindow() || IsIconic(w))return false;
       string cls=ClassOf(w);
       if(cls=="WorkerW" || cls=="Progman" || cls=="Shell_TrayWnd")return false;
       if(IsZoomed(w) && (GetStyle(w,-16).ToInt64() & 0x00c00000L)!=0)return false;
       return GetWindowRect(w,out box) && Covers(box.Rect(),screen);
    }
    internal static Point Place(Rectangle island,Rectangle screen,int width,int height,int pad){
       int x=island.Left+(island.Width-width)/2,y=island.Bottom+pad;
       if(island.Height>island.Width*2){
          x=island.Left<screen.Left+screen.Width/2?island.Right+pad:island.Left-pad-width;
          y=island.Top+(island.Height-height)/2;
       }else if(y+height>screen.Bottom-pad)y=island.Top-pad-height;
       return new Point(Math.Max(screen.Left+pad,Math.Min(x,screen.Right-pad-width)),
                        Math.Max(screen.Top+pad,Math.Min(y,screen.Bottom-pad-height)));
    }
    static Anchor Measure(int pid,IntPtr w){
       int owner;
       if(GetWindowThreadProcessId(w,out owner)==0 || owner!=pid || !IsWindowVisible(w) || IsIconic(w))return null;
       long ex=GetStyle(w,-20).ToInt64();
       if((ex&0x08000008)!=0x08000008 || ClassOf(w)!="Window Class")return null;
       Box outer,shape;
       if(!GetWindowRect(w,out outer) || GetWindowRgnBox(w,out shape)<=1)return null;
       var r=shape.Rect();r.Offset(outer.x,outer.y);
       double scale=Math.Max(1.0,GetDpiForWindow(w)/96.0);
       if(r.Width<=0 || r.Height<=0 || Math.Max(r.Width,r.Height)<20 ||
          Math.Min(r.Width,r.Height)>105*scale)return null;
       var screen=Screen.FromHandle(w).Bounds;
       if(!screen.IntersectsWith(r))return null;
       return new Anchor{Scale=scale,ScreenBox=screen,Bounds=r,
              Small=Math.Min(r.Width,r.Height)<18*scale,Full=FullScreen(screen)};
    }
    static IntPtr previous;
    static int previousPid;
    internal static Anchor Find(){
       try{
          if(previous!=IntPtr.Zero && LocalPeer.IsIsland(previousPid)){
             var prior=Measure(previousPid,previous);
             if(prior!=null)return prior;
          }
          previous=IntPtr.Zero;
          Anchor best=null;
          foreach(var p in Process.GetProcessesByName("daozai"))using(p){
             if(!LocalPeer.IsIsland(p.Id))continue;
             foreach(ProcessThread t in p.Threads)using(t){
                EnumThreadWindows(t.Id,(w,arg)=>{
                   try{
                      var a=Measure(p.Id,w);
                      if(a!=null && (best==null || a.Bounds.Width*a.Bounds.Height>best.Bounds.Width*best.Bounds.Height)){
                         previous=w;previousPid=p.Id;best=a;
                      }
                   }catch{}
                   return true;
                },IntPtr.Zero);
             }
          }
          return best;
       }catch{return null;}
    }
 }
}
