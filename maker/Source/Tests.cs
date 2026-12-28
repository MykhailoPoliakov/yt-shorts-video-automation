using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Web;
using J=System.Collections.Generic.Dictionary<string,object>;
namespace Kadr {
class BrandWire:IWire {
 public string Id="UCdemo",Banner="";
 public int Writes,Images;
 public bool RejectImage;
 public J Current=new J{{"country","FR"},{"defaultLanguage","fr"},{"keywords","old"},{"title","immutable"},{"unsubscribedTrailer","abcdefghijk"}};
 public Resp Send(string method,string url,string token,string type,byte[] bytes,int count,J headers,CancellationToken cancel){
  if(url.StartsWith("https://api.openai.com/")&&method=="GET"){
   Tests.Must(url.EndsWith("/v1/models/gpt-6.3-astra")&&token==Key,"free OpenAI key check");
   return new Resp(200,"{}");
  }
  if(url.StartsWith("https://api.openai.com/")){
   Tests.Must(method=="POST"&&token==Key&&headers==null,"OpenAI credentials isolated");
   var request=Util.Parse(Encoding.UTF8.GetString(bytes));
   if(url.EndsWith("/responses")){
    Tests.Must(Util.Str(request,"model")=="gpt-6.3-astra"&&Util.Str(request,"input").Contains("Roblox moments")&&
      Util.Str(request,"store")=="False"&&Util.Obj(Util.Obj(request,"text"),"format")!=null,"Astra topic and structured response");
    string draft=Util.Json(new{name="Pixel Pop",handle="@PixelPop",description="Parkour jumps and surprises.",
     keywords="parkour \"Roblox moments\"",art="colorful",avatar="mascot",banner="skyline"});
    return new Resp(200,Util.Json(new{status="completed",output=new[]{new{content=new[]{new{type="output_text",text=draft}}}}}));
   }
   Tests.Must(url.EndsWith("/images/generations")&&Util.Str(request,"prompt").Contains("colorful"),"image art direction");
   Images++;if(RejectImage)return new Resp(403);
   return new Resp(200,Util.Json(new{data=new[]{new{b64_json=Convert.ToBase64String(File.ReadAllBytes("testing/cover.png"))}}}));
  }
  Tests.Must(Api.Trusted(url)&&token=="channel-token"&&headers==null,"OAuth only for channel edits");
  if(method=="GET"&&url.Contains("channels?mine=true"))return new Resp(200,Util.Json(new{items=new[]{
    new{id=Id,brandingSettings=new{channel=Current,image=new{bannerExternalUrl=Banner}}}}}));
  Writes++;
  if(method=="PUT"&&url==Api.Root+"channels?part=brandingSettings"){
   var body=Util.Parse(Encoding.UTF8.GetString(bytes));
   Tests.Must(Util.Str(body,"id")==Id,"exact channel target");
   Current=Util.Obj(Util.Obj(body,"brandingSettings"),"channel");
   return new Resp(200);
  }
  if(url==Api.Upload+"watermarks/set?uploadType=multipart&channelId="+Id){
   Tests.Must(method=="POST"&&type.StartsWith("multipart/related")&&Encoding.ASCII.GetString(bytes,0,200).Contains("offsetFromStart"),
     "watermark upload with timing metadata");
   return new Resp(204);
  }
  Tests.Must(method=="POST"&&url==Api.Upload+"channelBanners/insert?uploadType=media"&&type=="image/jpeg","banner media request");
  using(var image=System.Drawing.Image.FromStream(new MemoryStream(bytes)))
   Tests.Must(image.Width==2560&&image.Height==1440&&count<=6291456,"banner dimensions and size");
  Banner="https://example.invalid/new";return new Resp(200,Util.Json(new{url=Banner}));
 }
 public static readonly string Key="sk-"+new string('x',48);
}
public partial class MainUI {
 public void BrandTest(){
  var innerWire=wire;string previous=makerEnv;
  var mock=new BrandWire();wire=mock;
  makerEnv=Path.Combine("testing",".env."+Guid.NewGuid().ToString("N"));
  try{
   ApiKeyFile.YouTube.Write(makerEnv,Mock.PublicKey);
   Page("Setup");
   E<PasswordBox>("AIKey").Password=BrandWire.Key;
   B("SaveAI").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
   Tests.Must(ApiKeyFile.OpenAI.Read(makerEnv)==BrandWire.Key&&ApiKeyFile.YouTube.Read(makerEnv)==Mock.PublicKey&&
    !Util.Json(data).Contains(BrandWire.Key)&&E<PasswordBox>("AIKey").Password=="","independent .env keys");
   Drain();
   Tests.Must(L("AIStatus").Text.Contains("Connected"),"saved OpenAI key is verified");
   Capture("setup-connected",940,1400);
   Page("Accounts");
   GenerateBrand(null);
   Tests.Must(brand==null&&brandWork==null,"topic required");
   T("BrandTopic").Text="Roblox moments";
   GenerateBrand(null);Drain();
   Tests.Must(brand!=null&&T("BrandHandle").Text=="@PixelPop"&&mock.Images==2&&mock.Writes==0&&
    ((BitmapSource)E<Image>("BrandAvatar").Source).PixelWidth==800&&Checked("ApplyBanner"),"draft only with exportable art");
   Capture("channel-kit",940,1030);
   mock.RejectImage=true;
   var previousAvatar=avatarBytes;GenerateBrand("avatar");Drain();
   Tests.Must(avatarBytes==previousAvatar&&L("BrandStatus").Text.Contains("403"),"art failure preserves draft");
   var channel=new Channel{Id="UCdemo",Access="channel-token",Until=DateTime.UtcNow.AddMinutes(10)};
   var api=new Api(channel,mock,CancellationToken.None,()=>{});
   var edits=new J{{"description",T("BrandDescription").Text}};
   mock.Id="UCwrong";bool blocked=false;
   try{api.ApplyProfile(edits,bannerBytes);}catch(Exception){blocked=true;}
   Tests.Must(blocked&&mock.Writes==0,"wrong channel blocked before changes");
   mock.Id=channel.Id;api.ApplyProfile(edits,bannerBytes);
   Tests.Must(mock.Writes==2&&Util.Str(mock.Current,"description")==T("BrandDescription").Text&&
    Util.Str(mock.Current,"country")=="FR"&&Util.Str(mock.Current,"keywords")=="old"&&!mock.Current.ContainsKey("title")&&
    Util.Str(mock.Current,"unsubscribedTrailer")=="abcdefghijk","branding merge, verified edits and banner upload");
   Tests.Must(!Checked("ApplyWatermark"),"video watermark requires explicit selection");
   api.ApplyProfile(new J(),null,avatarBytes);
   Tests.Must(mock.Writes==3,"watermark only");
   SaveAstraKey(null);
   Tests.Must(ApiKeyFile.YouTube.Read(makerEnv)==Mock.PublicKey&&ApiKeyFile.OpenAI.Read(makerEnv)=="","remove only OpenAI key");
   Console.WriteLine("PASS Astra profile, artwork, independent keys, verified channel edits and identity guard");
  }finally{
   File.Delete(makerEnv);makerEnv=previous;wire=innerWire;
   brand=null;T("BrandTopic").Clear();Show("BrandDraft",false);BrandStatus("");UpdateKey();
  }
 }
 public void YouTubeKeyTest(){
  string previous=makerEnv;
  var originalWire=wire;
  makerEnv=Path.Combine("testing",".env."+Guid.NewGuid().ToString("N"));
  var mock=new Mock();wire=mock;
  try{
   Page("Setup");
   var box=E<PasswordBox>("YouTubeKey");
   Tests.Must(!B("SaveYouTubeKey").IsEnabled&&
    ApiKeyFile.YouTube.Read(makerEnv)=="","key setup needs neither a channel nor OAuth");
   box.Password=Mock.PublicKey;
   B("SaveYouTubeKey").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
   Tests.Must(ApiKeyFile.YouTube.Read(makerEnv)==Mock.PublicKey&&box.Password==""&&data.Channels.Count==0&&
    !Util.Json(data).Contains(Mock.PublicKey)&&!L("YouTubeKeyStatus").Text.Contains(Mock.PublicKey),"save without exposing or connecting a channel");
   string original="# YOUTUBE_API_V3=ignored\r\nOTHER='привет # 1'\r\nexport YOUTUBE_API_V3 = \"old_public_key_for_testing\"  # keep\r\nLAST=untouched";
   File.WriteAllText(makerEnv,original,Encoding.UTF8);
   Page("Setup");
   Tests.Must(ApiKeyFile.YouTube.Read(makerEnv)=="old_public_key_for_testing"&&box.Password=="","read quoted key without displaying it");
   box.Password="not a key";
   B("SaveYouTubeKey").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
   Tests.Must(File.ReadAllText(makerEnv)==original&&E<Border>("Notice").Visibility==Visibility.Visible,"invalid key leaves file intact");
   box.Password="YOUTUBE_API_V3="+Mock.PublicKey;
   B("SaveYouTubeKey").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
   var expected=original.Replace("\"old_public_key_for_testing\"",Mock.PublicKey);
   Tests.Must(File.ReadAllBytes(makerEnv).SequenceEqual(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(expected))),
    "replace only the key, preserving unrelated values, UTF-8 BOM, comments and line endings");
   Drain();mock.PublicReads=0;
   B("CheckYouTubeKey").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Drain();
   Tests.Must(L("YouTubeKeyStatus").Text.Contains("Key verified")&&mock.PublicReads==1&&mock.Refresh==0,"public API key check without OAuth");
   Capture("youtube-key",830,560);
   mock.DenyKey=true;
   B("CheckYouTubeKey").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Drain();
   Tests.Must(L("YouTubeKeyStatus").Text.Contains("Access denied")&&!L("YouTubeKeyStatus").Text.Contains(Mock.PublicKey),"safe key error");
   var channel=new Channel{Region="FR",Access="TEST_ACCESS",Until=DateTime.UtcNow.AddMinutes(10)};
   var api=new Api(channel,mock,CancellationToken.None,()=>{});
   api.Options(Mock.PublicKey);
   Tests.Must(mock.PublicReads==3&&mock.Calls.Count(x=>x.Contains("videoCategories"))==1&&channel.Lists.Count==2,"authorized refresh survives rejected key");
   mock.DenyKey=false;mock.Lists=0;mock.Calls.Clear();api.Options(Mock.PublicKey);
   Tests.Must(mock.PublicReads==4&&!mock.Calls.Any(x=>x.Contains("videoCategories"))&&channel.Categories.Count==2&&channel.Lists.Count==2,"public categories, private playlists");
   SaveYouTubeKey(null);
   Tests.Must(ApiKeyFile.YouTube.Read(makerEnv)==""&&File.ReadAllText(makerEnv)==expected.Replace(Mock.PublicKey,""),"remove just the key");
   ApiKeyFile.YouTube.Write(makerEnv,Mock.PublicKey);
   Tests.Must(File.ReadAllText(makerEnv).Contains(Mock.PublicKey+"   # keep"),"restore a key before a comment");
   File.WriteAllText(makerEnv,"FIRST=a\nLAST=b");
   ApiKeyFile.YouTube.Write(makerEnv,Mock.PublicKey);
   Tests.Must(File.ReadAllText(makerEnv)=="FIRST=a\nLAST=b\nYOUTUBE_API_V3="+Mock.PublicKey+"\n","append a missing key on a new line");
   Submit();
   Tests.Must(page=="Setup","upload shortcut opens sign-in");
   Capture("channel-login",1000,750);
   Drain();
   Console.WriteLine("PASS Channels key storage, public API checks, OAuth isolation and fallback");
  }finally{File.Delete(makerEnv);makerEnv=previous;wire=originalWire;}
 }
 public void MakerImportTest(){
  string root=Path.Combine(Path.GetFullPath("testing"),"maker-"+Guid.NewGuid().ToString("N"));
   string dir=Path.Combine(root,"generators","yt_shorts_top_five","output","sample"),path=Path.Combine(dir,"sample.mp4");
   string broken=Path.Combine(root,"generators","yt_shorts_top_five","output","broken");
   string partial=Path.Combine(root,"generators","yt_shorts_top_five","output",".short-incomplete");
  Directory.CreateDirectory(dir);
  try{
   File.WriteAllBytes(path,new byte[]{1,2,3});
   File.Copy(Path.GetFullPath("testing/cover.png"),Path.Combine(dir,"thumbnail.png"));
   File.WriteAllText(Path.Combine(dir,"metadata.json"),Util.Json(new {
    video_file="sample.mp4",thumbnail_file="thumbnail.png",title="Crazy Roblox Escape",description="A surprising escape.",tags=new[]{"Roblox","escape"}
   }),Encoding.UTF8);
   Directory.CreateDirectory(broken);File.WriteAllText(Path.Combine(broken,"metadata.json"),"not json");
   Directory.CreateDirectory(partial);File.WriteAllText(Path.Combine(partial,"metadata.json"),"not json");
   var bundles=ReadAllBundles(root);
   Tests.Must(bundles.Count==2&&bundles.Any(x=>x.Video==path&&x.Error==null)&&
    bundles.Any(x=>x.Folder==broken&&x.Error!=null),"persistent queue ignores partial and reports invalid bundles");
   string args=MakerArguments(root,"",3);
   Tests.Must(args.Contains("-v --auto -b -c 3")&&MakerArguments(root,"Scary Roblox",2).Contains("\"Scary Roblox\" -b -c 2"),
    "sequential batch arguments");
   var detailed=E<CheckBox>("DetailedLog");
   AddLog("  Searching TikTok...");AddLog("[debug] tiktok_finder: Candidate: url");
   Tests.Must(detailed.IsChecked==false&&T("MakerLog").Text.Contains("Searching")&&!T("MakerLog").Text.Contains("Candidate"),
    "short log hides details");
   detailed.IsChecked=true;
   Tests.Must(data.DetailedLog&&T("MakerLog").Text.Contains("Searching")&&T("MakerLog").Text.Contains("Candidate"),
    "detailed switch shows earlier details");
   detailed.IsChecked=false;
   Tests.Must(!data.DetailedLog&&!T("MakerLog").Text.Contains("Candidate"),"switch back to short log");
   var styles=E<ListBox>("MakerTextStyle");
   Tests.Must((string)styles.SelectedValue=="classic"&&args.EndsWith("--text-style classic"),"classic is the default");
   foreach(string id in new[]{"podium","rush","classic"}){
    styles.SelectedValue=id;
    Capture("style-"+id,980,710);
    var selected=(TextStyleChoice)styles.SelectedItem;
    Tests.Must(selected!=null&&selected.Id==id&&selected.Heading.PixelWidth>0&&
     E<Image>("StylePreview").Source==selected.Preview&&MakerArguments(root,"Roblox",2).EndsWith("--text-style "+id),
     "text style preview and batch argument: "+id);
   }
   T("MakerCount").Text="0";StartMaker();
   Tests.Must(makerProcess==null&&E<Border>("Notice").Visibility==Visibility.Visible,"invalid batch count");
   T("MakerCount").Text="1";testProjectRoot=root;Page("Queue");
   var cards=E<StackPanel>("GeneratedQueue").Children.OfType<Border>().Select(b=>(StackPanel)b.Child);
   var card=cards.First(b=>b.Children.OfType<TextBlock>().Any(t=>t.Text=="Crazy Roblox Escape"));
   card.Children.OfType<WrapPanel>().First().Children.OfType<Button>().First().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
   Tests.Must(page=="New"&&generatedReady,"queue opens video for review");
   var frame=E<Image>("Frame").Source;
   styles.SelectedValue="rush";
   Tests.Must(E<Grid>("DropPrompt").Visibility==Visibility.Collapsed&&E<Image>("Frame").Source==frame,
    "style does not replace an imported video");
   styles.SelectedValue="classic";
   Tests.Must(UploadFile()==path&&T("Title").Text=="Crazy Roblox Escape"&&
    T("Desc").Text=="A surprising escape."&&T("Tags").Text=="Roblox, escape"&&
    thumbFile==Path.Combine(dir,"thumbnail.png")&&posting,"generated bundle import");
   Tests.Must(T("Title").IsReadOnly&&T("Desc").IsReadOnly&&T("Tags").IsReadOnly&&
    E<Expander>("ManualEditor").Visibility==Visibility.Collapsed&&
    B("PickImage").Visibility==Visibility.Collapsed&&E<Image>("Frame").Source!=null&&
    C("Mode").SelectedIndex==-1&&C("Audience").SelectedIndex==0,"automatic review UI");
   Capture("generated",980,710);
   File.SetLastWriteTimeUtc(path,DateTime.UtcNow.AddMinutes(-2));
   bool blocked=false;try{UploadFile();}catch(Exception){blocked=true;}
   Tests.Must(blocked,"modified generated file blocked");
   blocked=false;try{ImportGenerated(root,Path.Combine(root,"outside.mp4"));}catch(Exception){blocked=true;}
   Tests.Must(blocked,"outside generated path blocked");
   ResetStudio();T("VideoPath").Clear();T("Title").Clear();T("Desc").Clear();T("Tags").Clear();Stage(false);
   Console.WriteLine("PASS generated bundle import and stale file protection");
  }finally{
   testProjectRoot=null;
   File.Delete(path);File.Delete(Path.Combine(dir,"metadata.json"));File.Delete(Path.Combine(dir,"thumbnail.png"));
   File.Delete(Path.Combine(broken,"metadata.json"));Directory.Delete(broken);
   File.Delete(Path.Combine(partial,"metadata.json"));Directory.Delete(partial);
   Directory.Delete(dir);Directory.Delete(OutputFolder(root,"yt_shorts_top_five"));
   Directory.Delete(Path.Combine(root,"generators","yt_shorts_top_five"));Directory.Delete(Path.Combine(root,"generators"));Directory.Delete(root);
  }
 }
 void Drain(){
  var until=DateTime.UtcNow.AddSeconds(12);
  while((busy||brandWork!=null||statusCheck!=null||checks.Values.Any(c=>c.Ok==null))&&DateTime.UtcNow<until){
   var frame=new System.Windows.Threading.DispatcherFrame();
   Win.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,new Action(()=>frame.Continue=false));
   System.Windows.Threading.Dispatcher.PushFrame(frame);Thread.Sleep(10);
  }
  Tests.Must(!busy&&brandWork==null&&statusCheck==null&&checks.Values.All(c=>c.Ok!=null),"operation timeout");
 }
 public void ExtrasTest(Job sample){
  var late=Copy(sample);late.When=Util.Utc(DateTime.UtcNow.AddMinutes(-2));late.Video="ABCabc1234q";
  late.Committed=true;late.State="Запланировано";
  Tests.Must(Kind(late)!=0,"elapsed schedule is not confirmation");
  late.State="Опубликовано";Publication.Restore(late);
  Tests.Must(!late.VerifiedPublic()&&late.PublicationLabel()=="Unverified"&&late.NextCheckUtc>0,"legacy records require evidence");
  var statusWire=new Mock{at=late.When};
  var read=new Api(data.Channels.First(),statusWire,CancellationToken.None,()=>{});
  Action observe=()=>{
   J info;read.ReadStatuses(new[]{late}).TryGetValue(late.Video,out info);
   Publication.Observe(late,info,DateTime.UtcNow);
  };
  observe();
  Tests.Must(Kind(late)==2&&late.Observed=="private"&&late.CheckFailures==1,"private after deadline is not published");
  long later=late.NextCheckUtc;observe();
  Tests.Must(late.NextCheckUtc>later&&late.CheckFailures==2,"status retry backs off");
  statusWire.at=Util.Utc(DateTime.UtcNow.AddDays(1));observe();
  Tests.Must(Kind(late)==2&&late.Observed=="changed","external schedule change");
  statusWire.at="";statusWire.privacy="unlisted";observe();
  Tests.Must(Kind(late)==2&&late.Observed=="unlisted","unlisted after deadline");
  statusWire.privacy="public";statusWire.Processing=true;observe();
  Tests.Must(Kind(late)!=0&&!late.VerifiedPublic(),"public processing pending");
  statusWire.Processing=false;observe();
  Tests.Must(Kind(late)==0&&late.VerifiedPublic()&&late.State=="Опубликовано"&&late.PublishedUtc=="2026-02-02T18:00:00Z","public verification and release time");
  Publication.Unknown(late,DateTime.UtcNow,"No connection.");
  Tests.Must(!late.VerifiedPublic()&&Kind(late)!=0&&late.NextCheckUtc>DateTime.UtcNow.Ticks,"unknown is not public");
  statusWire.failedStatus="rejected";observe();
  Tests.Must(!late.VerifiedPublic()&&late.Observed=="failed","rejected processing");
  statusWire.failedStatus="";statusWire.Missing=true;observe();
  Tests.Must(!late.VerifiedPublic()&&late.Observed=="missing","missing video");
  statusWire.Missing=false;statusWire.videoOwner="UC_other";observe();
  Tests.Must(!late.VerifiedPublic()&&late.Observed=="unknown","wrong video owner");
  statusWire.videoOwner=late.Owner;statusWire.videoId="Other";observe();
  Tests.Must(!late.VerifiedPublic()&&late.Observed=="missing","wrong video ID");
  statusWire.videoId=late.Video;late.Mode=1;statusWire.privacy="private";observe();
  Tests.Must(Kind(late)==4&&!late.NeedsAttention()&&late.PublicationLabel()=="Private","intentional private non-green");
  Tests.Must(statusWire.Calls.All(x=>x.StartsWith("GET ")),"read-only status checks");
  Console.WriteLine("PASS legacy, due private, drift, unlisted, processing, public, unavailable, identity and read-only reconciliation");
  Tests.Must(sample.Lead==15&&!Ready(sample)&&sample.Starts()==sample.Time().AddMinutes(-15),"scheduled lead");
  var due=Copy(sample);due.When=Util.Utc(DateTime.UtcNow.AddMinutes(10));due.State="Ожидает старта";
  Tests.Must(Ready(due),"inside lead");due.State="На паузе";Tests.Must(!Ready(due),"paused");
  Tests.Must(TagsOf("один, два\r\nОДИН\nтри").Count==3&&L("Bytes").Text.StartsWith(Encoding.UTF8.GetByteCount(sample.Desc)+" /"),"counters");
  B("Defaults").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
  Tests.Must(vault.Load().Channels.First().Lead==15,"saved channel settings");
  var path="testing/big.png";File.Copy(sample.Image,path,true);using(var f=File.OpenWrite(path))f.SetLength(2300000);
  string mime="image/png";var bytes=Extras.ImageBytes(path,ref mime);
  Tests.Must(bytes.Length<=2000000&&bytes[0]==255&&bytes[1]==216&&mime=="image/jpeg","compress");
  due.Targets="en,de";Tests.Must(Extras.Localize(new Mock(),CancellationToken.None,due,"TEST_KEY").Count==2,"localization");
  Console.WriteLine("PASS lead, pause, counters, defaults, thumbnail compression and translations");
 }
 public void PumpTest(Job sample){
  data.Jobs.Clear();
  var a=Copy(sample);a.Key="queue1";var b=Copy(sample);b.Key="queue2";b.When=Util.Utc(b.Time().AddHours(1));b.Image=null;b.Mode=1;
  data.Jobs.Add(a);data.Jobs.Add(b);
  var gone=Copy(a);gone.Key="gone";gone.Owner="missing";gone.When=Util.Utc(DateTime.UtcNow.AddMinutes(2));data.Jobs.Add(gone);
  var m=new Mock{Cut=false,Processing=true};wire=m;
  Page("Queue");Pump();Drain();
  Tests.Must(!data.Jobs[0].Committed&&data.Jobs[0].State=="Обработка видео"&&data.Jobs[1].Committed&&m.Created==2,"waiting does not block next job");
  Tests.Must(data.Jobs[2].State=="Ошибка"&&data.Jobs[2].Note.Contains("Reconnect"),"missing profile isolated");
  m.Processing=false;data.Jobs[0].RetryUtc=0;Pump();Drain();
  Tests.Must(data.Jobs[0].Committed&&m.Created==2&&vault.Load().Jobs[0].Committed&&m.SetTime==1,"queue resumption");
  Edit(data.Jobs[0]);Tests.Must(revise=="queue1"&&C("Zone").SelectedValue.ToString()==sample.Zone,"editing");Edit(null);
  var x=data.Jobs[0];x.PriorWhen=x.When;x.When=Util.Utc(x.Time().AddHours(2));x.FinalSent=false;x.Committed=false;x.State="В очереди";Pump();Drain();
  Tests.Must(data.Jobs[0].Committed&&m.Created==2&&m.SetTime==2&&m.at==x.When,"reschedule without upload");
  x=data.Jobs[0];x.PriorWhen=x.When;x.When=Util.Utc(x.Time().AddHours(2));x.FinalSent=false;x.Committed=false;x.State="В очереди";m.at=Util.Utc(DateTime.UtcNow.AddDays(40));Pump();Drain();
  Tests.Must(!data.Jobs[0].Committed&&m.SetTime==2&&data.Jobs[0].State=="Ошибка","schedule conflict");
  Console.WriteLine("PASS WPF queue, parallel processing wait, vault and schedule change conflict");
  var pending=Copy(sample);pending.FinalSent=true;pending.State="Ошибка";pending.Video=m.videoId;
  pending.When=Util.Utc(DateTime.UtcNow.AddMinutes(-3));pending.Key="uncertain";
  data.Jobs.Clear();data.Jobs.Add(pending);
  m.at="";m.privacy="public";m.Calls.Clear();
  using(var gate=new ManualResetEventSlim(false)){
   m.ReadGate=gate;
   RefreshPublicationStatus(pending);RefreshPublicationStatus(pending);gate.Set();Drain();
   m.ReadGate=null;
  }
  Tests.Must(pending.VerifiedPublic()&&pending.Committed&&vault.Load().Jobs[0].VerifiedPublic(),"verified lost visibility reply persisted");
  Tests.Must(m.Calls.Count==2&&m.Calls.All(call=>call.StartsWith("GET ")),"single read-only check on double-click");
  m.Wrong=true;RefreshPublicationStatus();Drain();
  Tests.Must(!pending.VerifiedPublic()&&pending.Observed=="unknown"&&pending.NeedsAttention(),"wrong profile cannot confirm publication");
  m.Wrong=false;m.privacy="private";RefreshPublicationStatus();Drain();
  Tests.Must(pending.Observed=="private"&&Kind(pending)==2,"private after public shown as changed");
  Console.WriteLine("PASS asynchronous read-only queue checks, single-flight and stale visibility correction");
 }
 public Job Populate(string v,string thumb){
  Page("New");SelectFile(v,false);SelectImage(thumb);
  T("Title").Text="Одна ночь в пустом доме";T("Desc").Text="Съёмка погони и проверка игры в Roblox.\nГлава 1 — Ночной маршрут.";
  T("Tags").Text="игры, Roblox, игры, короткое видео";
  C("Mode").SelectedIndex=0;
  C("Playlist").SelectedIndex=1;C("Audience").SelectedIndex=1;C("Artificial").SelectedIndex=1;
  C("Category").SelectedIndex=1;C("Zone").SelectedValue="Romance Standard Time";
  // This queue fixture stands in for an already exported Short. StudioTests encodes real files.
  studio=new Studio(v);rendered=v;renderStamp=File.GetLastWriteTimeUtc(v).Ticks;
  Stage(true);return Form();
 }
 public void Capture(string name,int w=1210,int h=875){
  var size=new Size(w,h);
  Root.Measure(size);Root.Arrange(new Rect(size));Root.UpdateLayout();
  var target=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
  target.Render(Root);
  var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(target));
  using(var f=File.Create("testing/"+name+".png"))encoder.Save(f);
 }
}
class ClientWire:IWire {
 public string Error="invalid_grant";
 public Resp Send(string method,string url,string token,string type,byte[] bytes,int count,J headers,CancellationToken cancel){
  Tests.Must(method=="POST"&&url==Auth.TokenUrl&&token==null&&Encoding.UTF8.GetString(bytes).Contains("code=maker-check"),"harmless client check");
  return new Resp(400,"{\"error\":\""+Error+"\"}");
 }
}
public partial class MainUI {
 public void ClientTest(){
  var previous=wire;var mock=new ClientWire();wire=mock;
  string path=Path.Combine("testing","client-"+Guid.NewGuid().ToString("N")+".json");
  File.WriteAllText(path,"{\"installed\":{\"client_id\":\"mock.apps.googleusercontent.com\",\"client_secret\":\"TEST_SECRET\"}}");
  try{
   Page("Setup");
   SelectJson(path);Drain();
   Tests.Must(data.GoogleClient=="mock.apps.googleusercontent.com"&&L("GoogleStatus").Text.Contains("Ready")&&
    vault.Load().GoogleSecret=="TEST_SECRET"&&!Encoding.UTF8.GetString(File.ReadAllBytes(vault.FileName)).Contains("TEST_SECRET"),
    "client is added once, verified and stored encrypted");
   mock.Error="invalid_client";CheckClient(true);Drain();
   Tests.Must(L("GoogleStatus").Text.Contains("Not connected"),"rejected client is shown");
   string previousEnv=makerEnv;makerEnv=path+".env";
   try{
    File.WriteAllText(makerEnv,"GOOGLE_OAUTH_CLIENT_JSON={\"installed\":{\"client_id\":\"env.apps.googleusercontent.com\",\"client_secret\":\"ENV_SECRET\"}}\n");
    mock.Error="invalid_grant";CheckConnections(true);Drain();
    Tests.Must(data.GoogleClient=="env.apps.googleusercontent.com"&&L("JsonName").Text.Contains(".env")&&
     L("GoogleStatus").Text.Contains("Ready"),"client is read from .env");
    File.WriteAllText(makerEnv,"CLIENT_JSON={\n");CheckConnections(true);Drain();
    Tests.Must(L("GoogleStatus").Text.Contains("on one line"),"multi-line JSON in .env is explained");
   }finally{File.Delete(makerEnv);makerEnv=previousEnv;LoadEnvClient();}
   Console.WriteLine("PASS one-time Google client setup and connection status");
  }finally{File.Delete(path);data.GoogleClient=data.GoogleSecret=null;Save();checks.Clear();RenderConnections();wire=previous;}
 }
}
public partial class MainUI {
 public void InstagramTest(){
  Func<string,string> previous=instagramTool;
  try{
   instagramTool=action=>{throw new Exception("Not signed in.");};
   Page("Setup");CheckInstagram(true);Drain();
   Tests.Must(L("InstagramStatus").Text.Contains("Not connected")&&L("InstagramStatus").Text.Contains("Not signed in"),"signed-out Instagram is shown");
   var actions=new List<string>();
   instagramTool=action=>{actions.Add(action);return "ok";};
   SignInInstagram();
   var until=DateTime.UtcNow.AddSeconds(5);
   while((instagramSigningIn||checks["instagram"].Ok!=true)&&DateTime.UtcNow<until){
    var frame=new System.Windows.Threading.DispatcherFrame();
    Win.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,new Action(()=>frame.Continue=false));
    System.Windows.Threading.Dispatcher.PushFrame(frame);Thread.Sleep(10);
   }
   Tests.Must(actions.SequenceEqual(new[]{"login","status"})&&L("InstagramStatus").Text.Contains("Connected"),"sign in, then verify");
   Capture("setup-instagram",940,1600);
   Console.WriteLine("PASS Instagram sign-in status");
  }finally{instagramTool=previous;checks.Remove("instagram");}
 }
 public void FakeInstagram(){instagramTool=action=>"ok";}
}
class Mock:IWire {
 public const string PublicKey="test_public_key_for_youtube";
 public int PublicReads;
 public bool DenyKey;
 public int Created,PostList,SetTime,Thumb,Probe,Refresh,Put,Lists;
 public List<string> Calls=new List<string>();
 public bool Processing=false;
 public bool Cut=true,Wrong,Lost,InList,Refuse,NoAuth,RejectThumb,NoPublish;
 public string at="",privacy="private",videoId="ABCabc1234q",videoOwner="UC01",failedStatus="";
 public bool Missing,LostChunk,LostFinal,FinalAccepted,LostId;
 public ManualResetEventSlim ReadGate;
 public Resp Send(string method,string url,string token,string type,byte[] b,int n,J head,CancellationToken cancel){
  cancel.ThrowIfCancellationRequested();
  if(url.StartsWith("https://translation.googleapis.com/")){
   Tests.Must(token==null&&(string)head["X-Goog-Api-Key"]=="TEST_KEY","translation isolation");
   return new Resp(200,Util.Json(new{data=new{translations=new[]{new{translatedText="Test"},new{translatedText="Text"}}}}));
  }
  if(url==Auth.TokenUrl){
   Refresh++;Tests.Must(Encoding.UTF8.GetString(b).Contains("refresh_token=TEST_REFRESH"),"refresh request");
   return new Resp(200,"{\"access_token\":\"TEST_ACCESS\",\"expires_in\":3600}");
  }
  if(head!=null&&head.ContainsKey("X-Goog-Api-Key")){
   Tests.Must(method=="GET"&&token==null&&url.StartsWith(Api.Root+"videoCategories?")&&
    !url.Contains(PublicKey)&&(string)head["X-Goog-Api-Key"]==PublicKey,"YouTube key only in public category header");
   PublicReads++;
   if(DenyKey)return new Resp(403,PublicKey);
  }else{
   Tests.Must(Api.Trusted(url)&&token=="TEST_ACCESS","bearer for approved host");
   Calls.Add(method+" "+new Uri(url).AbsolutePath);
  }
  if(NoAuth){NoAuth=false;return new Resp(401);}
  if(url.Contains("channels?"))return new Resp(200,Util.Json(new{items=new[]{new{id=Wrong?"UC_wrong":"UC01",snippet=new{title="Видеодневник",country="FR"}}}}));
  if(url.Contains("videoCategories?"))return new Resp(200,Util.Json(new{items=new[]{new{id="22",snippet=new{title="Люди и блоги",assignable=true}},new{id="20",snippet=new{title="Игры",assignable=true}},new{id="7",snippet=new{title="Выключена",assignable=false}}}}));
  if(url.Contains("playlists?")){Lists++;return new Resp(200,Util.Json(new{items=new[]{new{id="PL"+Lists,snippet=new{title=Lists==1?"Ночные прохождения":"Тесты"}}},nextPageToken=Lists==1?"next":""}));}
  if(url.Contains("videos?uploadType=resumable")){
   Created++;var j=Util.Parse(Encoding.UTF8.GetString(b));
   Tests.Must(Util.Str(Util.Obj(j,"status"),"privacyStatus")=="private"&&Util.Str(Util.Obj(j,"status"),"publishAt")==""&&Util.Str(Util.Obj(j,"status"),"selfDeclaredMadeForKids")=="False","private until ready");
   Tests.Must(Util.Str(Util.Obj(j,"snippet"),"categoryId")=="22"&&Util.Str(Util.Obj(j,"snippet"),"title").StartsWith("Одна ночь"),"metadata");
   return new Resp(200){Location=Api.Upload+"session"};
  }
  if(url.EndsWith("/session")){
   Put++;
   string range=Util.Str(head,"Content-Range");
   if(n==0){Probe++;Tests.Must(range.StartsWith("bytes */"),"resume probe");if(FinalAccepted)return new Resp(201,Util.Json(new{id=videoId}));return new Resp(308){Range="bytes=0-4194303"};}
   if(LostChunk){LostChunk=false;throw new IOException("lost mid-upload");}
   if(Cut){Cut=false;return new Resp(503);}
   if(Probe>0)Tests.Must(range.StartsWith("bytes 4194304-")&&n==4194304+100,"resume offset");
   else if(n==Publisher.Block)return new Resp(308){Range="bytes=0-8388607"};
   FinalAccepted=true;
   if(LostFinal){LostFinal=false;throw new IOException("lost final response");}
   return new Resp(201,Util.Json(new{id=videoId}));
  }
  if(url.Contains("videos?")&&method=="GET"){
   if(ReadGate!=null)ReadGate.Wait(cancel);
   if(LostId){LostId=false;throw new IOException("lost after video id");}
   if(Missing)return new Resp(200,"{\"items\":[]}");
   var st=new J{{"privacyStatus",privacy},{"uploadStatus",failedStatus!=""?failedStatus:Processing?"uploaded":"processed"}};if(at!="")st["publishAt"]=at;
   return new Resp(200,Util.Json(new{items=new[]{new{id=videoId,snippet=new{channelId=videoOwner,publishedAt="2026-02-02T18:00:00Z"},status=st,processingDetails=new{processingStatus=Processing?"processing":"succeeded"}}}}));
  }
  if(url.Contains("thumbnails/set?")){Thumb++;Tests.Must(n>20&&type=="image/png","image");return new Resp(RejectThumb?403:200,"{}");}
  if(url.Contains("playlistItems?")){
   if(method=="GET")return new Resp(200,InList?"{\"items\":[{\"id\":\"item1\"}]}":"{\"items\":[]}");
   PostList++;InList=true;
   if(Lost){Lost=false;return new Resp(0);}
   return new Resp(200);
  }
  if(url.Contains("videos?")&&method=="PUT"){
   SetTime++;var st=Util.Obj(Util.Parse(Encoding.UTF8.GetString(b)),"status");
   if(!Refuse){at=Util.Str(st,"publishAt");privacy=Util.Str(st,"privacyStatus");}
   if(NoPublish){NoPublish=false;return new Resp(0);}
   return new Resp(200,"{}");
  }
  throw new Exception("Unhandled "+method+" "+url);
 }
}
class Tests {
 public static void Must(bool ok,string name){if(!ok)throw new Exception("FAIL "+name);}
 static void Reject(Action a,string label){bool rejected=false;try{a();}catch(Exception e){if(e.Message.StartsWith("FAIL")||e.Message.StartsWith("Unhandled"))throw;rejected=true;Console.WriteLine("REJECT "+label+" / "+e.Message);}Must(rejected,label);}
 static Job Duplicate(Job j){return new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<Job>(Util.Json(j));}
 static void Send(Channel c,Job j,IWire m){new Publisher(c,j,m,CancellationToken.None,(x,p)=>{}).Run();}
 static void RecoveryTests(Channel c,Job sample){
  var dir=Path.Combine("testing","backup-"+Guid.NewGuid().ToString("N"));
  var store=new Vault(dir);
  try{
   var queued=Duplicate(sample);queued.State="Ожидает старта";
   var records=new Data();records.Channels.Add(c);records.Jobs.Add(queued);
   store.Save(records);queued.Title="Changed after backup";store.Save(records);
   Must(!Encoding.UTF8.GetString(File.ReadAllBytes(store.BackupName)).Contains("TEST_REFRESH"),"encrypted backup");
   var before=File.ReadAllBytes(store.BackupName);
   File.WriteAllBytes(store.FileName,new byte[]{1,2,3,4});
   var recovered=store.Load();
   Must(store.Recovered&&recovered.Jobs[0].RecoveryHold&&recovered.Jobs[0].State=="На паузе"&&recovered.Jobs[0].Title==sample.Title,"backup pauses incomplete uploads");
   var wire=new Mock();
   Reject(()=>Send(c,recovered.Jobs[0],wire),"no automatic replay from backup");
   Must(wire.Calls.Count==0,"backup cannot upload");
   store.Save(recovered);
   Must(before.SequenceEqual(File.ReadAllBytes(store.BackupName))&&store.Load().Jobs[0].RecoveryHold&&!store.Recovered,"preserve backup when replacing corrupt primary");
   Console.WriteLine("PASS encrypted atomic backup recovery and replay guard");
  }finally{File.Delete(store.FileName);File.Delete(store.BackupName);Directory.Delete(dir);}
  for(int failure=0;failure<4;failure++)for(int n=0;n<5;n++){
   var m=new Mock{Cut=false,LostChunk=failure==0,LostFinal=failure==1,LostId=failure==2,NoPublish=failure==3};
   Job active=Duplicate(sample),saved=null;
   active.Image=null;active.Playlist=null;
   bool interrupted=false;
   try{new Publisher(c,active,m,CancellationToken.None,(job,persist)=>{if(persist)saved=Duplicate(job);}).Run();}
   catch(Exception e){
    if(!(e is IOException)&&!e.Message.StartsWith("Connection interrupted"))throw;
    interrupted=true;
   }
   Must(interrupted&&saved!=null&&!saved.Committed,"simulated interruption");
   // Restart from the last durable snapshot, not the live in-memory object.
   Publication.Restore(saved);Must(saved.State=="На паузе","recovery pauses new writes");
   if(failure==1)saved.File=Path.Combine("testing","moved-after-final.mp4");
   Send(c,saved,m);Send(c,saved,m);
   Must(saved.Committed&&saved.Video==m.videoId&&m.Created==1&&m.SetTime==1&&m.Probe==(failure<2?1:0),"single upload and visibility change after recovery");
  }
  Console.WriteLine("PASS 20 interrupted uploads: chunk, final reply, persisted ID, visibility; 20 recovered, 0 duplicates");
 }
 static void Loop(){
  var srv=new TcpListener(IPAddress.Loopback,0);srv.Start();
  try{
   var port=((IPEndPoint)srv.LocalEndpoint).Port;
   var recv=Task.Run(()=>Auth.ReadCallback(srv,"state_key",CancellationToken.None));
   using(var bad=new TcpClient("127.0.0.1",port)){
    var a=Encoding.ASCII.GetBytes("GET /?code=wrong&state=bad HTTP/1.1\r\nHost: localhost\r\n\r\n");
    bad.GetStream().Write(a,0,a.Length);
   }
   using(var client=new WebClient()){client.Proxy=null;var reply=client.DownloadString("http://127.0.0.1:"+port+"/?code=ok%2Btest&state=state_key");Must(reply.Contains("UTF")==false||reply.Length>30,"callback HTML");}
   Must(recv.Result=="ok+test","oauth state and callback");
   var network=Task.Run(()=>{
    using(var con=srv.AcceptTcpClient())using(var stream=con.GetStream()){
     var sb=new StringBuilder();int b;
     while((b=stream.ReadByte())!=-1&&sb.Length<10000){sb.Append((char)b);if(sb.ToString().EndsWith("\r\n\r\n"))break;}
     var headers=sb.ToString().ToLowerInvariant();
     for(int n=0;n<3;n++)Must(stream.ReadByte()==n,"binary chunk");
     var bytes=Encoding.ASCII.GetBytes("HTTP/1.1 308 Resume Incomplete\r\nContent-Length: 0\r\nConnection: close\r\nRange: bytes=0-2\r\n\r\n");
     stream.Write(bytes,0,bytes.Length);return headers;
    }
   });
   var resp=new Wire().Send("PUT","http://127.0.0.1:"+port+"/upload","test","video/mp4",new byte[]{0,1,2},3,new J{{"Content-Range","bytes 0-2/9"}},CancellationToken.None);
   Must(resp.Code==308&&resp.Range=="bytes=0-2"&&network.Result.Contains("content-range: bytes 0-2/9")&&network.Result.Contains("authorization: bearer test"),"PUT on local HTTP");
  }finally{srv.Stop();}
  Console.WriteLine("PASS loopback callback, state, local HTTP PUT and 308");
 }
 public static void Run(){
  Console.OutputEncoding=Encoding.UTF8;
  Directory.CreateDirectory("testing");
  string video=Path.GetFullPath("testing/night.mp4"),img=Path.GetFullPath("testing/cover.png");
  using(var f=File.Create(video))f.SetLength(Publisher.Block+100);
  using(var bitmap=new System.Drawing.Bitmap(640,360))using(var g=System.Drawing.Graphics.FromImage(bitmap)){
   g.Clear(System.Drawing.Color.MidnightBlue);g.FillEllipse(System.Drawing.Brushes.Coral,280,80,170,170);bitmap.Save(img,System.Drawing.Imaging.ImageFormat.Png);
  }
  var empty=new Data();var vault=new Vault(Path.GetFullPath("testing"));
  var ui=new MainUI(vault,empty);ui.FakeInstagram();ui.MakerImportTest();ui.Capture("start",980,710);ui.Capture("compact",830,560);
  SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(ui.Win.Dispatcher));
  ui.BrandTest();ui.YouTubeKeyTest();ui.ClientTest();ui.InstagramTest();ui.Page("Accounts");ui.Capture("accounts");ui.Page("Queue");ui.Capture("empty",1050,710);
  var path="testing/client.json";
  File.WriteAllText(path,"{\"web\":{\"client_id\":\"bad\"}}");Reject(()=>Auth.Read(path),"web");
  File.WriteAllText(path,"{\"installed\":{\"client_id\":\"mock.apps.googleusercontent.com\",\"client_secret\":\"TEST_SECRET\",\"token_uri\":\"http://example.invalid/\"}}");
  var c=Auth.Read(path);c.Refresh="TEST_REFRESH";
  var mock=new Mock();var api=new Api(c,mock,CancellationToken.None,()=>{});
  api.Identity();api.Options();
  Must(c.Alias=="Видеодневник"&&c.ToString()=="Видеодневник","channel name comes from YouTube");
  Must(c.Categories.Count==2&&c.Lists.Count==2&&mock.Lists==2&&mock.Refresh==1,"categories and pages");
  var url=Auth.AuthUrl(c,"http://127.0.0.1:61002/","state","verifier");
  Must(url.Contains("code_challenge_method=S256")&&!url.Contains("TEST_SECRET")&&!url.Contains("invalid")&&!Api.Trusted("https://www.googleapis.com.evil.example"),"PKCE");
  Must(Util.Challenge("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk")=="E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM","PKCE vector");
  Must(!Uri.UnescapeDataString(url).Contains(Auth.AnalyticsScope),"default scope");
  c.RequestAnalytics=true;
  Must(Uri.UnescapeDataString(Auth.AuthUrl(c,"http://127.0.0.1:61002/","state","verifier")).Contains(Auth.AnalyticsScope),"opt-in analytics");
  c.RequestAnalytics=false;
  Reject(()=>api.Request("POST","https://youtubeanalytics.googleapis.com/v2/reports?ids=channel"),"read-only analytics");
  empty.Channels.Add(c);ui.FillChannels(c.Id);
  var sample=ui.Populate(video,img);ui.Capture("form",1240,1210);ui.ExtrasTest(sample);sample.Lead=0;ui.Capture("small",1000,700);
  Must(sample.Tags.Count==3&&sample.Category=="22"&&!String.IsNullOrEmpty(sample.Playlist),"form");
  var tz=TimeZoneInfo.FindSystemTimeZoneById("Romance Standard Time");
  Must(Util.ToUtc(new DateTime(2027,7,10),"18:00",tz).Hour==16&&Util.ToUtc(new DateTime(2027,1,10),"18:00",tz).Hour==17,"Paris DST");
  Reject(()=>Util.ToUtc(new DateTime(2027,3,28),"02:30",tz),"missing hour");
  Reject(()=>Util.ToUtc(new DateTime(2027,10,31),"02:30",tz),"ambiguous hour");
  var j=Duplicate(sample);j.When=Util.Utc(DateTime.UtcNow.AddMinutes(-60));Reject(()=>Send(c,j,mock),"past date");
  j=Duplicate(sample);j.FileHash="not-the-actual-hash";Reject(()=>Send(c,j,mock),"same timestamp but changed content");
  j=Duplicate(sample);j.Bytes=123;Reject(()=>Send(c,j,mock),"orphaned resumable state");
  j=Duplicate(sample);j.Stamp=20;Reject(()=>Send(c,j,mock),"modified file");
  j=Duplicate(sample);mock.Wrong=true;Reject(()=>Send(c,j,mock),"wrong channel");mock.Wrong=false;
  Must(mock.Created==0,"no upload");
  j=Duplicate(sample);mock.NoAuth=true;Send(c,j,mock);
  Must(j.Committed&&mock.Created==1&&mock.Probe==1&&mock.SetTime==1&&mock.PostList==1&&mock.Thumb==1&&mock.at==j.When&&mock.Refresh==2,"schedule and resume");
  Console.WriteLine("PASS 503 recovery and refresh on 401, UTC schedule verified");
  empty.Jobs.Add(j);vault.Save(empty);
  var loaded=vault.Load();
  Must(loaded.Channels[0].Access==null&&loaded.Channels[0].Refresh=="TEST_REFRESH"&&loaded.Jobs[0].Committed&&!Encoding.UTF8.GetString(File.ReadAllBytes(vault.FileName)).Contains("TEST_REFRESH"),"DPAPI roundtrip");
  var bad=Duplicate(sample);mock=new Mock{Cut=false,RejectThumb=true};Reject(()=>Send(c,bad,mock),"thumbnail 403");
  Must(mock.SetTime==0&&bad.Video!=""&&!bad.Committed,"private fallback");
  mock.RejectThumb=false;mock.Lost=true;Reject(()=>Send(c,bad,mock),"lost playlist reply");
  mock.NoPublish=true;Reject(()=>Send(c,bad,mock),"lost schedule reply");Send(c,bad,mock);
  Must(mock.Created==1&&mock.SetTime==1&&mock.PostList==1&&mock.Thumb==2&&bad.Committed,"no duplicates");
  Console.WriteLine("PASS idempotent retry, encrypted local data and partial failures");
  RecoveryTests(c,sample);
  foreach(int mode in new[]{1,2,3}){
   var m=new Mock{Cut=false};j=Duplicate(sample);j.Mode=mode;j.Image=null;j.Playlist="";Send(c,j,m);
   Must(j.Committed&&m.privacy==new[]{"","private","unlisted","public"}[mode]&&m.Thumb==0&&m.PostList==0,"privacy");
  }
  var refusal=new Mock{Cut=false,Refuse=true};var refused=Duplicate(sample);Reject(()=>Send(c,refused,refusal),"missing readback");Must(!refused.Committed,"unverified schedule");
  Reject(()=>Send(c,refused,refusal),"do not replay ambiguous visibility updates");Must(refusal.SetTime==1&&refusal.Created==1,"verify only after uncertain change");
  var paused=Duplicate(sample);paused.Key="two";paused.Title="Новый дубль";paused.Bytes=4300000;paused.State="На паузе";empty.Jobs.Add(paused);
  ui.Page("Queue");ui.Capture("queue");ui.Page("History");ui.Capture("history");for(int d=-6;d<=6;d++){
   var demo=Duplicate(sample);demo.Key="demo"+d;demo.When=Util.Utc(DateTime.Today.AddDays(d).AddHours(18).ToUniversalTime());demo.Committed=d<0;
   demo.State=d<0?"Завершено":d==2?"Ошибка":"Ожидает старта";empty.Jobs.Add(demo);
  }
  ui.Page("Calendar");ui.Capture("calendar");ui.Page("Setup");ui.Capture("setup");
  ui.Page("Accounts");ui.Capture("connected");
  ui.PumpTest(sample);
  Loop();
  if(Environment.GetCommandLineArgs().Contains("--media"))ui.StudioTest();
  Console.WriteLine("ALL TESTS PASSED");
 }
}
}
