using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Net;
using System.Linq;
using Kadr;
class Smoke {
 [STAThread] public static int Main(){
  try{
   var app=new Application();
   var ui=new MainUI(new Vault(Path.GetFullPath("testing/launch")),new Data());
   if(ui.E<TextBlock>("Heading").Text!="Новая публикация")throw new Exception("Startup");
   foreach(string key in new[]{"QueueNav","CalendarNav","HistoryNav","SetupNav","CreateNav","AccountsNav"}){
    ui.E<Button>(key).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    Console.WriteLine(key+" => "+ui.E<TextBlock>("Heading").Text);
   }
   ui.E<Button>("Connect").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
   if(ui.E<Border>("Notice").Visibility!=Visibility.Visible)throw new Exception("Missing input validation");
   ui.E<Button>("CloseNotice").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
   var r=ui.Root;var size=new Size(1210,875);r.Measure(size);r.Arrange(new Rect(size));r.UpdateLayout();
   var target=new RenderTargetBitmap(1210,875,96,96,PixelFormats.Pbgra32);
   target.Render(r);var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(target));
   using(var outp=File.Create("testing/launch.png"))enc.Save(outp);
   Console.WriteLine("PASS release UI "+typeof(MainUI).Assembly.Location);
   return 0;
  }catch(Exception e){Console.WriteLine(e);return 1;}
 }
}
