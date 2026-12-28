using System;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
namespace PianAi {
 internal sealed class QuickText:FrameworkElement {
    static readonly Typeface Face=new Typeface(new FontFamily("Microsoft YaHei UI"),FontStyles.Normal,FontWeights.Medium,FontStretches.Normal);
    static readonly SolidColorBrush BackgroundInk=new SolidColorBrush(Color.FromArgb(248,26,24,32));
    static readonly Pen Edge=new Pen(new SolidColorBrush(Color.FromArgb(144,141,126,167)),1);
    FormattedText content;
    internal void Layout(string value,double scale,double limit){
       content=new FormattedText(value,CultureInfo.CurrentUICulture,FlowDirection.LeftToRight,Face,13.5,Brushes.White,scale);
       Width=Math.Min(Math.Max(54,Math.Ceiling(content.WidthIncludingTrailingWhitespace)+30),Math.Max(54,limit));
       Height=32;
       content.MaxTextWidth=Width-28;content.MaxLineCount=1;
       content.Trimming=TextTrimming.CharacterEllipsis;content.TextAlignment=TextAlignment.Center;
       InvalidateVisual();
    }
    internal void Forget(){content=null;InvalidateVisual();}
    protected override void OnRender(DrawingContext dc){
       if(content==null)return;
       dc.DrawRoundedRectangle(BackgroundInk,Edge,new Rect(.5,.5,Width-1,Height-1),15.5,15.5);
       dc.DrawText(content,new Point(14,(Height-content.Height)/2));
    }
 }
 internal sealed class QuickStrip:IDisposable {
    [DllImport("user32.dll",EntryPoint="SetWindowLongPtrW",SetLastError=true)]
    static extern IntPtr SetStyle(IntPtr w,int index,IntPtr val);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int width,int height,uint flags);
    [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr h,uint affinity);
    const long SafeStyle=0x08000000L|0x00000080L|0x00000020L;
    readonly Service provider;
    readonly DispatcherTimer tick;
    readonly Stopwatch clock=Stopwatch.StartNew();
    Window view;
    QuickText text;
    IntPtr handle;
    QuickFrame frame;
    string renderedId;
    bool generic,working,closed;
    double lastScale;
    long nextAuth,validUntil;
    internal bool Visible{get{return view!=null && view.IsVisible;}}
    internal bool Safe{get{return handle!=IntPtr.Zero && (QuickDock.GetStyle(handle,-20).ToInt64()&SafeStyle)==SafeStyle;}}
    internal QuickStrip(Service svc){
       provider=svc;
       tick=new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(110)};
       tick.Tick+=Pulse;tick.Start();
    }
    void Open(){
       text=new QuickText{IsHitTestVisible=false,Focusable=false};
       view=new Window{Content=text,WindowStyle=WindowStyle.None,AllowsTransparency=true,
             Background=Brushes.Transparent,ShowActivated=false,ShowInTaskbar=false,Focusable=false,
             Topmost=true,ResizeMode=ResizeMode.NoResize,IsHitTestVisible=false,Opacity=0,
             WindowStartupLocation=WindowStartupLocation.Manual,Width=54,Height=32};
       handle=new WindowInteropHelper(view).EnsureHandle();
       SetStyle(handle,-20,new IntPtr(QuickDock.GetStyle(handle,-20).ToInt64()|SafeStyle));
       SetWindowDisplayAffinity(handle,0x11);
    }
    void Hide(){
       if(Visible)view.Hide();
       if(renderedId!=null && text!=null)text.Forget();
       renderedId=null;
    }
    void Clear(){Hide();frame=null;nextAuth=validUntil=0;}
    void Paint(QuickDock.Anchor a){
       if(a==null || a.Full || (frame.CanYield && !a.Small)){Hide();return;}
       if(view==null)Open();
       if(!Safe){Hide();return;}
       bool neutral=frame.Text=="新消息";
       if(frame.Id!=renderedId || neutral!=generic || lastScale!=a.Scale){
          text.Layout(frame.Text,a.Scale,Math.Min(368,a.ScreenBox.Width/a.Scale-24));
          view.Width=text.Width;view.Height=text.Height;
          renderedId=frame.Id;generic=neutral;lastScale=a.Scale;
       }
       var width=(int)Math.Ceiling(text.Width*a.Scale);var height=(int)Math.Ceiling(text.Height*a.Scale);
       var pt=QuickDock.Place(a.Bounds,a.ScreenBox,width,height,(int)Math.Ceiling(a.Scale*6));
       if(!Visible){view.Opacity=0;view.Show();}
       if(!Safe || !SetWindowPos(handle,new IntPtr(-1),pt.X,pt.Y,width,height,0x0010|0x0200)){
          Hide();return;
       }
       view.Opacity=1;
    }
    async void Pulse(object sender,EventArgs e){
       if(closed)return;
       try{
          long now=clock.ElapsedMilliseconds;
          if(!provider.WantsQuick()){if(frame!=null || Visible)Clear();return;}
          if(frame!=null && (now>=validUntil || !provider.StillValid(frame)))Clear();
          if(!working && now>=nextAuth){
             working=true;
             QuickFrame update;
             try{update=await Task.Run(()=>provider.LocalFrame());}
             finally{working=false;}
             if(closed)return;
             if(!provider.StillValid(update)){Clear();nextAuth=clock.ElapsedMilliseconds+380;return;}
             frame=update;validUntil=clock.ElapsedMilliseconds+1100;nextAuth=clock.ElapsedMilliseconds+410;
          }
          if(frame!=null && !closed && provider.StillValid(frame))Paint(QuickDock.Find());
       }catch{Clear();nextAuth=clock.ElapsedMilliseconds+500;}
    }
    public void Dispose(){
       if(closed)return;closed=true;
       tick.Stop();tick.Tick-=Pulse;Clear();if(view!=null)view.Close();
    }
 }
}
