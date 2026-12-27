using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.IO;
namespace PianAi {
 internal static class RenderUI {
    internal static void Run(SettingsUI ui){
       var w=ui.Win;var root=(FrameworkElement)w.Content;
       foreach(var label in new[]{"entry","running","narrow","permission","paused"}){
          bool full=label!="entry";
          var state=new State{Phase=label=="paused"?"paused":full?"ready":"first",Bound=full,Active=full && label!="paused",Host=full,Plugin=full?"ready":"install",Serving=true,Fullscreen=!full,ListReady=full,ToastAllowed=label!="permission",HostPreview=full};
          ui.Update(state);
          if(full)((System.Windows.Controls.TextBlock)w.FindName("Hint")).Text="已选 1 位联系人，输入新备注即可更换";
          int width=label=="narrow"?438:544,height=label=="narrow"?600:762;
          root.Width=width-18;root.Height=height-18;root.Measure(new Size(width,height));root.Arrange(new Rect(0,0,width,height));root.UpdateLayout();
          var scale=label=="running"?1.5:1.0;
          var target=new RenderTargetBitmap((int)(width*scale),(int)(height*scale),96*scale,96*scale,PixelFormats.Pbgra32);
          target.Render(root);var codec=new PngBitmapEncoder();codec.Frames.Add(BitmapFrame.Create(target));
          using(var s=File.Create("tmp/"+label+".png"))codec.Save(s);
          var page=(System.Windows.Controls.ScrollViewer)w.FindName("Page");
          Console.WriteLine("{0}: scroll {1} viewport {2} overflowX {3}",label,page.ScrollableHeight,page.ViewportHeight,page.ScrollableWidth);
       }
    }
 }
}
