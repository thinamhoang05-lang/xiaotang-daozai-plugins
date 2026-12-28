using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.IO;
namespace PianAi {
 internal static class RenderUI {
    internal static void Run(SettingsUI ui){
       var w=ui.Win;var root=(FrameworkElement)w.Content;
       foreach(var label in new[]{"entry","running","narrow","permission","paused","tray","tray-narrow","linked","linked-narrow","failed","waiting","empty","empty-narrow","minimized","minimized-narrow"}){
          bool full=label!="entry";
          var state=new State{Phase=label=="paused"?"paused":full?"ready":"first",Bound=full,Active=full && label!="paused",Host=full,Plugin=full?"ready":"install",Serving=true,Fullscreen=!full,ListReady=full,ToastAllowed=label!="permission",HostPreview=full};
          if(label.StartsWith("tray")){state.Phase="unavailable";state.TrayHidden=true;state.ListReady=false;}
          if(label.StartsWith("empty")){state.Phase="system";state.EmptyMain=true;state.ListReady=false;}
          if(label=="running"||label=="narrow"||label=="failed")state.Anchored=true;
          if(label.StartsWith("linked")){state.Anchored=state.Linked=state.InTray=state.Hidden=true;state.AcknowledgedMs=187;}
          if(label=="failed")state.DeliveryFailed=true;
          if(label=="waiting"){state.Phase="waiting";state.ListReady=false;}
          if(label.StartsWith("minimized")){state.Anchored=state.Linked=state.Hidden=true;state.InTray=false;}
          ui.Update(state);
          string headline=((System.Windows.Controls.TextBlock)w.FindName("Headline")).Text;
          if(label.StartsWith("minimized") && !headline.StartsWith("最小化中"))throw new Exception("minimized text");
          if(label.StartsWith("linked")!=headline.StartsWith("托盘中"))throw new Exception("wrong tray text");
          var receipt=(System.Windows.Controls.TextBlock)w.FindName("Receipt");
          if((label.StartsWith("linked")||label=="failed")!=(receipt.Visibility==Visibility.Visible))throw new Exception("receipt");
          bool canOpen=label.StartsWith("empty")||label.StartsWith("tray");
          if(canOpen!=(((FrameworkElement)w.FindName("RecoverTray")).Visibility==Visibility.Visible))throw new Exception("wrong reconnect visibility");
          if(full)((System.Windows.Controls.TextBlock)w.FindName("Hint")).Text="已选 1 位联系人，输入新备注即可更换";
          int width=label.EndsWith("narrow")?438:544,height=label.EndsWith("narrow")?600:762;
          root.Width=width-18;root.Height=height-18;root.Measure(new Size(width,height));root.Arrange(new Rect(0,0,width,height));root.UpdateLayout();
          var scale=label=="running"?1.5:1.0;
          var target=new RenderTargetBitmap((int)(width*scale),(int)(height*scale),96*scale,96*scale,PixelFormats.Pbgra32);
          target.Render(root);var codec=new PngBitmapEncoder();codec.Frames.Add(BitmapFrame.Create(target));
          using(var s=File.Create("tmp/"+label+".png"))codec.Save(s);
          var page=(System.Windows.Controls.ScrollViewer)w.FindName("Page");
          if(page.ScrollableWidth>0)throw new Exception("Horizontal overflow");
          Console.WriteLine("{0}: scroll {1} viewport {2} overflowX {3}",label,page.ScrollableHeight,page.ViewportHeight,page.ScrollableWidth);
       }
    }
 }
}
