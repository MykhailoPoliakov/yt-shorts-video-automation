using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;

namespace Kadr {
public partial class MainUI {
 Process makerProcess;
 bool makerStopping, generatedReady;

 static string QuoteArg(string value){
  var result=new StringBuilder("\"");int slashes=0;
  foreach(char c in value){
   if(c=='\\'){slashes++;continue;}
   if(c=='"'){result.Append('\\',slashes*2+1);result.Append(c);}
   else{result.Append('\\',slashes);result.Append(c);}
   slashes=0;
  }
  result.Append('\\',slashes*2);return result.Append('"').ToString();
 }
 static string ProjectRoot(){
  var dir=new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
  while(dir!=null){
   if(File.Exists(Path.Combine(dir.FullName,"create_video","maker.py"))&&
      Directory.Exists(Path.Combine(dir.FullName,"get_data")))return dir.FullName;
   dir=dir.Parent;
  }
  throw new Exception("Could not find the create_video and get_data project folders.");
 }
 void InitMaker(){
  On("MakerStart",StartMaker);
  On("MakerStop",StopMaker);
 }
 void MakerLine(string text){
  if(String.IsNullOrWhiteSpace(text))return;
  Win.Dispatcher.BeginInvoke(new Action(()=>{
   var log=T("MakerLog");
   log.AppendText(text+Environment.NewLine);
   if(log.Text.Length>12000)log.Text=log.Text.Substring(log.Text.Length-10000);
   log.ScrollToEnd();
  }));
 }
 void StopMaker(){
  if(makerProcess==null||makerProcess.HasExited)return;
  makerStopping=true;
  using(var stop=Process.Start(new ProcessStartInfo("taskkill.exe","/PID "+makerProcess.Id+" /T /F"){
   UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true})){
   string output=stop.StandardOutput.ReadToEnd(),error=stop.StandardError.ReadToEnd();
   stop.WaitForExit();
   if(stop.ExitCode!=0&&!makerProcess.HasExited)throw new Exception("Could not stop generation: "+output+" "+error);
  }
 }
 async void StartMaker(){
  if(makerProcess!=null||media!=null||revise!=null){Notice("Finish the current operation first.",true);return;}
  if((videoFile!=null||T("Title").Text!=""||T("Desc").Text!=""||T("Tags").Text!="")&&
     !Ask("Replace the current video and metadata after generation?"))return;
  string originalVideo=videoFile,originalTitle=T("Title").Text,originalDesc=T("Desc").Text,originalTags=T("Tags").Text;
  string root=null,temp=null;
  try{
   root=ProjectRoot();
   string python=Path.Combine(root,"create_video",".venv","Scripts","python.exe");
   if(!File.Exists(python))throw new Exception("Python environment not found. Follow the setup instructions in the README.");
   temp=Path.Combine(Path.GetTempPath(),"maker-"+Guid.NewGuid().ToString("N"));
   Directory.CreateDirectory(temp);
   string result=Path.Combine(temp,"result.json"),topic=T("MakerTopic").Text.Trim();
   string args="-u -X utf8 "+QuoteArg(Path.Combine(root,"create_video","maker.py"))+" "+
    (topic==""?"--auto":QuoteArg(topic))+" -b --result-file "+QuoteArg(result);
   var process=new Process{StartInfo=new ProcessStartInfo(python,args){
    WorkingDirectory=root,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,
    RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8}};
   process.StartInfo.EnvironmentVariables["PYTHONUNBUFFERED"]="1";
   process.OutputDataReceived+=(s,e)=>MakerLine(e.Data);
   process.ErrorDataReceived+=(s,e)=>MakerLine(e.Data);
   T("MakerLog").Clear();makerStopping=false;
   if(!process.Start())throw new Exception("Could not start generation.");
   makerProcess=process;B("MakerStart").IsEnabled=false;Show("MakerStop",true);
   process.BeginOutputReadLine();process.BeginErrorReadLine();
   await Task.Run(()=>process.WaitForExit());
   if(makerStopping){Notice("Generation stopped.");return;}
   if(process.ExitCode!=0||!File.Exists(result))throw new Exception("Generation failed. See the log for details.");
   string video=Util.Str(Util.Parse(File.ReadAllText(result,Encoding.UTF8)),"video_file");
   if(page!="New"||revise!=null||media!=null||videoFile!=originalVideo||
      T("Title").Text!=originalTitle||T("Desc").Text!=originalDesc||T("Tags").Text!=originalTags){
    Notice("Video saved, but the form changed. Open the file from: "+video);
    return;
   }
   ImportGenerated(root,video);
   Notice("Video ready. Review the video, reuse rights and publication settings.");
  }catch(Exception e){Notice(Util.Friendly(e),true);}
  finally{
   if(makerProcess!=null){makerProcess.Dispose();makerProcess=null;}
   B("MakerStart").IsEnabled=true;Show("MakerStop",false);
   if(temp!=null&&Directory.Exists(temp)){
    string result=Path.Combine(temp,"result.json");
    try{if(File.Exists(result))File.Delete(result);Directory.Delete(temp);}
    catch(IOException e){Notice("Could not remove temporary file: "+e.Message,true);}
    catch(UnauthorizedAccessException e){Notice("Could not remove temporary file: "+e.Message,true);}
   }
  }
 }
 void ImportGenerated(string root,string path){
  string output=Path.GetFullPath(Path.Combine(root,"create_video","output"))+Path.DirectorySeparatorChar;
  path=Path.GetFullPath(path);
  if(!path.StartsWith(output,StringComparison.OrdinalIgnoreCase)||!File.Exists(path)||
     !String.Equals(Path.GetExtension(path),".mp4",StringComparison.OrdinalIgnoreCase))
   throw new Exception("Invalid generated video path.");
  var metadata=Util.Parse(File.ReadAllText(Path.Combine(Path.GetDirectoryName(path),"metadata.json"),Encoding.UTF8));
  if(Util.Str(metadata,"video_file")!=Path.GetFileName(path))throw new Exception("Metadata does not match the video.");
  string title=Util.Str(metadata,"title"),description=Util.Str(metadata,"description");
  string thumbnail=Util.Str(metadata,"thumbnail_file");
  if(String.IsNullOrEmpty(thumbnail)||thumbnail!=Path.GetFileName(thumbnail)||
     thumbnail.IndexOfAny(new[]{'/','\\'})>=0)
   throw new Exception("Invalid generated thumbnail filename.");
  thumbnail=Path.Combine(Path.GetDirectoryName(path),thumbnail);
  Util.ValidateImage(thumbnail);
  object raw;metadata.TryGetValue("tags",out raw);
  var tags=raw as object[];
  if(String.IsNullOrWhiteSpace(title)||String.IsNullOrWhiteSpace(description)||tags==null||
     tags.Any(x=>!(x is string)))throw new Exception("Metadata is missing the title, description or tags.");
  ResetStudio();SelectFile(path,false);
  T("Lang").Text="en";T("Targets").Clear();
  T("Title").Text=autoTitle=title;T("Desc").Text=autoDescription=description;
  T("Tags").Text=String.Join(", ",tags.Cast<string>());
  SelectImage(thumbnail);E<System.Windows.Controls.Image>("Frame").Source=E<System.Windows.Controls.Image>("Thumb").Source;
  rendered=path;renderStamp=File.GetLastWriteTimeUtc(path).Ticks;generatedReady=true;
  B("Render").Content="Watch Short";Show("PreviewMovie",true);Show("ShowFolder",true);
  L("StudioStatus").Text="Ready: "+Path.GetFileName(path);Stage(true);
 }
}
}
