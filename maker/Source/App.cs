using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Net;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Windows.Markup;
using System.Windows.Controls;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using Microsoft.Win32;
namespace Kadr {
public partial class MainUI {
 public Window Win;public Grid Root;
 Data data; Vault vault; string videoFile,thumbFile,activeId;
 bool busy,connecting,quitting; CancellationTokenSource op;
 IWire wire=new Wire();
 public T E<T>(string name) where T:class {return (T)Root.FindName(name);}
 TextBlock L(string n){return E<TextBlock>(n);}
 Button B(string n){return E<Button>(n);}
 TextBox T(string n){return E<TextBox>(n);}
 ComboBox C(string n){return E<ComboBox>(n);}
 void Show(string name,bool value){E<FrameworkElement>(name).Visibility=value?Visibility.Visible:Visibility.Collapsed;}
 void On(string name,Action a){B(name).Click+=(s,e)=>Try(a);}
 static Brush Ink(string s){return (Brush)new BrushConverter().ConvertFromString(s);}
 void Try(Action a){try{a();}catch(Exception e){Notice(Util.Friendly(e),true);}}
 public void Notice(string msg,bool fail=false){
  Show("Notice",true);E<Border>("Notice").Background=Ink(fail?"#452630":"#2F2C45");L("NoticeText").Foreground=Ink(fail?"#FFB6BE":"#D9D3FF");L("NoticeText").Text=msg;
 }
 bool Ask(string text,string label="Confirmation"){return MessageBox.Show(Win,text,label,MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;}
 static void Open(string link){Process.Start(new ProcessStartInfo(link){UseShellExecute=true});}
 void Save(){Pilot.Archive(data);vault.Save(data);}
 [DllImport("dwmapi.dll")]
 static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int value,int size);
 static void DarkTitleBar(Window window){
  if(SystemParameters.HighContrast)return;
  var handle=new WindowInteropHelper(window).Handle;
  int dark=1,result=DwmSetWindowAttribute(handle,20,ref dark,sizeof(int));
  if(result!=0)result=DwmSetWindowAttribute(handle,19,ref dark,sizeof(int));
  if(result!=0)Trace.TraceWarning("Could not enable the dark title bar: 0x{0:X8}",result);
  if(Environment.OSVersion.Version.Build>=22000){
   int black=0,white=0xECECEC;
   result=DwmSetWindowAttribute(handle,35,ref black,sizeof(int));
   if(result!=0)Trace.TraceWarning("Could not set the title bar color: 0x{0:X8}",result);
   result=DwmSetWindowAttribute(handle,36,ref white,sizeof(int));
   if(result!=0)Trace.TraceWarning("Could not set the title text color: 0x{0:X8}",result);
  }
 }
 public MainUI(Vault v,Data d){
  vault=v;data=d;
  using(Stream s=Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml"))Root=(Grid)XamlReader.Load(s);
  var area=SystemParameters.WorkArea;
  Win=new Window{Title="Maker",Content=Root,Width=Math.Min(1000,area.Width),Height=Math.Min(750,area.Height),MinWidth=Math.Min(area.Width,830),MinHeight=Math.Min(600,area.Height),WindowStartupLocation=WindowStartupLocation.CenterScreen,Background=Ink("#080808")};
  using(Stream icon=Assembly.GetExecutingAssembly().GetManifestResourceStream("Maker.ico")){
   if(icon==null)throw new InvalidOperationException("The Maker application icon is missing.");
   Win.Icon=BitmapDecoder.Create(icon,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad)
    .Frames.OrderByDescending(frame=>frame.PixelWidth).First();
  }
  Win.SourceInitialized+=(s,e)=>DarkTitleBar(Win);
  if(area.Width<830)Root.LayoutTransform=new ScaleTransform((area.Width-25)/830,(area.Width-25)/830);
  Win.Closing+=(s,e)=>{
   if(makerProcess!=null&&!makerProcess.HasExited){
    if(!Ask("Stop generation and exit?")){e.Cancel=true;return;}
    try{StopMaker();}catch(Exception error){Notice(Util.Friendly(error),true);e.Cancel=true;return;}
   }
   if(media!=null&&!quitting){if(!Ask("Stop processing and exit?")){e.Cancel=true;return;}media.Cancel();}
   if(!busy&&!connecting){if(!quitting&&data.Jobs.Any(x=>Waiting(x)&&!x.Committed)&&!Ask("Pending jobs will stop until Maker is restarted. Exit?"))e.Cancel=true;return;}
   e.Cancel=true;
   if(!quitting&&Ask("Stop the current operation and exit? Pending uploads can be resumed from the queue.")){
    quitting=true;
    if(op!=null)op.Cancel();
    if(!busy&&!connecting)Win.Dispatcher.BeginInvoke(new Action(Win.Close));
   }
  };
  On("CreateNav",()=>Page("New"));On("StartNew",()=>Page("New"));On("AccountsNav",()=>Page("Accounts"));On("QueueNav",()=>Page("Queue"));
  On("CloseNotice",()=>Show("Notice",false));
  InitYouTubeKey();InitBranding();
  On("Cloud",()=>Open("https://console.cloud.google.com/apis/library/youtube.googleapis.com"));
  On("GoogleAccess",()=>Open("https://myaccount.google.com/connections"));
  On("Help",()=>Open("https://console.cloud.google.com/auth/clients"));
  On("PickJson",()=>Pick("OAuth JSON|*.json",SelectJson));Drop("JsonDrop",SelectJson);
  Action chooseVideo=()=>Pick("Video|*.mp4;*.mov;*.webm;*.mkv;*.avi;*.wmv;*.mpeg;*.mpg;*.m4v;*.3gp",SelectFile);
  On("PickFile",chooseVideo);On("ReplaceFile",chooseVideo);Drop("FileDrop",SelectFile);
  On("PickImage",()=>Pick("Thumbnail|*.jpg;*.jpeg;*.png",SelectImage));Drop("ImageDrop",SelectImage);On("RemoveImage",()=>SelectImage(null));
  On("Connect",()=>Connect(null));On("CancelLogin",()=>{if(connecting&&op!=null)op.Cancel();});
  InitExtra();InitStudio();InitMaker();InitPilot();InitConnections();On("Submit",Submit);On("AbortEdit",()=>Edit(null));
  C("ChannelPick").SelectionChanged+=(s,e)=>{FillOptions();UpdateBinding();};
  T("Title").TextChanged+=(s,e)=>L("TitleCount").Text=T("Title").Text.Length+" / 100";
  E<DatePicker>("Day").SelectedDate=DateTime.Today.AddDays(1);
  C("Zone").ItemsSource=TimeZoneInfo.GetSystemTimeZones().Select(z=>new Choice(z.Id,z.DisplayName)).ToList();
  C("Zone").SelectedValuePath="Id";C("Zone").SelectedValue=TimeZoneInfo.Local.Id;
  E<DatePicker>("Day").SelectedDateChanged+=(s,e)=>ShowWhen();
  E<DatePicker>("Day").DateValidationError+=(s,e)=>{e.ThrowException=false;Notice("Invalid date. Select a day from the calendar.",true);};
  T("Hour").TextChanged+=(s,e)=>ShowWhen();C("Zone").SelectionChanged+=(s,e)=>ShowWhen();C("Mode").SelectionChanged+=(s,e)=>ShowWhen();
  var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(15)};timer.Tick+=(s,e)=>{if(page=="Calendar")CalendarView();if(page=="New")ShowWhen();};timer.Start();ShowWhen();FillChannels(null);
  var retry=new DispatcherTimer{Interval=TimeSpan.FromSeconds(2)};
  retry.Tick+=(s,e)=>Tick();retry.Start();
  InitPublicationChecks();
  Page("New");
 }
 void Drop(string name,Action<string> select){
  var box=E<Border>(name);
  box.DragOver+=(s,e)=>{e.Effects=e.Data.GetDataPresent(DataFormats.FileDrop)?DragDropEffects.Copy:DragDropEffects.None;e.Handled=true;};
  box.Drop+=(s,e)=>{var files=e.Data.GetData(DataFormats.FileDrop) as string[];if(files!=null&&files.Length>0)Try(()=>select(files[0]));};
 }
 void Pick(string filter,Action<string> a){var dlg=new OpenFileDialog{Filter=filter,CheckFileExists=true};if(dlg.ShowDialog(Win)==true)a(dlg.FileName);}
 void SelectFile(string path){SelectFile(path,true);}
 void SelectFile(string path,bool analyze){
  if(revise!=null)throw new Exception("Finish rescheduling first.");
  path=Path.GetFullPath(path);Util.Mime(path);var f=new FileInfo(path);if(!f.Exists)throw new Exception("File not found.");
  if(videoFile!=null&&videoFile!=path)ResetStudio();
  if(String.IsNullOrWhiteSpace(T("Title").Text)||T("Title").Text==Path.GetFileNameWithoutExtension(videoFile??""))T("Title").Text=autoTitle=Path.GetFileNameWithoutExtension(path);
  videoFile=path;T("VideoPath").Text=path;L("FileLabel").Text=f.Name;L("FileLabel").ToolTip=path;L("FileHint").Text=(f.Length/1048576d).ToString("0.##")+" MB  ·  "+f.Extension.Trim('.').ToUpperInvariant();Show("Notice",false);
  Show("PathRow",false);Show("SourceRow",true);Show("DropPrompt",false);
  Stage(false);
  if(analyze)AnalyzeMovie(Effects);
 }
 void SelectImage(string path){
  manualCover=true;BitmapImage img=null;if(path!=null){
   Util.ValidateImage(path);img=new BitmapImage();img.BeginInit();img.CacheOption=BitmapCacheOption.OnLoad;img.CreateOptions=BitmapCreateOptions.IgnoreImageCache;img.DecodePixelWidth=380;img.UriSource=new Uri(path);img.EndInit();img.Freeze();
  }
  E<Image>("Thumb").Source=img;thumbFile=path;Show("RemoveImage",path!=null);Show("ImageHint",path==null);
 }
 void OpenChannelLogin(){
  OpenSettings();
  var card=E<Border>("GoogleCard");
  card.Dispatcher.BeginInvoke(new Action(()=>card.BringIntoView()));
 }
 public void Page(string name){
  Show("Notice",false);
  E<ScrollViewer>("Scroll").ScrollToTop();
  L("Heading").Text=name=="New"?(revise!=null?"Reschedule":"New Short"):name=="Queue"?"Upload queue":"Channels";
  Nav(name);
  if(name=="Accounts"||name=="Setup"){UpdateKey();AccountCards();}
  if(name!="Setup"){E<PasswordBox>("AIKey").Clear();E<PasswordBox>("YouTubeKey").Clear();}
  RenderJobs();
  if(name=="Dashboard")DashboardView();
  if(name=="Planner")PlannerView();
  Show("Scroll",name!="New");
  if(name=="New")Stage(posting||revise!=null);
 }
 public void FillChannels(string selected){
  FillDestinations();
  Show("NoChannel",data.Channels.Count==0);ShowWhen();
  C("ChannelPick").ItemsSource=null;C("ChannelPick").ItemsSource=data.Channels.ToArray();
  C("ChannelPick").SelectedItem=data.Channels.FirstOrDefault(x=>x.Id==selected)??data.Channels.FirstOrDefault();FillOptions();
 }
 void FillOptions(){
  var ch=C("ChannelPick").SelectedItem as Channel;
  C("Category").ItemsSource=null;C("Playlist").ItemsSource=null;
  if(ch==null)return;
  C("Category").ItemsSource=ch.Categories;C("Category").SelectedItem=ch.Categories.FirstOrDefault(x=>x.Id=="22")??ch.Categories.FirstOrDefault();
  C("Playlist").ItemsSource=new[]{new Choice("","No playlist")}.Concat(ch.Lists).ToArray();C("Playlist").SelectedIndex=0;ApplyDefaults(ch);
  ApplyReviewCategory();
 }
 Border Card(StackPanel host,out StackPanel box){
  var border=new Border{Style=(Style)Root.FindResource("card"),Margin=new Thickness(0,0,0,13)};
  box=new StackPanel();border.Child=box;host.Children.Add(border);return border;
 }
 TextBlock Text(Panel host,string text,int size=14,string color="#B3B5BF",bool bold=false){
  var b=new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap,FontSize=size,Foreground=Ink(color),FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,Margin=new Thickness(0,0,0,5)};
  host.Children.Add(b);return b;
 }
 Button Btn(Panel host,string text,Action run,bool primary=false){
  var b=new Button{Content=text,Margin=new Thickness(0,6,8,0),MinHeight=34,FontSize=13};
  if(primary)b.Style=(Style)Root.FindResource("primary");
  b.Click+=(s,e)=>Try(run);host.Children.Add(b);return b;
 }
 void AccountCards(){
  SyncBrandChannels();
  var host=E<StackPanel>("Channels");host.Children.Clear();
  foreach(var ch in data.Channels){
   StackPanel box;Card(host,out box);Text(box,ch.Label("   /   "),18,"#FAFAFA",true);
   Text(box,(String.IsNullOrEmpty(ch.Profile)?"":ch.Profile+"   ·   ")+ch.Id+"     ·     "+ch.Categories.Count+" categories     ·     "+ch.Lists.Count+" playlists",13);
   ThemeEditor(box,ch);
   var row=new WrapPanel();box.Children.Add(row);
   Btn(row,"Create Short",()=>CreateFor(ch),true);
   Btn(row,"Plan",()=>{planOwner=ch.Id;Page("Planner");});
   Btn(row,"Refresh",()=>Connect(ch)).IsEnabled=!busy&&!connecting;
   if(connecting&&!applyingBrand)Btn(row,"Cancel",()=>{if(op!=null)op.Cancel();});
   Btn(row,"Disconnect",()=>{
    if(data.Jobs.Any(t=>t.Owner==ch.Id&&(!t.Committed||t.Key==revise)))throw new Exception("Finish or remove pending jobs for this channel first.");
    if(Ask("Disconnect and remove local jobs, metrics and drafts? Fingerprints will be retained to prevent duplicates. YouTube schedules will NOT be cancelled. Revoke access in Google settings if needed.")){
     Pilot.Archive(data);data.Slots.RemoveAll(x=>x.Owner==ch.Id);
     data.Channels.Remove(ch);data.Jobs.RemoveAll(x=>x.Owner==ch.Id);Save();FillChannels(null);Page("Accounts");
    }
   }).IsEnabled=!busy&&!connecting;
  }
  B("Connect").IsEnabled=!busy&&!connecting;Show("CancelLogin",connecting&&!applyingBrand);
  RenderConnections();
 }
 async void Connect(Channel refresh){
  if(revise!=null){Notice("Finish rescheduling first.",true);return;}
  if(connecting||busy){Notice("Wait for the upload or pause it.",true);return;}
  try{
   var ch=refresh;
   if(ch==null){
    LoadEnvClient();
    if(String.IsNullOrEmpty(data.GoogleClient))throw new Exception("Add your Google OAuth client JSON in Settings first.");
    ch=new Channel{Alias="",Client=data.GoogleClient,Secret=data.GoogleSecret};
   }
   string youtubeKey=LoadYouTubeKey();
   bool manual=E<CheckBox>("Manual").IsChecked==true;
   if(refresh==null){ch.Profile=T("Profile").Text.Trim();ch.RequestAnalytics=Checked("AnalyticsConsent");}
   connecting=true;op=new CancellationTokenSource();var ct=op.Token;AccountCards();
   Notice(refresh==null?"Waiting for Google sign-in in your browser…":"Refreshing YouTube data…");
   await Task.Run(()=>{
    if(refresh==null)Auth.Login(ch,wire,ct,manual?new Action<string>(url=>Win.Dispatcher.Invoke(new Action(()=>{authLink=url;Show("CopyAuth",true);Notice("Copy the link and open it in "+(ch.Profile==""?"the browser you want":"the browser profile "+ch.Profile)+" on this PC.");}))):null);
    var api=new Api(ch,wire,ct,()=>Win.Dispatcher.Invoke(Save));
    api.Identity();api.Options(youtubeKey);
   });
   ct.ThrowIfCancellationRequested();
   if(refresh==null){
    var old=data.Channels.FirstOrDefault(x=>x.Id==ch.Id);
    if(old!=null){
     ch.PreferredCategory=old.PreferredCategory;ch.PreferredList=old.PreferredList;ch.PreferredZone=old.PreferredZone;ch.PreferredTime=old.PreferredTime;
     ch.Lang=old.Lang;ch.Targets=old.Targets;ch.Lead=old.Lead;ch.Audience=old.Audience;ch.Artificial=old.Artificial;ch.Notify=old.Notify;
     ch.Recipe=old.Recipe;
     if(old.Alias!=old.Name)ch.Alias=old.Alias;
     if(String.IsNullOrEmpty(ch.Profile))ch.Profile=old.Profile;data.Channels.Remove(old);
    }
    T("Profile").Clear();
    data.Channels.Add(ch);E<CheckBox>("AnalyticsConsent").IsChecked=false;
   }
   checks["channel:"+ch.Id]=new Check{Key=ch.Refresh,Ok=true,Detail="sign-in is valid"};
   Save();FillChannels(ch.Id);
   bool returnToKit=refresh==null&&brand!=null&&!posting;
   Page(refresh!=null||returnToKit?"Accounts":posting?"New":"Setup");
   if(returnToKit){C("BrandChannel").SelectedItem=ch;C("BrandChannel").BringIntoView();}
   Notice("Channel "+ch.Name+" is ready. YouTube data refreshed.");
  }catch(Exception e){Notice(Util.Friendly(e),true);}
  finally{authLink=null;Show("CopyAuth",false);connecting=false;op=null;AccountCards();if(quitting)Win.Close();}
 }
 DateTime TimeValue(){
  var d=E<DatePicker>("Day").SelectedDate;if(!d.HasValue)throw new Exception("Select a publication date.");
  var z=C("Zone").SelectedItem as Choice;if(z==null)throw new Exception("Select a time zone.");
  return Util.ToUtc(d.Value,T("Hour").Text,TimeZoneInfo.FindSystemTimeZoneById(z.Id));
 }
 void ShowWhen(){
  bool plan=C("Mode").SelectedIndex==0;Show("Schedule",plan);Show("Mode",!plan);
  E<RadioButton>(plan?"Timed":"Now").IsChecked=true;L("LeadNumber").Text=Lead()+" min";
  B("Submit").Content=data.Channels.Count==0?"Connect channel":plan?"Review schedule":"Review and upload";
  L("Explain").Text=plan?"Keep Maker open until YouTube confirms the schedule.":"Review the channel and visibility before uploading.";
  if(plan)try{var utc=TimeValue();var zone=TimeZoneInfo.FindSystemTimeZoneById((string)C("Zone").SelectedValue);var start=utc.AddMinutes(-Lead());L("WhenText").Text=(start<=DateTime.UtcNow?"Immediately after confirmation":"At "+TimeZoneInfo.ConvertTimeFromUtc(start,zone).ToString("HH:mm (dd.MM)"))+" private upload begins. Publication at "+TimeZoneInfo.ConvertTimeFromUtc(utc,zone).ToString("HH:mm (dd.MM)")+".";}catch(Exception e){L("WhenText").Text=e.Message;}
 }
 Job Form(){
  var ch=C("ChannelPick").SelectedItem as Channel;if(ch==null)throw new Exception("Connect a channel.");
  var cat=C("Category").SelectedItem as Choice;var list=C("Playlist").SelectedItem as Choice;
  if(cat==null)throw new Exception("Refresh categories on the Channels page.");
  var path=T("VideoPath").Text.Trim().Trim('"');if(path!=videoFile&&File.Exists(path))SelectFile(path);
  var j=new Job{Created=Util.Utc(DateTime.UtcNow),Targets=Languages(),Lang=T("Lang").Text.Trim(),Owner=ch.Id,SourceFile=videoFile,File=UploadFile(),Image=thumbFile,Title=T("Title").Text.Trim(),Desc=T("Desc").Text.Trim(),
   Tags=TagsOf(T("Tags").Text),
   Category=cat.Id,CatLabel=cat.Title,Playlist=list==null?"":list.Id,ListLabel=list==null?"":list.Title,
   Mode=C("Mode").SelectedIndex,Audience=new[]{"","no","yes"}[C("Audience").SelectedIndex],Artificial=new[]{"","no","yes"}[C("Artificial").SelectedIndex],Notify=E<CheckBox>("Notify").IsChecked==true};
  if(j.Mode==0)Plan(j);
  Util.Validate(j,true);return j;
 }
 void Plan(Job j){
  var utc=TimeValue();j.Lead=Lead();j.Mode=0;j.When=Util.Utc(utc);
  j.Zone=((Choice)C("Zone").SelectedItem).Id;
  var t=TimeZoneInfo.ConvertTime(new DateTimeOffset(utc),TimeZoneInfo.FindSystemTimeZoneById(j.Zone));
  j.Local=t.ToString("dd.MM.yyyy HH:mm 'UTC'zzz");Util.CheckTime(j);
 }
 string revise;
 string NameOf(Job j){var x=data.Channels.FirstOrDefault(c=>c.Id==j.Owner);return x==null?j.Owner:x.Label("  /  ");}
 Job Copy(Job a){return new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<Job>(Util.Json(a));}
 void Submit(){
  if(connecting)throw new Exception("Finish Google sign-in first.");
  if(data.Channels.Count==0){OpenChannelLogin();return;}
  Job j=null;
  if(revise!=null){
   var prior=data.Jobs.FirstOrDefault(x=>x.Key==revise);
   if(prior==null||prior.Key==activeId||Waiting(prior)&&prior.State!="Ожидает старта")throw new Exception("The job changed. Cancel and reopen it.");
   if(prior.RecoveryHold)throw new Exception("Review the recovered upload in the queue before changing its schedule.");
   j=Copy(prior);if(prior.Committed){
    if(prior.Observed=="private"&&String.IsNullOrEmpty(prior.ObservedWhen))j.PriorWhen=null;
    else if(prior.Observed=="scheduled"||prior.Observed=="changed")j.PriorWhen=prior.ObservedWhen;
    else throw new Exception("Check the current schedule in YouTube Studio before rescheduling.");
    j.Committed=false;
   }
   Plan(j);j.FinalSent=false;
  }else{
   j=Form();
   if(!ReviewPilot(j))return;
  }
  if(j.Mode==0&&Pilot.Occupied(data,j.Owner,j.Time(),j.Key))
   throw new Exception("This channel already has a release in that minute. Choose another time.");
  string text="Channel   "+NameOf(j)+"\nVideo   "+j.Title+"\nVisibility   "+j.Plan()+"\nCategory   "+j.CatLabel+"\nPlaylist   "+j.ListLabel+"\nThumbnail   "+(String.IsNullOrEmpty(j.Image)?"Automatic":Path.GetFileName(j.Image))+"\nMade for kids   "+(j.Audience=="yes"?"Yes":"No")+"\n\n"+(j.Mode==0?"YouTube will publish the video at the scheduled time.":j.Mode==3?"The video will be public after upload.":"The video will use the selected visibility.")+"\n\nConfirm upload to YouTube?";
  if(revise==null&&rendered!=null)text+="\n\nVideo: "+Path.GetFileName(rendered)+" · "+(Voice??"original audio")+(Checked("Burn")?" · subtitles":"");
  if(j.Mode==0&&String.IsNullOrEmpty(j.Video))text+="\n\nUpload starts  "+(j.Starts()<=DateTime.UtcNow?"immediately":j.Starts().ToLocalTime().ToString("dd.MM.yyyy HH:mm")+" local time")+"\nKeep Maker and the computer running until the schedule is confirmed.";
  if(!String.IsNullOrEmpty(j.PriorWhen))text="Reschedule "+j.Title+"?\nChannel   "+NameOf(j)+"\nNew date   "+j.Plan()+"\n\nThe previous schedule remains active until YouTube confirms the change.";
  if(!String.IsNullOrEmpty(j.Targets)&&String.IsNullOrEmpty(j.Video))text+="\n\nText will be sent to Google Cloud Translation; charges may apply. Languages: "+j.Targets;
  if(!Ask(text+"\n\nChannel ID: "+j.Owner,"Upload to YouTube"))return;
  if(j.Mode==0)Util.CheckTime(j);
  j.State=j.Starts()>DateTime.UtcNow?"Ожидает старта":"В очереди";j.Note="";
  var pending=new List<Job>(data.Jobs);
  if(revise!=null)data.Jobs[data.Jobs.FindIndex(x=>x.Key==revise)]=j;
  else data.Jobs.Add(j);
  try{Save();}catch{data.Jobs=pending;throw;}
  if(revise!=null)Edit(null);
  else{
   ResetStudio();videoFile=null;T("VideoPath").Clear();T("Title").Clear();T("Desc").Clear();T("Tags").Clear();L("FileLabel").ToolTip=null;
   C("Audience").SelectedIndex=0;C("Artificial").SelectedIndex=0;C("Mode").SelectedIndex=-1;C("Playlist").SelectedIndex=0;E<CheckBox>("Notify").IsChecked=false;FillOptions();
  }
  Page("Queue");Pump();
 }
 void Edit(Job j){
  ResetStudio();revise=j==null?null:j.Key;
  E<Border>("ImageDrop").AllowDrop=false;E<Border>("FileDrop").AllowDrop=false;
  B("CutTab").IsEnabled=j==null;B("RefreshDesc").IsEnabled=j==null;
  E<StackPanel>("Advanced").IsEnabled=j==null;Stage(j!=null);MediaState(false,"Up to 3 minutes · MP4");
  Show("AbortEdit",j!=null);E<Border>("Fields").IsEnabled=j==null;
  foreach(string n in new[]{"Timed","Now","Defaults","PickImage","RemoveImage","Lang","Targets","ChannelPick","Mode","Category","Playlist","Audience","Artificial","Notify"})E<Control>(n).IsEnabled=j==null;
  if(j==null){
   T("Title").Clear();T("Desc").Clear();T("Tags").Clear();C("Audience").SelectedIndex=0;C("Artificial").SelectedIndex=0;
   videoFile=null;T("VideoPath").Clear();L("FileLabel").Text="Video";L("FileLabel").ToolTip=null;L("FileHint").Text="MP4, MOV, WEBM and others";E<CheckBox>("Notify").IsChecked=false;FillOptions();Page("Queue");return;
  }
  C("ChannelPick").SelectedItem=data.Channels.First(x=>x.Id==j.Owner);T("Title").Text=j.Title;T("Desc").Text=j.Desc;T("Tags").Text=String.Join(", ",j.Tags);
  C("Category").SelectedItem=C("Category").Items.OfType<Choice>().FirstOrDefault(x=>x.Id==j.Category);
  C("Playlist").SelectedItem=C("Playlist").Items.OfType<Choice>().FirstOrDefault(x=>x.Id==j.Playlist);
  C("Mode").SelectedIndex=0;C("Audience").SelectedIndex=j.Audience=="yes"?2:1;C("Artificial").SelectedIndex=j.Artificial=="yes"?2:j.Artificial=="no"?1:0;E<CheckBox>("Notify").IsChecked=j.Notify;
  L("FileLabel").Text=Path.GetFileName(j.File);L("FileHint").Text=String.IsNullOrEmpty(j.Video)?"Resuming upload":"Already on YouTube";
  if(File.Exists(j.Image))Try(()=>{SelectImage(j.Image);E<Image>("Frame").Source=E<Image>("Thumb").Source;});
  Show("DropPrompt",false);L("StudioStatus").Text=j.Title;
  T("VideoPath").Text=j.File;T("Lang").Text=j.Lang??"ru";T("Targets").Text=j.Targets??"";E<Slider>("Lead").Value=j.Lead>0?j.Lead:15;
  C("Zone").SelectedValue=j.Zone;
  var proposed=TimeZoneInfo.ConvertTimeFromUtc(j.Time(),TimeZoneInfo.FindSystemTimeZoneById(j.Zone));
  E<DatePicker>("Day").SelectedDate=j.Time()>DateTime.UtcNow?proposed.Date:DateTime.Today.AddDays(1);T("Hour").Text=proposed.ToString("HH:mm");Page("New");
 }
 void RenderJobs(){
  var host=E<StackPanel>("Jobs");host.Children.Clear();
  int generated=RenderGeneratedQueue();
  int count=data.Jobs.Count(x=>!x.Committed);L("QueueCount").Text=count==0?"":count.ToString();Show("EmptyQueue",page=="History"?count==data.Jobs.Count:count==0&&generated==0);
  if(page=="Calendar")CalendarView();
  if(E<StackPanel>("QueuePage").Visibility!=Visibility.Visible)return;
  foreach(var j in data.Jobs.Where(x=>x.Committed==(page=="History")).OrderBy(x=>x.Key==activeId?0:x.Committed?2:1).ThenBy(x=>x.Mode==0?x.When:"")){
   StackPanel box;Card(host,out box);
   var head=new DockPanel();box.Children.Add(head);
   var state=Text(head,j.PublicationLabel(),13,j.NeedsAttention()?"#FF6583":j.VerifiedPublic()?"#42D895":"#57AFFF",true);DockPanel.SetDock(state,Dock.Right);state.Margin=new Thickness(10,4,0,0);
   Text(head,j.Title,18,"#FAFAFA",true);
   Text(box,NameOf(j)+"    ·    "+j.Plan(),14,"#D4D7E1",true);
   Text(box,j.CatLabel+"   /   "+j.ListLabel+"   /   "+(j.Size/1048576d).ToString("0.#")+" MB",13);
   if(!j.Committed){
    var bar=new ProgressBar{Minimum=0,Maximum=100,Value=j.DonePercent(),Height=5,Foreground=Ink("#B5AAFF"),Background=Ink("#343642"),BorderThickness=new Thickness(0),Margin=new Thickness(0,7,0,8)};box.Children.Add(bar);
    Text(box,"Uploaded "+j.DonePercent()+" %    ·    "+Path.GetFileName(j.File),13);
   }
   if(!String.IsNullOrEmpty(j.PriorWhen))Text(box,"The previous schedule remains active until confirmed. Check YouTube Studio.",13,"#FFD046");
   if(!String.IsNullOrWhiteSpace(j.Note))Text(box,j.Note,13,j.State=="Ошибка"?"#FF6583":"#A1A5AD");
   var row=new WrapPanel();box.Children.Add(row);
   CheckDetails(box,row,j);
   if(j.Key==activeId)Btn(row,"Pause",()=>{if(op!=null&&j.Key==activeId)op.Cancel();});
   else if(!j.Committed){
    if(j.State=="Ожидает старта")Text(box,"Upload starts  "+j.Starts().ToLocalTime().ToString("dd.MM.yyyy HH:mm")+"  local time",14,"#43AAFF");
    if(Waiting(j))Btn(row,"Pause",()=>{j.State="На паузе";Save();RenderJobs();});
    else{
     Btn(row,j.RecoveryHold?"Review recovery":j.FinalSent?"Verify change":"Resume",()=>{
      if(connecting||revise==j.Key)throw new Exception("Finish sign-in or rescheduling first.");
      ResumeJob(j);
     },true);
     if(!j.RecoveryHold&&j.ThumbRejected&&!String.IsNullOrEmpty(j.Image))Btn(row,"Skip thumbnail",()=>{
      if(Ask("Continue without a custom thumbnail?\n"+NameOf(j)+" · "+j.Title+"\n"+j.Plan())){
       j.Image=null;j.ThumbRejected=false;ResumeJob(j);
      }
     });
     if(!j.RecoveryHold&&j.FinalSent&&(j.Observed=="private"||j.Observed=="changed")&&!String.IsNullOrEmpty(j.Video))Btn(row,"Retry visibility",()=>{
      if(j.Mode==0)Util.CheckTime(j);
      if(Ask("Retry the visibility change for the same video?\n"+NameOf(j)+" · "+j.Title+"\n"+j.Plan())){
       j.FinalSent=false;ResumeJob(j);
      }
     });
     if(!j.RecoveryHold&&j.Mode==0)Btn(row,"Change time",()=>{
      if(revise!=null||(!String.IsNullOrEmpty(videoFile)&&!Ask("Replace the unsaved review?")))return;
      Edit(j);
     });
    }
   }
   if(j.Mode==0&&((j.Committed&&(j.Observed=="scheduled"||j.Observed=="changed"||j.Observed=="private"))||
     (j.State=="Ожидает старта"&&j.Time()>DateTime.UtcNow.AddMinutes(1))))Btn(row,"Reschedule",()=>{
    if(revise!=null||(!String.IsNullOrEmpty(videoFile)&&!Ask("Replace the unsaved review?")))return;
    Edit(j);
   });
   if(!String.IsNullOrEmpty(j.Video))Btn(row,"YouTube Studio   ↗",()=>Open("https://studio.youtube.com/video/"+Util.Esc(j.Video)+"/edit"));
   if(j.Key!=activeId&&revise!=j.Key&&j.State!="В очереди")Btn(row,"Remove from list",()=>{
    if(Ask("Remove this job and its local data? You will no longer be able to resume it here. YouTube videos and schedules will not be changed.")){
     data.Jobs.Remove(j);Save();RenderJobs();
    }
   });
  }
 }
 async void Pump(){
  if(busy||connecting||quitting)return;
  busy=true;
  try{
   while(!quitting){
    var original=data.Jobs.Where(x=>Ready(x)&&x.Key!=revise).OrderBy(x=>x.Mode==0?x.When:"9999").FirstOrDefault();if(original==null)break;
    var j=Copy(original);var ch=data.Channels.FirstOrDefault(x=>x.Id==j.Owner);
    if(ch==null){original.State="Ошибка";original.Note="Reconnect the original channel and resume.";Save();continue;}
    activeId=j.Key;op=new CancellationTokenSource();var ct=op.Token;AccountCards();RenderJobs();
    var last=DateTime.MinValue;
    Action<Job,bool> report=(item,persist)=>{
     if(!persist&&(DateTime.UtcNow-last).TotalMilliseconds<350)return;last=DateTime.UtcNow;
     Win.Dispatcher.Invoke(new Action(()=>{
      int ix=data.Jobs.FindIndex(x=>x.Key==item.Key);data.Jobs[ix]=Copy(item);if(persist)Save();RenderJobs();
     }));
    };
    try{
     var runner=new Publisher(ch,j,wire,ct,report,data.TranslationKey);
     await Task.Run(()=>runner.Run());
    }catch(ProcessingWait){report(j,true);}catch(Exception e){
     if(!j.Committed){
      j.State=ct.IsCancellationRequested?"На паузе":"Ошибка";j.Note=ct.IsCancellationRequested?"The upload session will be checked before resuming.":Util.Friendly(e);
      if(j.FinalSent){j.Note+=" Check visibility in YouTube Studio.";j.NextCheckUtc=DateTime.UtcNow.Ticks;}
     }
     report(j,true);
    }
    activeId=null;op.Dispose();op=null;RenderJobs();
    if(j.State=="Ошибка"||j.VerifiedPublic())PublicationNotice(j);
    else if(j.Committed&&page=="Queue")Notice(j.Title+" — "+j.PublicationLabel()+". See history for details.");
   }
  }catch(Exception e){Notice(Util.Friendly(e),true);}
  finally{activeId=null;op=null;busy=false;AccountCards();RenderJobs();if(quitting)Win.Close();}
 }
}
public class Start {
 [STAThread] public static int Main(string[] args){
  CultureInfo.CurrentCulture=new CultureInfo("en-US");
  ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
  ServicePointManager.Expect100Continue=false;
  #if TEST
  using(var mutex=new Mutex(false))
#else
  using(var mutex=new Mutex(false,@"Local\KadrPublishingTool_1047"))
#endif
  {
   bool locked=false;
   try{
    try{locked=mutex.WaitOne(0);}catch(AbandonedMutexException){locked=true;}
    if(!locked){MessageBox.Show("Maker is already open.");return 1;}
    var app=new Application{ShutdownMode=ShutdownMode.OnMainWindowClose};
#if TEST
    if(args.Length>0&&args[0]=="--test"){PilotTests.Run();Tests.Run();return 0;}
#endif
    var vault=new Vault(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"KadrPublisher"));
    var ui=new MainUI(vault,vault.Load());
    app.MainWindow=ui.Win;
    SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(ui.Win.Dispatcher));
    app.DispatcherUnhandledException+=(s,e)=>{ui.Notice(Util.Friendly(e.Exception),true);e.Handled=true;};
    return app.Run(ui.Win);
   }catch(Exception e){
#if TEST
    Console.WriteLine(e);return 1;
#else
    MessageBox.Show(Util.Friendly(e),"Maker",MessageBoxButton.OK,MessageBoxImage.Error);return 1;
#endif
   }finally{if(locked)mutex.ReleaseMutex();}
  }
 }
}
}
