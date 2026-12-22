using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Globalization;
using J=System.Collections.Generic.Dictionary<string,object>;
using D=System.Drawing;
using I=System.Drawing.Imaging;
namespace Kadr {
static class Extras{
 public static byte[] ImageBytes(string path,ref string mime){
  if(new FileInfo(path).Length<=2000000)return File.ReadAllBytes(path);
  using(var src=D.Image.FromFile(path)){
   double ratio=Math.Min(1,2560.0/Math.Max(src.Width,src.Height));
   var codec=I.ImageCodecInfo.GetImageEncoders().First(x=>x.MimeType=="image/jpeg");
   for(int step=0;step<6;step++,ratio*=.78){
    using(var dest=new D.Bitmap(Math.Max(1,(int)(src.Width*ratio)),Math.Max(1,(int)(src.Height*ratio)))){
     using(var g=D.Graphics.FromImage(dest)){g.Clear(D.Color.Black);g.InterpolationMode=D.Drawing2D.InterpolationMode.HighQualityBicubic;g.DrawImage(src,0,0,dest.Width,dest.Height);}
     foreach(long q in new long[]{93,85,75}){
      using(var stream=new MemoryStream())using(var opt=new I.EncoderParameters(1)){
       opt.Param[0]=new I.EncoderParameter(I.Encoder.Quality,q);dest.Save(stream,codec,opt);
       if(stream.Length<=2000000){mime="image/jpeg";return stream.ToArray();}
      }
     }
    }
   }
  }
  throw new Exception("Не удалось сжать превью.");
 }
 public static J Localize(IWire wire,CancellationToken ct,Job j,string key){
  if(String.IsNullOrWhiteSpace(key))throw new Exception("Добавьте ключ Cloud Translation в «Настройке».");
  var translations=new J();
  foreach(var code in j.Targets.Split(',')){
   var body=Encoding.UTF8.GetBytes(Util.Json(new{q=String.IsNullOrEmpty(j.Desc)?new[]{j.Title}:new[]{j.Title,j.Desc},source=j.Lang,target=code,format="text"}));
   var result=wire.Send("POST","https://translation.googleapis.com/language/translate/v2",null,"application/json; charset=utf-8",body,body.Length,new J{{"X-Goog-Api-Key",key}},ct);
   if(result.Code!=200)throw new Exception("Перевод на "+code+" не выполнен. Проверьте Cloud Translation API и ключ. HTTP "+result.Code);
   var a=Util.Items(Util.Obj(result.Result(),"data"),"translations").Select(x=>Util.Str(x,"translatedText")).ToArray();
   if(a.Length!=(String.IsNullOrEmpty(j.Desc)?1:2)||String.IsNullOrWhiteSpace(a[0]))throw new Exception("Неполный ответ перевода.");
   string desc=a.Length==1?"":a[1];
   if(a[0].Length>100||Encoding.UTF8.GetByteCount(desc)>5000)throw new Exception("Перевод на "+code+" превысил лимит текста. Сократите исходный текст.");
   translations[code]=new{title=a[0],description=desc};
  }
  return translations;
 }
}
public partial class MainUI{
 string page,authLink;
 DateTime month=new DateTime(DateTime.Today.Year,DateTime.Today.Month,1),picked=DateTime.Today;
 static List<string> TagsOf(string v){return v.Split(',','\n','\r').Select(x=>x.Trim()).Where(x=>x!="").Distinct(StringComparer.OrdinalIgnoreCase).ToList();}
 string Languages(){
  string lang=T("Lang").Text.Trim();var list=TagsOf(T("Targets").Text).Where(x=>!String.Equals(x,lang,StringComparison.OrdinalIgnoreCase)).ToList();
  foreach(var x in list.Concat(new[]{lang}))if(!Regex.IsMatch(x,"^[a-zA-Z]{2,3}(-[a-zA-Z0-9]{2,8})*$"))throw new Exception("Укажите код языка, например ru, en или de.");
  if(list.Count>0&&String.IsNullOrWhiteSpace(data.TranslationKey))throw new Exception("Для перевода подключите Cloud Translation в «Настройке» или очистите языки перевода.");
  return String.Join(",",list);
 }
 int Lead(){return (int)E<Slider>("Lead").Value;}
 void KeyStatus(){L("KeyStatus").Text=String.IsNullOrEmpty(data.TranslationKey)?"Перевод не подключён":"Ключ сохранён для этого пользователя Windows";}
 System.Windows.Forms.NotifyIcon tray;
 void InitExtra(){
  On("Tray",()=>{
   if(tray==null){
    tray=new System.Windows.Forms.NotifyIcon{Icon=D.Icon.ExtractAssociatedIcon(System.Reflection.Assembly.GetExecutingAssembly().Location)??D.SystemIcons.Application,Text="Кадр  •  Нажмите, чтобы открыть"};
    tray.Click+=(s,e)=>{Win.Show();Win.Activate();tray.Visible=false;};
    Win.Closed+=(s,e)=>{tray.Visible=false;tray.Dispose();};
   }
   tray.Visible=true;Win.Hide();
  });
  On("CalendarNav",()=>Page("Calendar"));On("HistoryNav",()=>Page("History"));On("SetupNav",()=>Page("Setup"));
  On("Prev",()=>{month=month.AddMonths(-1);picked=month;CalendarView();});
  On("Next",()=>{month=month.AddMonths(1);picked=month;CalendarView();});
  On("Today",()=>{picked=DateTime.Today;month=picked.AddDays(1-picked.Day);CalendarView();});
  On("TranslateConsole",()=>Open("https://console.cloud.google.com/apis/library/translate.googleapis.com"));
  On("SaveKey",()=>{var b=E<PasswordBox>("TranslationKey");if(!Regex.IsMatch(b.Password.Trim(),"^[a-zA-Z0-9_-]{20,200}$"))throw new Exception("Проверьте ключ Translation API.");data.TranslationKey=b.Password.Trim();Save();b.Clear();KeyStatus();});
  On("ClearKey",()=>{data.TranslationKey=null;Save();KeyStatus();});KeyStatus();
  On("CopyAuth",()=>{if(connecting&&authLink!=null){Clipboard.SetText(authLink);Notice("Вставьте ссылку в адресную строку профиля на этом компьютере.");}});
  On("Defaults",()=>{
   var c=C("ChannelPick").SelectedItem as Channel;if(c==null)return;
   TimeValue();string langs=Languages();
   c.PreferredCategory=((Choice)C("Category").SelectedItem).Id;c.PreferredList=((Choice)C("Playlist").SelectedItem).Id;
   c.Lead=Lead();c.PreferredZone=(string)C("Zone").SelectedValue;c.PreferredTime=T("Hour").Text.Trim();
   c.Lang=T("Lang").Text.Trim();c.Targets=langs;c.Audience=C("Audience").SelectedIndex;c.Artificial=C("Artificial").SelectedIndex;c.Notify=E<CheckBox>("Notify").IsChecked==true;
   Save();Notice("Настройки сохранены для «"+c.Alias+"».");
  });
  E<Slider>("Lead").ValueChanged+=(s,e)=>ShowWhen();
  E<RadioButton>("Timed").Checked+=(s,e)=>C("Mode").SelectedIndex=0;
  E<RadioButton>("Now").Checked+=(s,e)=>{if(C("Mode").SelectedIndex==0)C("Mode").SelectedIndex=1;};
  T("Desc").TextChanged+=(s,e)=>{int n=Encoding.UTF8.GetByteCount(T("Desc").Text.Trim());L("Bytes").Text=n+" / 5000 байт";L("Bytes").Foreground=Ink(n>5000?"#FF5757":"#A3A6B0");};
  T("Tags").TextChanged+=(s,e)=>{var a=TagsOf(T("Tags").Text);int n=a.Sum(x=>x.Length+(x.Contains(" ")?2:0))+Math.Max(0,a.Count-1);L("TagCount").Text=n+" / 500";L("TagCount").Foreground=Ink(n>500?"#FF5757":"#A3A6B0");};
  T("VideoPath").TextChanged+=(s,e)=>{var v=T("VideoPath").Text.Trim().Trim('"');Show("PathHint",v=="");if(v!=videoFile){if(videoFile!=null&&revise==null)ResetStudio();videoFile=null;L("FileLabel").Text="MP4, MOV, MKV, AVI, WEBM, M4V";L("FileHint").Text="";}};
  T("VideoPath").KeyDown+=(s,e)=>{if(e.Key==System.Windows.Input.Key.Enter){e.Handled=true;Try(()=>SelectFile(T("VideoPath").Text.Trim().Trim('"')));}};
  T("VideoPath").LostFocus+=(s,e)=>{var v=T("VideoPath").Text.Trim().Trim('"');if(revise==null&&v!=videoFile&&File.Exists(v))Try(()=>SelectFile(v));else if(videoFile!=null)Show("PathRow",false);};
 }
 void ApplyDefaults(Channel c){
  var cat=c.Categories.FirstOrDefault(x=>x.Id==c.PreferredCategory);if(cat!=null)C("Category").SelectedItem=cat;
  var pl=c.Lists.FirstOrDefault(x=>x.Id==c.PreferredList);if(pl!=null)C("Playlist").SelectedItem=pl;
  E<Slider>("Lead").Value=c.Lead>0?c.Lead:15;
  if(videoFile==null)T("Lang").Text=c.Lang??"ru";T("Targets").Text=c.Targets??"";
  C("Zone").SelectedValue=c.PreferredZone??TimeZoneInfo.Local.Id;
  T("Hour").Text=c.PreferredTime??"21:00";
  C("Audience").SelectedIndex=c.Audience;C("Artificial").SelectedIndex=c.Artificial;E<CheckBox>("Notify").IsChecked=c.Notify;
 }
 static bool Waiting(Job j){return j.State=="В очереди"||j.State=="Обработка видео"||j.State=="Ожидает старта";}
 static bool Ready(Job j){return !j.Committed&&Waiting(j)&&j.Starts()<=DateTime.UtcNow&&j.RetryUtc<=DateTime.UtcNow.Ticks;}
 void Tick(){
  if(!busy&&!connecting&&!quitting&&data.Jobs.Any(Ready))Pump();
 }
 void Nav(string name){
  page=name;
  if(name=="Calendar"||name=="History"||name=="Setup")L("Heading").Text=name=="Calendar"?"Календарь":name=="History"?"История":"Настройки";
  foreach(string n in new[]{"Setup","Accounts","Queue","New","Calendar","History"}){
   if(n!="History")Show(n+"Page",n==name||(n=="Queue"&&name=="History"));
   var b=B((n=="New"?"Create":n)+"Nav");b.Foreground=Ink(n==name?"#C9BFFF":"#B3B4BF");b.Background=Ink(n==name?"#302C42":"Transparent");
  }
  Show("Subheading",name=="Queue"||name=="History"||name=="Calendar");
  L("Subheading").Text=name=="Queue"?"Таймер работает, пока Кадр открыт.":name=="History"?"Сохранённые операции. Проверяйте доступ в YouTube Studio.":"Время компьютера.";
  if(name=="Calendar")CalendarView();
 }

 DateTime DayOf(Job j){DateTime d;if(j.Mode==0)return j.Time().ToLocalTime();return DateTime.TryParse(j.Created,out d)?d.ToLocalTime():DateTime.MinValue;}
 int Kind(Job j){return j.State=="Ошибка"?2:j.Committed&&(j.Mode!=0||j.Time()<=DateTime.UtcNow)?0:1;}
 void CalendarView(){
  var host=E<UniformGrid>("Dates");host.Children.Clear();
  var ru=new CultureInfo("ru-RU");L("Month").Text=ru.TextInfo.ToTitleCase(month.ToString("MMMM yyyy",ru));
  var colors=new[]{"#39D789","#FFD046","#FF5555","#90949C"};
  var legend=E<WrapPanel>("Legend");legend.Children.Clear();
  int li=0;foreach(string n in new[]{"Завершено или дата прошла","В плане","Ошибка","Свободно"})Text(legend,"●  "+n+"      ",13,colors[li++]);
  foreach(string n in new[]{"Пн","Вт","Ср","Чт","Пт","Сб","Вс"})Text(host,n,16,"#A6A7AE",true).HorizontalAlignment=HorizontalAlignment.Center;
  int start=((int)month.DayOfWeek+6)%7,total=((DateTime.DaysInMonth(month.Year,month.Month)+start+6)/7)*7;
  var dated=data.Jobs.ToLookup(x=>DayOf(x).Date);
  for(int i=0;i<total;i++){
   DateTime date=month.AddDays(i-start);var list=dated[date];
   var line=new StackPanel{Orientation=Orientation.Horizontal};
   Text(line,date.Day.ToString(),15,date.Month==month.Month?"#FAFAFA":"#838997",true);
   if(!list.Any()&&date.Month==month.Month)Text(line,"  ●",13,colors[3]);
   foreach(var g in list.GroupBy(Kind))Text(line,"  ● "+g.Count(),13,colors[g.Key]);
   var btn=new Button{Content=line,Margin=new Thickness(5,4,5,8),Padding=new Thickness(1,9,1,5),BorderThickness=new Thickness(1),BorderBrush=Ink(date==DateTime.Today?"#B5AAFF":"#464853"),Background=Ink(date==picked?"#30323B":"#131720")};
   btn.Click+=(s,e)=>{picked=date;month=date.AddDays(1-date.Day);CalendarView();};host.Children.Add(btn);
  }
  var day=E<StackPanel>("Agenda");day.Children.Clear();var row=new WrapPanel();day.Children.Add(row);
  Text(row,picked.ToString("d MMMM",ru)+"     ",20,"#FAFAFA",true).Margin=new Thickness(5,9,0,10);
  if(picked>=DateTime.Today&&revise==null)Btn(row,"＋  На эту дату",()=>{Page("New");E<DatePicker>("Day").SelectedDate=picked;E<RadioButton>("Timed").IsChecked=true;});
  foreach(var job in dated[picked].OrderBy(DayOf)){
   var entry=new WrapPanel();day.Children.Add(entry);
   Text(entry,DayOf(job).ToString("HH:mm")+"   "+job.Title+"   ·   "+NameOf(job)+"   ·   "+job.State+"    ",15,colors[Kind(job)]).Margin=new Thickness(5,12,0,6);
   Btn(entry,job.Committed?"История":"Очередь",()=>Page(job.Committed?"History":"Queue"));
  }
 }
}
}
