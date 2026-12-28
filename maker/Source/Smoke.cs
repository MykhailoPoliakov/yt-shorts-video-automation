using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Net;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using Kadr;
class Smoke {
 [DllImport("dwmapi.dll")]
 static extern int DwmGetWindowAttribute(IntPtr hwnd,int attribute,out int value,int size);
 [STAThread] public static int Main(){
  try{
   var app=new Application();
   var ui=new MainUI(new Vault(Path.GetFullPath("testing/launch")),new Data());
   if(ui.Win.Icon==null)throw new Exception("Application icon missing");
   if(ui.Root.FindName("Tray")!=null)throw new Exception("Extra minimize control is still present");
   if(ui.E<TextBlock>("Heading").Text!="New Short")throw new Exception("Startup");
   if(ui.E<Expander>("MakerLogPanel").Visibility!=Visibility.Collapsed||
      ui.E<StackPanel>("PublishPanel").Visibility!=Visibility.Collapsed)
    throw new Exception("Generation log and publication controls must be hidden initially.");
   foreach(string key in new[]{"QueueNav","CalendarNav","HistoryNav","DashboardNav","PlannerNav","SetupNav","CreateNav","AccountsNav"}){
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
   app.ShutdownMode=ShutdownMode.OnMainWindowClose;app.MainWindow=ui.Win;
   ui.Win.ShowInTaskbar=false;ui.Win.ShowActivated=false;
   ui.Win.WindowStartupLocation=WindowStartupLocation.Manual;ui.Win.Left=-5000;ui.Win.Top=-5000;
   ui.Win.Loaded+=(s,e)=>{
    if(Environment.OSVersion.Version.Build>=22000&&!SystemParameters.HighContrast){
     int color,hr=DwmGetWindowAttribute(new WindowInteropHelper(ui.Win).Handle,35,out color,sizeof(int));
     if(hr!=0||color!=0)throw new Exception("Black title bar was not applied");
     hr=DwmGetWindowAttribute(new WindowInteropHelper(ui.Win).Handle,36,out color,sizeof(int));
     if(hr!=0||color!=0xECECEC)throw new Exception("Title bar text color was not applied");
    }
    var other=new Window{Width=1,Height=1,ShowInTaskbar=false,ShowActivated=false,
     WindowStartupLocation=WindowStartupLocation.Manual,Left=-5000,Top=-5000};
    other.Show();ui.Win.Dispatcher.BeginInvoke(new Action(ui.Win.Close));
   };
   app.Run(ui.Win);
   Console.WriteLine("PASS main-window shutdown with another window open");
   return 0;
  }catch(Exception e){Console.WriteLine(e);return 1;}
 }
}
