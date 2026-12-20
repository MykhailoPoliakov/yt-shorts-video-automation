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
using Microsoft.Win32;
namespace Kadr {
public partial class MainUI {
 public Window Win;public Grid Root;
 Data data; Vault vault; string jsonFile,videoFile,thumbFile,activeId;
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
 bool Ask(string text,string label="Подтверждение"){return MessageBox.Show(Win,text,label,MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;}
 static void Open(string link){Process.Start(new ProcessStartInfo(link){UseShellExecute=true});}
 void Save(){vault.Save(data);}
 public MainUI(Vault v,Data d){
  vault=v;data=d;
  using(Stream s=Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml"))Root=(Grid)XamlReader.Load(s);
  var area=SystemParameters.WorkArea;
  Win=new Window{Title="Кадр  /  Shorts",Content=Root,Width=Math.Min(1000,area.Width),Height=Math.Min(750,area.Height),MinWidth=Math.Min(area.Width,830),MinHeight=Math.Min(600,area.Height),WindowStartupLocation=WindowStartupLocation.CenterScreen,Background=Ink("#141518")};
  if(area.Width<830)Root.LayoutTransform=new ScaleTransform((area.Width-25)/830,(area.Width-25)/830);
  Win.Closing+=(s,e)=>{
   if(media!=null&&!quitting){if(!Ask("Остановить подготовку ролика и выйти?")){e.Cancel=true;return;}media.Cancel();}
   if(!busy&&!connecting){if(!quitting&&data.Jobs.Any(x=>Waiting(x)&&!x.Committed)&&!Ask("Есть незавершённые задания. При выходе таймер остановится до следующего запуска. Закрыть программу?"))e.Cancel=true;return;}
   e.Cancel=true;
   if(!quitting&&Ask("Идёт операция. Остановить её и закрыть программу? Незавершённые ролики можно продолжить из очереди.")){
    quitting=true;
    if(op!=null)op.Cancel();
    if(!busy&&!connecting)Win.Dispatcher.BeginInvoke(new Action(Win.Close));
   }
  };
  On("CreateNav",()=>Page("New"));On("StartNew",()=>Page("New"));On("AccountsNav",()=>Page("Accounts"));On("QueueNav",()=>Page("Queue"));
  On("CloseNotice",()=>Show("Notice",false));
  On("Cloud",()=>Open("https://console.cloud.google.com/apis/library/youtube.googleapis.com"));
  On("GoogleAccess",()=>Open("https://myaccount.google.com/connections"));
  On("Help",()=>Open("https://console.cloud.google.com/auth/clients"));
  On("PickJson",()=>Pick("OAuth JSON|*.json",SelectJson));Drop("JsonDrop",SelectJson);
  Action chooseVideo=()=>Pick("Видео|*.mp4;*.mov;*.webm;*.mkv;*.avi;*.wmv;*.mpeg;*.mpg;*.m4v;*.3gp",SelectFile);
  On("PickFile",chooseVideo);On("ReplaceFile",chooseVideo);Drop("FileDrop",SelectFile);
  On("PickImage",()=>Pick("Превью|*.jpg;*.jpeg;*.png",SelectImage));Drop("ImageDrop",SelectImage);On("RemoveImage",()=>SelectImage(null));
  On("Connect",()=>Connect(null));On("CancelLogin",()=>{if(connecting&&op!=null)op.Cancel();});
  InitExtra();InitStudio();On("Submit",Submit);On("AbortEdit",()=>Edit(null));
  C("ChannelPick").SelectionChanged+=(s,e)=>FillOptions();
  T("Title").TextChanged+=(s,e)=>L("TitleCount").Text=T("Title").Text.Length+" / 100";
  E<DatePicker>("Day").SelectedDate=DateTime.Today.AddDays(1);
  C("Zone").ItemsSource=TimeZoneInfo.GetSystemTimeZones().Select(z=>new Choice(z.Id,z.DisplayName)).ToList();
  C("Zone").SelectedValuePath="Id";C("Zone").SelectedValue=TimeZoneInfo.Local.Id;
  E<DatePicker>("Day").SelectedDateChanged+=(s,e)=>ShowWhen();
  E<DatePicker>("Day").DateValidationError+=(s,e)=>{e.ThrowException=false;Notice("Неверная дата. Выберите день в календаре.",true);};
  T("Hour").TextChanged+=(s,e)=>ShowWhen();C("Zone").SelectionChanged+=(s,e)=>ShowWhen();C("Mode").SelectionChanged+=(s,e)=>ShowWhen();
  var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(15)};timer.Tick+=(s,e)=>{if(page=="Calendar")CalendarView();if(page=="New")ShowWhen();};timer.Start();ShowWhen();FillChannels(null);
  var retry=new DispatcherTimer{Interval=TimeSpan.FromSeconds(2)};
  retry.Tick+=(s,e)=>Tick();retry.Start();
  foreach(var j in data.Jobs)if(!j.Committed&&j.State!="Ошибка"&&j.State!="Ожидает старта"){j.State="На паузе";j.Note="Нажмите «Продолжить» для проверки состояния на YouTube.";}
  Page("New");
 }
 void Drop(string name,Action<string> select){
  var box=E<Border>(name);
  box.DragOver+=(s,e)=>{e.Effects=e.Data.GetDataPresent(DataFormats.FileDrop)?DragDropEffects.Copy:DragDropEffects.None;e.Handled=true;};
  box.Drop+=(s,e)=>{var files=e.Data.GetData(DataFormats.FileDrop) as string[];if(files!=null&&files.Length>0)Try(()=>select(files[0]));};
 }
 void Pick(string filter,Action<string> a){var dlg=new OpenFileDialog{Filter=filter,CheckFileExists=true};if(dlg.ShowDialog(Win)==true)a(dlg.FileName);}
 void SelectJson(string path){if(!path.EndsWith(".json",StringComparison.OrdinalIgnoreCase))throw new Exception("Выберите JSON-файл.");jsonFile=path;L("JsonName").Text=Path.GetFileName(path);Show("Notice",false);}
 void SelectFile(string path){SelectFile(path,true);}
 void SelectFile(string path,bool analyze){
  if(revise!=null)throw new Exception("Сначала завершите перенос.");
  path=Path.GetFullPath(path);Util.Mime(path);var f=new FileInfo(path);if(!f.Exists)throw new Exception("Файл не найден.");
  if(videoFile!=null&&videoFile!=path)ResetStudio();
  if(String.IsNullOrWhiteSpace(T("Title").Text)||T("Title").Text==Path.GetFileNameWithoutExtension(videoFile??""))T("Title").Text=autoTitle=Path.GetFileNameWithoutExtension(path);
  videoFile=path;T("VideoPath").Text=path;L("FileLabel").Text=f.Name;L("FileLabel").ToolTip=path;L("FileHint").Text=(f.Length/1048576d).ToString("0.##")+" МБ  ·  "+f.Extension.Trim('.').ToUpperInvariant();Show("Notice",false);
  Show("PathRow",false);Show("SourceRow",true);Show("DropPrompt",false);
  Stage(false);
  if(analyze)AnalyzeMovie(Effects);
 }
 void SelectImage(string path){
  manualCover=true;BitmapImage img=null;if(path!=null){
   Util.ValidateImage(path);img=new BitmapImage();img.BeginInit();img.CacheOption=BitmapCacheOption.OnLoad;img.CreateOptions=BitmapCreateOptions.IgnoreImageCache;img.DecodePixelWidth=380;img.UriSource=new Uri(path);img.EndInit();img.Freeze();
  }
  E<Image>("Thumb").Source=img;thumbFile=path;Show("RemoveImage",path!=null);Show("ImageHint",path==null);B("PickImage").Content=path==null?"Выбрать":"Заменить";
 }
 public void Page(string name){
  Show("Notice",false);
  E<ScrollViewer>("Scroll").ScrollToTop();
  L("Heading").Text=name=="New"?(revise!=null?"Перенос публикации":"Новая публикация"):name=="Queue"?"Очередь публикаций":"Каналы";
  Nav(name);if(name=="Accounts")AccountCards();RenderJobs();
  Show("Scroll",name!="New");
  if(name=="New")Stage(posting||revise!=null);
 }
 public void FillChannels(string selected){
  Show("NoChannel",data.Channels.Count==0);ShowWhen();
  C("ChannelPick").ItemsSource=null;C("ChannelPick").ItemsSource=data.Channels.ToArray();
  C("ChannelPick").SelectedItem=data.Channels.FirstOrDefault(x=>x.Id==selected)??data.Channels.FirstOrDefault();FillOptions();
 }
 void FillOptions(){
  var ch=C("ChannelPick").SelectedItem as Channel;
  C("Category").ItemsSource=null;C("Playlist").ItemsSource=null;
  if(ch==null)return;
  C("Category").ItemsSource=ch.Categories;C("Category").SelectedItem=ch.Categories.FirstOrDefault(x=>x.Id=="22")??ch.Categories.FirstOrDefault();
  C("Playlist").ItemsSource=new[]{new Choice("","Без плейлиста")}.Concat(ch.Lists).ToArray();C("Playlist").SelectedIndex=0;ApplyDefaults(ch);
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
  var host=E<StackPanel>("Channels");host.Children.Clear();
  foreach(var ch in data.Channels){
   StackPanel box;Card(host,out box);Text(box,ch.Alias+"   /   "+ch.Name,18,"#FAFAFA",true);
   Text(box,(String.IsNullOrEmpty(ch.Profile)?"":ch.Profile+"   ·   ")+ch.Id+"     ·     "+ch.Categories.Count+" кат.     ·     "+ch.Lists.Count+" плейлист(ов)",13);
   var row=new WrapPanel();box.Children.Add(row);
   Btn(row,"Создать публикацию",()=>{if(revise!=null)throw new Exception("Сначала завершите перенос публикации.");C("ChannelPick").SelectedItem=ch;Page("New");},true);
   Btn(row,"Обновить списки",()=>Connect(ch)).IsEnabled=!busy&&!connecting;
   Btn(row,"Отключить",()=>{
    if(data.Jobs.Any(t=>t.Owner==ch.Id&&(!t.Committed||t.Key==revise)))throw new Exception("Сначала завершите или уберите незавершённые задания этого канала.");
    if(Ask("Убрать канал и его историю с компьютера? Это не удалит ролики и не отменит расписание YouTube. Для полного отзыва доступа используйте настройки Google.")){
     data.Channels.Remove(ch);data.Jobs.RemoveAll(x=>x.Owner==ch.Id);Save();FillChannels(null);Page("Accounts");
    }
   }).IsEnabled=!busy&&!connecting;
  }
  B("Connect").IsEnabled=!busy&&!connecting;Show("CancelLogin",connecting);
 }
 async void Connect(Channel refresh){
  if(revise!=null){Notice("Сначала завершите перенос публикации.",true);return;}
  if(connecting||busy){Notice("Дождитесь окончания передачи или приостановите её.",true);return;}
  try{
   var ch=refresh??Auth.Read(T("Alias").Text,jsonFile);
   bool manual=E<CheckBox>("Manual").IsChecked==true;
   if(refresh==null)ch.Profile=T("Profile").Text.Trim();
   connecting=true;op=new CancellationTokenSource();var ct=op.Token;AccountCards();
   Notice(refresh==null?"Ожидаю подтверждения Google в браузере…":"Обновляю данные YouTube…");
   await Task.Run(()=>{
    if(refresh==null)Auth.Login(ch,wire,ct,manual?new Action<string>(url=>Win.Dispatcher.Invoke(new Action(()=>{authLink=url;Show("CopyAuth",true);Notice("Скопируйте ссылку и откройте её в профиле "+ch.Profile+" на этом ПК.");}))):null);
    var api=new Api(ch,wire,ct,()=>Win.Dispatcher.Invoke(Save));
    api.Identity();api.Options();
   });
   ct.ThrowIfCancellationRequested();
   if(refresh==null){
    var old=data.Channels.FirstOrDefault(x=>x.Id==ch.Id);
    if(old!=null){
     ch.PreferredCategory=old.PreferredCategory;ch.PreferredList=old.PreferredList;ch.PreferredZone=old.PreferredZone;ch.PreferredTime=old.PreferredTime;
     ch.Lang=old.Lang;ch.Targets=old.Targets;ch.Lead=old.Lead;ch.Audience=old.Audience;ch.Artificial=old.Artificial;ch.Notify=old.Notify;
     if(String.IsNullOrEmpty(ch.Profile))ch.Profile=old.Profile;data.Channels.Remove(old);
    }
    T("Profile").Clear();
    data.Channels.Add(ch);T("Alias").Clear();jsonFile=null;L("JsonName").Text="Перетащите JSON сюда";
   }
   Save();FillChannels(ch.Id);Page(refresh==null?"New":"Accounts");Notice("Канал «"+ch.Name+"» готов. Данные YouTube обновлены.");
  }catch(Exception e){Notice(Util.Friendly(e),true);}
  finally{authLink=null;Show("CopyAuth",false);connecting=false;op=null;AccountCards();if(quitting)Win.Close();}
 }
 DateTime TimeValue(){
  var d=E<DatePicker>("Day").SelectedDate;if(!d.HasValue)throw new Exception("Выберите дату публикации.");
  var z=C("Zone").SelectedItem as Choice;if(z==null)throw new Exception("Выберите часовой пояс.");
  return Util.ToUtc(d.Value,T("Hour").Text,TimeZoneInfo.FindSystemTimeZoneById(z.Id));
 }
 void ShowWhen(){
  bool plan=C("Mode").SelectedIndex==0;Show("Schedule",plan);Show("Mode",!plan);
  E<RadioButton>(plan?"Timed":"Now").IsChecked=true;L("LeadNumber").Text=Lead()+" мин";
  B("Submit").Content=data.Channels.Count==0?"Подключить канал":plan?"Проверить расписание":"Проверить и загрузить";
  L("Explain").Text=plan?"До подтверждения расписания оставьте Кадр открытым.":"Перед отправкой вы увидите канал и выбранный доступ.";
  if(plan)try{var utc=TimeValue();var zone=TimeZoneInfo.FindSystemTimeZoneById((string)C("Zone").SelectedValue);var start=utc.AddMinutes(-Lead());L("WhenText").Text=(start<=DateTime.UtcNow?"Сразу после подтверждения":"В "+TimeZoneInfo.ConvertTimeFromUtc(start,zone).ToString("HH:mm (dd.MM)"))+" начнётся закрытая загрузка. Выход в "+TimeZoneInfo.ConvertTimeFromUtc(utc,zone).ToString("HH:mm (dd.MM)")+".";}catch(Exception e){L("WhenText").Text=e.Message;}
 }
 Job Form(){
  var ch=C("ChannelPick").SelectedItem as Channel;if(ch==null)throw new Exception("Подключите канал.");
  var cat=C("Category").SelectedItem as Choice;var list=C("Playlist").SelectedItem as Choice;
  if(cat==null)throw new Exception("Обновите список категорий на вкладке «Каналы».");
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
 string NameOf(Job j){var x=data.Channels.FirstOrDefault(c=>c.Id==j.Owner);return x==null?j.Owner:x.Alias+"  /  "+x.Name;}
 Job Copy(Job a){return new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<Job>(Util.Json(a));}
 void Submit(){
  if(connecting)throw new Exception("Сначала завершите вход в Google.");
  if(data.Channels.Count==0){Page("Accounts");return;}
  Job j=null;
  if(revise!=null){
   var prior=data.Jobs.FirstOrDefault(x=>x.Key==revise);
   if(prior==null||prior.Key==activeId||Waiting(prior)&&prior.State!="Ожидает старта")throw new Exception("Задание изменилось. Нажмите «Отмена» и откройте его заново.");
   j=Copy(prior);if(prior.Committed){j.PriorWhen=prior.When;j.Committed=false;}
   Plan(j);j.FinalSent=false;
  }else{
   j=Form();
   if(data.Jobs.Any(x=>(x.File==j.File&&x.Stamp==j.Stamp||String.Equals(x.SourceFile??x.File,j.SourceFile,StringComparison.OrdinalIgnoreCase))&&x.Owner==j.Owner)&&!Ask("Это видео уже есть в истории этого канала. Загрузить ещё один экземпляр?"))return;
  }
  string text="Канал   "+NameOf(j)+"\nВидео   "+j.Title+"\nВыход   "+j.Plan()+"\nКатегория   "+j.CatLabel+"\nПлейлист   "+j.ListLabel+"\nПревью   "+(String.IsNullOrEmpty(j.Image)?"Автоматическое":Path.GetFileName(j.Image))+"\nДля детей   "+(j.Audience=="yes"?"Да":"Нет")+"\n\n"+(j.Mode==0?"После обработки YouTube опубликует видео автоматически в указанное время.":j.Mode==3?"Видео станет общедоступным после загрузки.":"Файл будет загружен с указанным доступом.")+"\n\nПодтвердить отправку на YouTube?";
  if(revise==null&&rendered!=null)text+="\n\nМонтаж: "+Path.GetFileName(rendered)+" · "+(Voice??"исходный звук")+(Checked("Burn")?" · субтитры":"");
  if(j.Mode==0&&String.IsNullOrEmpty(j.Video))text+="\n\nНачало загрузки  "+(j.Starts()<=DateTime.UtcNow?"сразу":j.Starts().ToLocalTime().ToString("dd.MM.yyyy HH:mm")+" по времени ПК")+"\nДо подтверждения расписания оставьте Кадр запущенным и компьютер включённым.";
  if(!String.IsNullOrEmpty(j.PriorWhen))text="Перенести публикацию «"+j.Title+"»?\nКанал   "+NameOf(j)+"\nНовая дата   "+j.Plan()+"\n\nПока YouTube не подтвердит изменение, действует прежнее расписание.";
  if(!String.IsNullOrEmpty(j.Targets)&&String.IsNullOrEmpty(j.Video))text+="\n\nТекст будет отправлен в Google Cloud Translation. Возможна плата. Языки  "+j.Targets;
  if(!Ask(text,"Отправка на YouTube"))return;
  if(j.Mode==0)Util.CheckTime(j);
  j.State=j.Starts()>DateTime.UtcNow?"Ожидает старта":"В очереди";j.Note="";
  if(revise!=null){data.Jobs[data.Jobs.FindIndex(x=>x.Key==revise)]=j;Edit(null);}
  else{
   data.Jobs.Add(j);ResetStudio();videoFile=null;T("VideoPath").Clear();T("Title").Clear();T("Desc").Clear();T("Tags").Clear();L("FileLabel").ToolTip=null;
   C("Audience").SelectedIndex=0;C("Artificial").SelectedIndex=0;C("Mode").SelectedIndex=0;C("Playlist").SelectedIndex=0;E<CheckBox>("Notify").IsChecked=false;FillOptions();
  }
  Save();Page("Queue");Pump();
 }
 void Edit(Job j){
  ResetStudio();revise=j==null?null:j.Key;
  E<Border>("ImageDrop").AllowDrop=j==null;E<Border>("FileDrop").AllowDrop=j==null;
  B("CutTab").IsEnabled=j==null;B("RefreshDesc").IsEnabled=j==null;
  E<StackPanel>("Advanced").IsEnabled=j==null;Stage(j!=null);MediaState(false,"До 3 минут · MP4");
  Show("AbortEdit",j!=null);E<Border>("Fields").IsEnabled=j==null;
  foreach(string n in new[]{"Timed","Now","Defaults","PickImage","RemoveImage","Lang","Targets","ChannelPick","Mode","Category","Playlist","Audience","Artificial","Notify"})E<Control>(n).IsEnabled=j==null;
  if(j==null){
   T("Title").Clear();T("Desc").Clear();T("Tags").Clear();C("Audience").SelectedIndex=0;C("Artificial").SelectedIndex=0;
   videoFile=null;T("VideoPath").Clear();L("FileLabel").Text="Перетащите видео";L("FileLabel").ToolTip=null;L("FileHint").Text="MP4, MOV, WEBM и другие";E<CheckBox>("Notify").IsChecked=false;FillOptions();Page("Queue");return;
  }
  C("ChannelPick").SelectedItem=data.Channels.First(x=>x.Id==j.Owner);T("Title").Text=j.Title;T("Desc").Text=j.Desc;T("Tags").Text=String.Join(", ",j.Tags);
  C("Category").SelectedItem=C("Category").Items.OfType<Choice>().FirstOrDefault(x=>x.Id==j.Category);
  C("Playlist").SelectedItem=C("Playlist").Items.OfType<Choice>().FirstOrDefault(x=>x.Id==j.Playlist);
  C("Mode").SelectedIndex=0;C("Audience").SelectedIndex=j.Audience=="yes"?2:1;C("Artificial").SelectedIndex=j.Artificial=="yes"?2:j.Artificial=="no"?1:0;E<CheckBox>("Notify").IsChecked=j.Notify;
  L("FileLabel").Text=Path.GetFileName(j.File);L("FileHint").Text=String.IsNullOrEmpty(j.Video)?"Продолжение загрузки":"Уже на YouTube";
  if(File.Exists(j.Image))Try(()=>{SelectImage(j.Image);E<Image>("Frame").Source=E<Image>("Thumb").Source;});
  Show("DropPrompt",false);L("StudioStatus").Text=j.Title;
  T("VideoPath").Text=j.File;T("Lang").Text=j.Lang??"ru";T("Targets").Text=j.Targets??"";E<Slider>("Lead").Value=j.Lead>0?j.Lead:15;
  C("Zone").SelectedValue=j.Zone;
  var proposed=TimeZoneInfo.ConvertTimeFromUtc(j.Time(),TimeZoneInfo.FindSystemTimeZoneById(j.Zone));
  E<DatePicker>("Day").SelectedDate=j.Time()>DateTime.UtcNow?proposed.Date:DateTime.Today.AddDays(1);T("Hour").Text=proposed.ToString("HH:mm");Page("New");
 }
 void RenderJobs(){
  var host=E<StackPanel>("Jobs");host.Children.Clear();
  int count=data.Jobs.Count(x=>!x.Committed);L("QueueCount").Text=count==0?"":count.ToString();Show("EmptyQueue",page=="History"?count==data.Jobs.Count:count==0);
  if(page=="Calendar")CalendarView();
  if(E<StackPanel>("QueuePage").Visibility!=Visibility.Visible)return;
  foreach(var j in data.Jobs.Where(x=>x.Committed==(page=="History")).OrderBy(x=>x.Key==activeId?0:x.Committed?2:1).ThenBy(x=>x.Mode==0?x.When:"")){
   StackPanel box;Card(host,out box);
   var head=new DockPanel();box.Children.Add(head);
   var state=Text(head,j.State,13,j.Committed?"#42D895":j.State=="Ошибка"?"#FF6583":"#57AFFF",true);DockPanel.SetDock(state,Dock.Right);state.Margin=new Thickness(10,4,0,0);
   Text(head,j.Title,18,"#FAFAFA",true);
   Text(box,NameOf(j)+"    ·    "+j.Plan(),14,"#D4D7E1",true);
   Text(box,j.CatLabel+"   /   "+j.ListLabel+"   /   "+(j.Size/1048576d).ToString("0.#")+" МБ",13);
   if(!j.Committed){
    var bar=new ProgressBar{Minimum=0,Maximum=100,Value=j.DonePercent(),Height=5,Foreground=Ink("#B5AAFF"),Background=Ink("#343642"),BorderThickness=new Thickness(0),Margin=new Thickness(0,7,0,8)};box.Children.Add(bar);
    Text(box,"Передано "+j.DonePercent()+" %    ·    "+Path.GetFileName(j.File),13);
   }
   if(!String.IsNullOrEmpty(j.PriorWhen))Text(box,"До подтверждения переноса действует прежнее время. Сверьте его в Studio.",13,"#FFD046");
   if(!String.IsNullOrWhiteSpace(j.Note))Text(box,j.Note,13,j.State=="Ошибка"?"#FF6583":"#A1A5AD");
   var row=new WrapPanel();box.Children.Add(row);
   if(j.Key==activeId)Btn(row,"Приостановить",()=>{if(op!=null&&j.Key==activeId)op.Cancel();});
   else if(!j.Committed){
    if(j.State=="Ожидает старта")Text(box,"Начало загрузки  "+j.Starts().ToLocalTime().ToString("dd.MM.yyyy HH:mm")+"  по времени компьютера",14,"#43AAFF");
    if(Waiting(j))Btn(row,"Пауза",()=>{j.State="На паузе";Save();RenderJobs();});
    else{
     Btn(row,"Продолжить",()=>{
      if(connecting||revise==j.Key)throw new Exception("Завершите вход или изменение времени.");
      j.State=j.Starts()>DateTime.UtcNow?"Ожидает старта":"В очереди";j.Note="";Save();Pump();RenderJobs();
     },true);
     if(j.Mode==0)Btn(row,"Изменить время",()=>{
      if(revise!=null||(!String.IsNullOrEmpty(videoFile)&&!Ask("Заменить несохранённую форму публикации?")))return;
      Edit(j);
     });
    }
   }
   if((j.Committed||j.State=="Ожидает старта")&&j.Mode==0&&j.Time()>DateTime.UtcNow.AddMinutes(1))Btn(row,"Перенести",()=>{
    if(revise!=null||(!String.IsNullOrEmpty(videoFile)&&!Ask("Заменить несохранённую форму публикации?")))return;
    Edit(j);
   });
   if(!String.IsNullOrEmpty(j.Video))Btn(row,"YouTube Studio   ↗",()=>Open("https://studio.youtube.com/video/"+Util.Esc(j.Video)+"/edit"));
   if(j.Key!=activeId&&revise!=j.Key&&j.State!="В очереди")Btn(row,"Убрать из списка",()=>{
    if(Ask("Убрать задание и его локальные данные? Вы больше не сможете продолжить его из этой очереди. Ролик и расписание в YouTube останутся без изменений.")){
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
    var j=Copy(original);var ch=data.Channels.First(x=>x.Id==j.Owner);activeId=j.Key;op=new CancellationTokenSource();var ct=op.Token;AccountCards();RenderJobs();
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
      j.State=ct.IsCancellationRequested?"На паузе":"Ошибка";j.Note=ct.IsCancellationRequested?"Перед продолжением приложение проверит состояние сессии.":Util.Friendly(e);
      if(j.FinalSent)j.Note+=" Проверьте расписание в YouTube Studio.";
     }
     report(j,true);
    }
    activeId=null;op.Dispose();op=null;RenderJobs();if(j.Committed&&page=="Queue")Notice("«"+j.Title+"» — "+j.State+". Подробности в истории.");
   }
  }catch(Exception e){Notice(Util.Friendly(e),true);}
  finally{activeId=null;op=null;busy=false;AccountCards();RenderJobs();if(quitting)Win.Close();}
 }
}
public class Start {
 [STAThread] public static int Main(string[] args){
  CultureInfo.CurrentCulture=new CultureInfo("ru-RU");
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
    if(!locked){MessageBox.Show("Кадр уже открыт. Переключитесь в окно приложения.");return 1;}
    var app=new Application();
#if TEST
    if(args.Length>0&&args[0]=="--test"){Tests.Run();return 0;}
#endif
    var vault=new Vault(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"KadrPublisher"));
    var ui=new MainUI(vault,vault.Load());
    SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(ui.Win.Dispatcher));
    app.DispatcherUnhandledException+=(s,e)=>{ui.Notice(Util.Friendly(e.Exception),true);e.Handled=true;};
    return app.Run(ui.Win);
   }catch(Exception e){
#if TEST
    Console.WriteLine(e);return 1;
#else
    MessageBox.Show(Util.Friendly(e),"Кадр",MessageBoxButton.OK,MessageBoxImage.Error);return 1;
#endif
   }finally{if(locked)mutex.ReleaseMutex();}
  }
 }
}
}
