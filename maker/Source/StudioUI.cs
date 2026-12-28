using System;
using System.IO;
using System.Linq;
using System.Speech.Synthesis;
using System.Threading;
using System.Threading.Tasks;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

namespace Kadr {
public partial class MainUI {
 Studio studio;
 CancellationTokenSource media;
 string rendered,autoTitle,autoDescription,autoScript;
 long renderStamp;
 bool manualCover,posting,settingRange;
 bool Checked(string name){return E<CheckBox>(name).IsChecked==true;}
 string Voice {get{return C("Voice").SelectedIndex>0?((Choice)C("Voice").SelectedItem).Id:null;}}
 bool Effects {get{return Checked("Burn")||Voice!=null;}}
 string astraKey;
 string CloudKey {get{return Checked("UseAI")?astraKey:null;}}

 void Stage(bool publish){
  posting=publish;
  Show("StudioPanel",!publish);Show("PublishPanel",publish);
  Show("ExportBar",false);Show("SubmitBar",publish);
  foreach(string id in new[]{"CutTab","PostTab"}){
   bool active=(id=="PostTab")==publish;
   B(id).Background=Ink(active?"#383941":"Transparent");
   B(id).Foreground=Ink(active?"#F4F4F6":"#A7A8B4");
  }
  E<ScrollViewer>("Workspace").ScrollToTop();
 }
 void InitStudio(){
  On("CutTab",()=>Stage(false));On("PostTab",()=>Stage(true));
  E<ScrollViewer>("Workspace").SizeChanged+=(s,e)=>{
   T("Script").Height=Math.Max(65,Math.Min(260,e.NewSize.Height-316));
  };
  var voices=C("Voice");
  voices.Items.Add(new Choice("","Original audio"));
  try{
   using(var synth=new SpeechSynthesizer())
    foreach(var voice in synth.GetInstalledVoices().Where(x=>x.Enabled)){
     var v=voice.VoiceInfo;
     voices.Items.Add(new Choice(v.Name,v.Name.Replace("Microsoft ","").Replace(" Desktop","")+"  ·  "+v.Culture.Name));
    }
  }catch(Exception){L("StudioStatus").Text="Could not load Windows voices.";}
  voices.SelectedIndex=0;
  voices.SelectionChanged+=(s,e)=>{Show("Mix",Voice!=null);Show("Listen",Voice!=null);InvalidateRender();};
  foreach(string n in new[]{"Mix","Burn"}){
   E<CheckBox>(n).Checked+=(s,e)=>InvalidateRender();
   E<CheckBox>(n).Unchecked+=(s,e)=>InvalidateRender();
  }
  T("Script").TextChanged+=(s,e)=>{Show("ScriptHint",T("Script").Text.Length==0);if(Effects)InvalidateRender();};
  T("ClipStart").TextChanged+=(s,e)=>ChangeRange();
  T("ClipLength").TextChanged+=(s,e)=>ChangeRange();
  C("Framing").SelectionChanged+=(s,e)=>ChangeFraming();
  foreach(string field in new[]{"ClipStart","ClipLength","Lang"})T(field).KeyDown+=(s,e)=>{
   if(e.Key==System.Windows.Input.Key.Enter&&videoFile!=null){e.Handled=true;AnalyzeMovie(false);}
  };
  T("Lang").TextChanged+=(s,e)=>ChangeRange();
  On("EditPath",()=>{Show("PathRow",true);T("VideoPath").Focus();T("VideoPath").SelectAll();});
  On("Render",()=>{if(rendered==null)RenderMovie();else TryPlay();});
  On("ApplyClip",()=>AnalyzeMovie(false));
  On("ShowFolder",()=>{if(rendered!=null)Open(Path.GetDirectoryName(rendered));});
  On("Listen",ListenVoice);
  On("PreviewMovie",TryPlay);
  On("Analyze",()=>AnalyzeMovie(false));
  On("StopMedia",()=>{if(media!=null)media.Cancel();});
  On("RefreshDesc",()=>GenerateText(false));
  On("WriteScript",()=>GenerateText(true));
  On("SaveAI",()=>SaveAstraKey(E<PasswordBox>("AIKey").Password));
  On("ClearAI",()=>{if(Ask("Remove the OpenAI key from Maker?"))SaveAstraKey(null);});
  UpdateKey();
  MediaState(false,"Up to 3 minutes · MP4");
  Win.Closed+=(s,e)=>{if(media!=null)media.Cancel();};
 }
 async void ListenVoice(){
  var voice=Voice;if(voice==null)return;
  B("Listen").IsEnabled=false;
  try{
   await Task.Run(()=>{
    using(var synth=new SpeechSynthesizer()){
     synth.SelectVoice(voice);
     synth.Speak(synth.Voice.Culture.TwoLetterISOLanguageName=="ru"?"Here is a sample of this voice.":"Here is a sample of this voice.");
    }
   });
  }catch(Exception e){Notice(Util.Friendly(e),true);}
  finally{B("Listen").IsEnabled=true;}
 }
 void SaveAstraKey(string key){
  ApiKeyFile.OpenAI.Write(makerEnv,key);
  if(data.StudioKey!=null){data.StudioKey=null;Save();}
  E<PasswordBox>("AIKey").Clear();Show("Notice",false);UpdateKey();CheckOpenAI(true);
 }
 void UpdateKey(){
  string error=null;
  try{astraKey=ApiKeyFile.OpenAI.Read(makerEnv);}
  catch(Exception e){astraKey=null;error=Util.Friendly(e);}
  bool legacy=error==null&&String.IsNullOrEmpty(astraKey)&&!String.IsNullOrEmpty(data.StudioKey);
  if(legacy)astraKey=data.StudioKey;
  bool has=!String.IsNullOrEmpty(astraKey);
  if(!has)E<CheckBox>("UseAI").IsChecked=false;
  E<CheckBox>("UseAI").IsEnabled=has&&media==null;
  ShowAIStatus();
  if(error!=null){L("AIStatus").Text="●  "+error;L("AIStatus").Foreground=Ink("#FFB6BE");}
  else if(legacy)L("AIStatus").Text+="  ·  previous Windows key; paste it again to save it to .env";
  B("BrandSettings").Content=has?"OpenAI key  ›":"Add OpenAI key  ›";
  string source="Source: "+(Memes()?"Instagram":"TikTok");
  if(inputFolder==null)L("InputBundle").Text=has?source+" + Astra 6.3":source+" · Add OpenAI key in Settings";
  B("RefreshDesc").Content=has?"AI description":"From transcript";
  B("WriteScript").Content=has?"AI script":"Connect AI";
 }
 void TryPlay(){
  try{Open(UploadFile());}
  catch{InvalidateRender();throw;}
 }
 void InvalidateRender(){
  rendered=null;generatedReady=false;B("Render").Content="Render Short";Show("PreviewMovie",false);Show("ShowFolder",false);
  if(media==null&&studio!=null)L("StudioStatus").Text="Settings changed. Render again.";
 }
 async void ChangeFraming(){
  if(media!=null||studio==null||revise!=null)return;
  var draft=studio;var task=media=new CancellationTokenSource();
  bool fit=C("Framing").SelectedIndex==0;
  InvalidateRender();MediaState(true,"Refreshing preview…");
  try{
   await Task.Run(()=>draft.Reframe(fit,task.Token));
   if(task!=media||task.IsCancellationRequested)return;
   ShowFrame(draft);L("StudioStatus").Text="Preview updated.";
  }catch(Exception e){if(task==media)L("StudioStatus").Text=Util.Friendly(e);}
  finally{
   if(task==media&&draft.Fit!=fit)C("Framing").SelectedIndex=draft.Fit?0:1;
   EndMedia(task);
  }
 }
 void ChangeRange(){
  if(settingRange||videoFile==null||revise!=null)return;
  studio=null;InvalidateRender();E<Image>("Frame").Source=null;
  L("ClipTime").Text="—";Show("ApplyClip",media==null);
  if(!manualCover){SelectImage(null);manualCover=false;}
  if(T("Script").Text==autoScript)T("Script").Clear();
  if(T("Desc").Text==autoDescription)T("Desc").Clear();
  if(media==null)L("StudioStatus").Text="Refresh the clip or render the Short.";
 }
 void ResetStudio(){
  ResetReview();
  if(media!=null){media.Cancel();media=null;}
  videoFile=null;
  settingRange=true;
  T("ClipStart").Text="0";T("ClipLength").Text="180";
  settingRange=false;
  Show("ApplyClip",false);Show("SourceRow",false);Show("PathRow",true);Show("DropPrompt",true);
  studio=null;InvalidateRender();T("Script").Clear();
  E<Image>("Frame").Source=null;L("ClipTime").Text="00:00";
  if(T("Title").Text==autoTitle)T("Title").Clear();
  if(T("Desc").Text==autoDescription)T("Desc").Clear();
  autoTitle=autoDescription=autoScript=null;
  SelectImage(null);manualCover=false;
  MediaState(false,"Up to 3 minutes · MP4");
 }
 void MediaState(bool active,string status){
  E<CheckBox>("UseAI").IsEnabled=!active&&!String.IsNullOrEmpty(astraKey);
  Show("ApplyClip",!active&&studio==null&&videoFile!=null&&revise==null);
  Show("StopMedia",active);Show("MediaProgress",active);
  foreach(string id in new[]{"WriteScript","RefreshDesc","ClipControls","Lang","SaveAI","ClearAI","ChannelPick"})
   E<FrameworkElement>(id).IsEnabled=!active&&revise==null;
  B("Submit").IsEnabled=!active;
  B("Render").IsEnabled=B("Analyze").IsEnabled=!active&&videoFile!=null;
  L("StudioStatus").Text=status;
 }
 static double SecondsValue(string input){
  double value;
  if(!double.TryParse(input.Trim().Replace(',','.'),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out value))
   throw new Exception("Enter start and duration in seconds, e.g. 12.5.");
  return value;
 }
 void ShowFrame(Studio draft){
  if(draft.Preview==null)return;
  var image=new BitmapImage();
  image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;
  image.UriSource=new Uri(draft.Preview);image.EndInit();image.Freeze();
  E<Image>("Frame").Source=image;
  if(!manualCover&&draft.Cover!=null&&thumbFile!=draft.Cover)
   Try(()=>{SelectImage(draft.Cover);manualCover=false;});
  L("ClipTime").Text=TimeSpan.FromSeconds(Math.Ceiling(draft.Seconds)).ToString(@"mm\:ss");
 }
 async void AnalyzeMovie(bool export){
  if(media!=null||revise!=null)return;
  if(videoFile==null){Notice("Select a video.");return;}
  var task=media=new CancellationTokenSource();
  string title=T("Title").Text,lang=T("Lang").Text.Trim(),key=CloudKey;
  string before=T("Desc").Text,priorScript=T("Script").Text;
  bool updateScript=priorScript==""||priorScript==autoScript;
  bool ready=false;
  try{
   studio=null;InvalidateRender();Show("DropPrompt",false);
   MediaState(true,"Preparing clip…");
   if(before!=""&&before!=autoDescription)key=null;
   var draft=new Studio(videoFile,SecondsValue(T("ClipStart").Text),SecondsValue(T("ClipLength").Text),C("Framing").SelectedIndex==0);
   Action<string> progress=message=>Win.Dispatcher.BeginInvoke(new Action(()=>{
    if(task!=media)return;
    L("StudioStatus").Text=message;
    if(E<Image>("Frame").Source==null)Try(()=>ShowFrame(draft));
   }));
   await Task.Run(()=>draft.Analyze(title,lang,key,wire,progress,task.Token));
   if(task!=media||task.IsCancellationRequested)return;
   if(T("Lang").Text.Trim()!=lang){L("StudioStatus").Text="Language changed. Refresh the clip.";return;}
   studio=draft;ShowFrame(draft);
   settingRange=true;
   T("ClipLength").Text=draft.Seconds.ToString("0.###",CultureInfo.InvariantCulture);
   settingRange=false;
   if(updateScript&&T("Script").Text==priorScript)T("Script").Text=autoScript=draft.Script;
   if(T("Desc").Text==before&&(before==""||before==autoDescription))T("Desc").Text=autoDescription=draft.Description;
   var duration=TimeSpan.FromSeconds(draft.SourceSeconds);
   L("FileHint").Text=duration.ToString(@"hh\:mm\:ss")+"   ·   "+(new FileInfo(videoFile).Length/1048576d).ToString("0.#")+" MB";
   bool shorter=draft.Start>0||draft.Seconds<draft.SourceSeconds;
   L("StudioStatus").Text=shorter?"Selected: "+draft.Start.ToString("0.###")+" – "+(draft.Start+draft.Seconds).ToString("0.###")+" s of "+draft.SourceSeconds.ToString("0.###")+" s.":"Clip ready.";
   if(draft.Warning!="")Notice(draft.Warning,true);
   ready=true;
  }catch(Exception e){if(task==media)L("StudioStatus").Text=task.IsCancellationRequested?"Analysis stopped.":Util.Friendly(e);}
  finally{EndMedia(task);}
  if(ready&&export)RenderMovie();
 }
 void EndMedia(CancellationTokenSource task){
  if(task==media){
   media=null;MediaState(false,task.IsCancellationRequested?"Operation stopped.":L("StudioStatus").Text);
  }
  task.Dispose();
 }
 async void GenerateText(bool narration){
  if(media!=null||revise!=null)return;
  string key=astraKey;
  if(narration&&String.IsNullOrEmpty(key)){Page("Setup");E<PasswordBox>("AIKey").Focus();return;}
  if(studio==null){Notice("Select and refresh a video.",true);return;}
  var field=T(narration?"Script":"Desc");string before=field.Text;
  if(before!=""&&before!=(narration?autoScript:autoDescription)&&!Ask("Replace the text with a new draft?"))return;
  var task=media=new CancellationTokenSource();var draft=studio;
  string title=T("Title").Text,lang=T("Lang").Text,script=T("Script").Text;
  MediaState(true,narration?"Writing script…":"Creating description…");
  try{
   draft.Check();
   var result=await Task.Run(()=>String.IsNullOrEmpty(key)?Studio.Draft(title,script):draft.Generate(wire,key,title,script,lang,task.Token,narration));
   if(task==media&&!task.IsCancellationRequested&&field.Text==before&&draft==studio){
    if(narration)autoScript=result;else autoDescription=result;
    field.SelectAll();field.SelectedText=result;field.CaretIndex=result.Length;
    L("StudioStatus").Text=narration?(Voice==null?"Script ready. Select a voice.":"Script ready. Render the Short."):"Description updated.";
   }
  }catch(Exception e){if(task==media)L("StudioStatus").Text=Util.Friendly(e);}
  finally{EndMedia(task);}
 }
 async void RenderMovie(){
  if(media!=null||revise!=null)return;
  if(studio==null){AnalyzeMovie(true);return;}
  var draft=studio;var task=media=new CancellationTokenSource();
  string voice=Voice,script=T("Script").Text;bool burn=Checked("Burn"),mix=Checked("Mix");
  MediaState(true,"Rendering vertical MP4…");
  try{
   string file=await Task.Run(()=>draft.Render(script,voice,burn,mix,task.Token));
   if(task!=media||task.IsCancellationRequested)return;
   if(draft!=studio||script!=T("Script").Text||voice!=Voice||burn!=Checked("Burn")||mix!=Checked("Mix")){
    L("StudioStatus").Text="Settings changed. Render again.";return;
   }
   rendered=file;B("Render").Content="Watch Short";renderStamp=File.GetLastWriteTimeUtc(file).Ticks;
   Show("PreviewMovie",true);Show("ShowFolder",true);B("PreviewMovie").ToolTip=file;
   L("StudioStatus").Text="Ready  ·  "+Path.GetFileName(file);
  }catch(Exception e){if(task==media)L("StudioStatus").Text=Util.Friendly(e);}
  finally{EndMedia(task);}
 }
 string UploadFile(){
  if(media!=null)throw new Exception("Wait for processing to finish.");
  if(generatedReady&&rendered!=null&&rendered==videoFile&&File.Exists(rendered)&&File.GetLastWriteTimeUtc(rendered).Ticks==renderStamp)
   return rendered;
  if(rendered==null||studio==null||!File.Exists(rendered)||File.GetLastWriteTimeUtc(rendered).Ticks!=renderStamp)
   throw new Exception("Render the Short before uploading.");
  studio.Check();return rendered;
 }
}
}
