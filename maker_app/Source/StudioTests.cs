using System;
using System.IO;
using System.Threading;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Speech.Synthesis;
using System.Text;
using System.Text.RegularExpressions;
using D=System.Drawing;
using J=System.Collections.Generic.Dictionary<string,object>;
namespace Kadr {
class StudioWire:IWire {
 public int Calls;
 public string Body;
 public Resp Send(string method,string url,string token,string type,byte[] bytes,int count,J headers,CancellationToken cancel){
  var body=Body=Encoding.UTF8.GetString(bytes);
  Tests.Must(url=="https://api.openai.com/v1/responses"&&body.Contains("data:image/jpeg;base64,")&&body.Contains("input_text")&&token=="dummy","AI request");
  Calls++;
  return new Resp(200,Util.Json(new{output=new[]{new{content=new[]{new{type="output_text",text="Тестовое описание."}}}}}));
 }
}
public partial class MainUI {
 void WaitForMedia(){
  var until=DateTime.UtcNow.AddSeconds(90);
  while(media!=null&&DateTime.UtcNow<until){
   var f=new DispatcherFrame();
   Win.Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>f.Continue=false));
   Dispatcher.PushFrame(f);Thread.Sleep(10);
  }
  Tests.Must(media==null,"media timeout");
  Console.WriteLine(L("StudioStatus").Text);
 }
 static void MustBlock(Action action,string label){
  try{action();}catch(Exception){return;}
  throw new Exception("FAIL "+label);
 }
 // The selected second has a yellow square on blue. All other frames are red.
 // Measure the square in the preview and the encoded MP4, not just the input metadata.
 static void CheckProjection(string path,bool fit,bool export){
  using(var b=new D.Bitmap(path)){
   Tests.Must(b.Width*16==b.Height*9&&(!export||b.Width==1080),"9:16 "+path);
   int x=b.Width/2,y=b.Height/2;
   // Locate the midpoint of the yellow/blue transition despite chroma subsampling.
   Func<int,int,bool> yellow=(i,j)=>{var p=b.GetPixel(i,j);return p.R>p.B&&p.G>p.B;};
   Tests.Must(yellow(x,y)&&b.GetPixel(x/2,y).B>160,"selected clip content");
   int w=0,h=0;
   while(w<x&&yellow(x+w,y))w++;
   while(h<y&&yellow(x,y+h))h++;
   double expected=16*(fit?b.Width/320.0:b.Height/180.0);
   Tests.Must(Math.Abs(w-expected)<=4&&Math.Abs(h-expected)<=4,"unstretched "+(fit?"fit":"crop")+" "+w+"x"+h);
  }
 }
 static void ShortsTest(Studio fixture){
  var ct=CancellationToken.None;
  var path=Path.Combine(fixture.Dir,"landscape.mp4");
  fixture.Run("ffmpeg","-v error -y -f lavfi -i color=red:s=320x180:r=10:d=182 "+
   "-vf \"drawbox=color=blue:t=fill:enable='between(t,1,1.99)',drawbox=x=144:y=74:w=32:h=32:color=yellow:t=fill:enable='between(t,1,1.99)'\" "+
   "-c:v libx264 -preset ultrafast -g 20 landscape.mp4",ct);
  var ai=new StudioWire();
  foreach(var invalid in new[]{new[]{-1d,1d},new[]{0d,0d},new[]{0d,181d},new[]{183d,1d}}){
   MustBlock(()=>new Studio(path,invalid[0],invalid[1]).Analyze("","en",null,ai,s=>{},ct),"invalid clip bounds");
  }
  var longest=new Studio(path);
  longest.Analyze("","en",null,ai,s=>{},ct);
  Tests.Must(longest.SourceSeconds>180&&longest.Seconds==180&&longest.Start==0,"default 180 second cap");
  if(Environment.GetCommandLineArgs().Contains("--limit")){
   string full=longest.Render("",null,false,false,ct);
   string probe=longest.Run("ffmpeg","-hide_banner -i \""+full+"\" -frames:v 1 -f null -",ct);
   Tests.Must(probe.Contains("Duration: 00:03:00.00"),"three-minute export limit");
   Console.WriteLine("PASS 182s source -> 180s 1080x1920 MP4");
  }
  File.WriteAllText(Path.ChangeExtension(path,".srt"),
   "1\n00:00:00,000 --> 00:00:00,800\nOUTSIDE1\n\n2\n00:00:00,900 --> 00:00:01,300\nINSIDE1\n\n"+
   "3\n00:00:01,600 --> 00:00:02,200\nINSIDE2\n\n4\n00:00:02,400 --> 00:00:03,000\nOUTSIDE2\n",Encoding.UTF8);
  foreach(bool fit in new[]{true,false}){
   var clip=new Studio(path,1,1,fit);
   clip.Analyze("Test","en","dummy",ai,s=>{},ct);
   Tests.Must(!clip.Audio&&clip.Start==1&&clip.Seconds==1&&clip.Script=="INSIDE1 INSIDE2","selected script and duration");
   Tests.Must(ai.Body.Contains("INSIDE1")&&!ai.Body.Contains("OUTSIDE"),"AI receives only selected transcript");
   var srt=File.ReadAllText(Path.Combine(clip.Dir,"speech.srt"));
   Tests.Must(srt.Contains("00:00:00,000 --> 00:00:00,300")&&srt.Contains("00:00:00,600 --> 00:00:01,000"),"clipped and rebased captions");
   CheckProjection(clip.Cover,fit,false);
   var output=clip.Render("",null,false,false,ct);
   var info=clip.Run("ffmpeg","-hide_banner -i \""+output+"\" -ss 0.4 -frames:v 1 still.png",ct);
   Tests.Must(Regex.IsMatch(info,@"Video: h264[^\r\n]*1080x1920[^\r\n]*SAR 1:1[^\r\n]*30 fps")&&
    info.Contains("Duration: 00:00:01.00")&&!info.Contains("Audio:"),"1s silent 1080p vertical H.264, square pixels, 30 fps");
   CheckProjection(Path.Combine(clip.Dir,"still.png"),fit,true);
  }
  Console.WriteLine("PASS Shorts: clip bounds, 180s cap, SRT rebase, selected AI context, fit and crop pixels, silent MP4");
 }
 public void StudioTest(){
  string path=Path.GetFullPath("testing/Новый ролик.mp4");
  var ct=CancellationToken.None;
  var fixture=new Studio(path);
  Directory.CreateDirectory(fixture.Dir);
  string wav=Path.Combine(fixture.Dir,"test.wav");
  string voice;
  using(var s=new SpeechSynthesizer()){
   var local=s.GetInstalledVoices().FirstOrDefault(v=>v.Enabled&&v.VoiceInfo.Culture.TwoLetterISOLanguageName=="ru");
   if(local!=null)s.SelectVoice(local.VoiceInfo.Name);
   voice=s.Voice.Name;s.SetOutputToWaveFile(wav);
   s.Speak(local!=null?"Сегодня мы проверяем автоматические субтитры. Это тест нового видео.":"Today we are testing automatic subtitles. This is a new video.");
  }
  fixture.Run("ffmpeg","-v error -y -f lavfi -i testsrc2=size=360x640:rate=24 -i test.wav -t 7 -c:v libx264 -pix_fmt yuv420p -c:a aac \""+path+"\"",ct);
  fixture=new Studio(path);
  var ai=new StudioWire();
  fixture.Analyze("Тест","auto","dummy",ai,Console.WriteLine,ct);
  Console.WriteLine("Transcript: "+fixture.Script+" "+fixture.Warning);
  Tests.Must(ai.Calls==1&&fixture.Description=="Тестовое описание."&&File.Exists(fixture.Cover)&&fixture.Script.Length>5&&fixture.Audio,"frames, Whisper and description");
  Tests.Must(Math.Abs(fixture.Seconds-7)<.05&&fixture.Seconds==fixture.SourceSeconds,"clamp to shorter source");
  var captionsOnly=fixture.Render(fixture.Script,null,true,false,ct);
  Tests.Must(File.Exists(captionsOnly),"burn local transcript");
  var cover=Path.ChangeExtension(path,".jpg");var captions=Path.ChangeExtension(path,".srt");
  File.Copy(fixture.Cover,cover,true);
  File.WriteAllText(captions,"1\r\n00:00:00,000 --> 00:00:02,000\r\nПервая часть.\r\n\r\n2\r\n00:00:02,000 --> 00:00:04,500\r\nВторая часть.",Encoding.UTF8);
  try{
   Page("New");E<CheckBox>("Burn").IsChecked=false;
   C("Voice").SelectedIndex=0;
   var before=File.GetLastWriteTimeUtc(path);
   SelectFile(path);WaitForMedia();
   Tests.Must(thumbFile==cover&&T("Desc").Text=="Первая часть. Вторая часть."&&rendered==null,"sidecars before export");
   MustBlock(()=>UploadFile(),"no original file upload without effects");
   var same=studio;C("Framing").SelectedIndex=1;WaitForMedia();
   Tests.Must(same==studio&&!studio.Fit&&T("Script").Text==studio.Script&&studio.Preview!=cover&&thumbFile==cover,"change framing without retranscribing or losing cover");
   C("Framing").SelectedIndex=0;WaitForMedia();
   E<CheckBox>("Burn").IsChecked=true;
   C("Voice").SelectedItem=C("Voice").Items.Cast<Choice>().First(v=>v.Id==voice);
   E<CheckBox>("Mix").IsChecked=true;
   RenderMovie();WaitForMedia();
   Tests.Must(UploadFile()!=path&&File.Exists(rendered)&&File.GetLastWriteTimeUtc(path)==before,"non-destructive upload");
   var info=studio.Run("ffmpeg","-i \""+rendered+"\" -ss 0.6 -frames:v 1 review.jpg",ct);
   Tests.Must(info.Contains("Video: h264")&&info.Contains("1080x1920")&&info.Contains("Audio: aac"),"vertical H264+AAC");
   File.Copy(Path.Combine(studio.Dir,"review.jpg"),"testing/review.jpg",true);
   Capture("studio",980,710);Stage(true);Capture("publish",980,710);Stage(false);
   Capture("studio-small",985,680);
   T("Script").Text="Новый текст";
   Tests.Must(rendered==null,"edit invalidates render");
   MustBlock(()=>UploadFile(),"no stale upload");
   C("Voice").SelectedIndex=0;
   E<CheckBox>("Burn").IsChecked=false;
   MustBlock(()=>UploadFile(),"no stale upload after turning off all effects");
   var original=studio.Render(studio.Script,null,true,false,ct);
   Tests.Must(File.Exists(original),"original SRT timing");
   var mockAI=new StudioWire();var savedWire=wire;wire=mockAI;
   data.StudioKey="dummy";UpdateKey();T("Script").Clear();
   GenerateText(true);WaitForMedia();
   Tests.Must(mockAI.Calls==1&&mockAI.Body.Contains("voiceover")&&T("Script").Text=="Тестовое описание.","AI narration script action");
   data.StudioKey=null;UpdateKey();wire=savedWire;
   T("ClipStart").Text="1,5";T("ClipLength").Text="1";C("Framing").SelectedIndex=1;
   Tests.Must(studio==null&&T("Script").Text==""&&rendered==null,"clip change resets derived state");
   RenderMovie();WaitForMedia();
   Tests.Must(studio!=null&&studio.Start==1.5&&studio.Seconds==1&&!studio.Fit&&File.Exists(UploadFile()),"one-click changed range export");
   T("ClipLength").Text="181";
   MustBlock(()=>UploadFile(),"invalid range must invalidate old result");
   Console.WriteLine("PASS Studio: local speech, frames, SRT, AI mock, voice, mix and render");
  }finally{File.Delete(cover);File.Delete(captions);}
  ShortsTest(fixture);
 }
}
}
