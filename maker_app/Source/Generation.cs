using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

namespace Kadr {
internal sealed class TextStyleChoice : Choice {
 public BitmapSource Preview {get;private set;}
 public BitmapSource Heading {get;private set;}
 public TextStyleChoice(string id,string title):base(id,title){
  using(var stream=typeof(TextStyleChoice).Assembly.GetManifestResourceStream(id+".png")){
   Preview=BitmapFrame.Create(stream,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
  }
  Heading=new CroppedBitmap(Preview,new Int32Rect(0,0,Preview.PixelWidth,(int)Math.Round(Preview.PixelHeight*0.19)));
 }
}
internal sealed class MakerRun {
 internal string Name,Title,Args;
}
internal sealed class GeneratedBundle {
 internal string Folder,Video,Title,Error,Owner,Id,PlanId,Theme,Format,Style;
}
public partial class Data { public bool DetailedLog; }
public partial class MainUI {
 Process makerProcess;
 bool makerStopping, generatedReady;
 // Python marks debugging lines with this prefix (see get_data/video_finder.py).
 const string DetailPrefix="[debug] ";
 readonly StringBuilder shortLog=new StringBuilder(), detailedLog=new StringBuilder();
#if TEST
 string testProjectRoot;
#endif

 string MakerRoot(){
#if TEST
  if(testProjectRoot!=null)return testProjectRoot;
#endif
  return ProjectRoot();
 }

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
 static string MakerScript(string root){return "-u -X utf8 "+QuoteArg(Path.Combine(root,"create_video","maker.py"))+" -v";}
 string MakerArguments(string root,string topic,int count){
  string style=(string)E<ListBox>("MakerTextStyle").SelectedValue;
  var recipe=ReadRecipe();
  if(inputFolder!=null&&(topic==""||count!=1))throw new Exception("Choose a topic and one video for local generation.");
  if(activeSlot!=null&&(count!=1||activeSlot.Owner!=Destination()))throw new Exception("A planner slot is for one video on the selected channel.");
  string args=MakerScript(root);
  if(inputFolder==null)args+=(topic==""?" --auto":topic.StartsWith("-")?"":" "+QuoteArg(topic))+" -b";
  else args+=" --offline --from-folder "+QuoteArg(inputFolder);
  args+=" -c "+count.ToString(System.Globalization.CultureInfo.InvariantCulture);
  if(Destination()!="")args+=" --channel-id "+QuoteArg(Destination());
  if(activeSlot!=null)args+=" --plan-id "+QuoteArg(activeSlot.Id);
  args+=recipe.Arguments()+" --text-style "+style;
  if(inputFolder!=null||topic.StartsWith("-"))args+=" -- "+QuoteArg(topic);
  return args;
 }
 static bool HasTheme(Channel c){return c.Recipe!=null&&!String.IsNullOrWhiteSpace(c.Recipe.Topic);}
 // The theme is the niche, so AI picks a different topic within it for every video.
 List<MakerRun> ChannelRuns(string root,int count){
  return data.Channels.Where(HasTheme).Select(c=>new MakerRun{Name=c.Name,
   Title=c.Name+"  ·  "+c.Recipe.Topic.Trim(),
   Args=MakerScript(root)+" --auto -b -c "+count.ToString(System.Globalization.CultureInfo.InvariantCulture)+
    " --channel-id "+QuoteArg(c.Id)+c.Recipe.Arguments()+" --text-style "+(c.Recipe.Style??"classic")+
    " -- "+QuoteArg(c.Recipe.Topic.Trim())}).ToList();
 }
 void InitMaker(){
  var styles=E<ListBox>("MakerTextStyle");
  styles.ItemsSource=new[]{new TextStyleChoice("classic","Classic"),new TextStyleChoice("podium","Podium"),
                            new TextStyleChoice("rush","Rush")};
  styles.SelectedIndex=0;
  styles.SelectionChanged+=(s,e)=>{if(styles.SelectedIndex<0)styles.SelectedIndex=0;};
  On("MakerStart",StartMaker);
  On("MakerAll",StartAllChannels);
  On("MakerStop",StopMaker);
  var detailed=E<CheckBox>("DetailedLog");
  detailed.IsChecked=data.DetailedLog;
  RoutedEventHandler change=(s,e)=>Try(()=>{data.DetailedLog=detailed.IsChecked==true;ShowLog();Save();});
  detailed.Checked+=change;detailed.Unchecked+=change;
  ShowLog();
 }
 void MakerLine(string text){
  if(String.IsNullOrWhiteSpace(text))return;
  Win.Dispatcher.BeginInvoke(new Action(()=>{
   AddLog(text);
   if(text.TrimStart().StartsWith("Saved: ",StringComparison.Ordinal)&&page=="Queue")RenderJobs();
  }));
 }
 static void KeepLog(StringBuilder log,string line){
  log.AppendLine(line);
  if(log.Length>300000)log.Remove(0,log.Length-250000);
 }
 void AddLog(string text){
  string detail=DateTime.Now.ToString("HH:mm:ss  ",System.Globalization.CultureInfo.InvariantCulture)+text;
  bool hidden=text.StartsWith(DetailPrefix,StringComparison.Ordinal);
  KeepLog(detailedLog,detail);
  if(!hidden)KeepLog(shortLog,text);
  if(hidden&&!data.DetailedLog)return;
  var box=T("MakerLog");
  if(box.Text.Length>300000){ShowLog();return;}
  box.AppendText((data.DetailedLog?detail:text)+Environment.NewLine);
  box.ScrollToEnd();
 }
 void ShowLog(){
  var box=T("MakerLog");
  box.Text=(data.DetailedLog?detailedLog:shortLog).ToString();
  box.Height=data.DetailedLog?280:140;
  box.ScrollToEnd();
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
 bool ReadCount(out int count){
  count=0;
  if(makerProcess!=null){Notice("A generation batch is already running.",true);return false;}
  if(!Int32.TryParse(T("MakerCount").Text.Trim(),out count)||count<1||count>100){
   Notice("Enter a video count from 1 to 100.",true);return false;
  }
  return true;
 }
 void StartMaker(){
  int count;if(!ReadCount(out count))return;
  try{
   string root=MakerRoot();
   string topic=T("MakerTopic").Text.Trim();
   string args=MakerArguments(root,topic,count);
   var slot=activeSlot;
   if(slot!=null&&ReadGeneratedBundles(Path.Combine(root,"create_video","output")).Any(b=>b.PlanId==slot.Id&&b.Error==null))
    throw new Exception("This slot already has a video. Open it from Queue.");
   RunMaker(root,new List<MakerRun>{new MakerRun{Args=args}},inputFolder==null,slot);
  }catch(Exception e){Notice(Util.Friendly(e),true);}
 }
 void StartAllChannels(){
  int count;if(!ReadCount(out count))return;
  try{
   if(inputFolder!=null)throw new Exception("Clear the local clips first. Channel themes use TikTok search.");
   string root=MakerRoot();
   var runs=ChannelRuns(root,count);
   if(runs.Count==0)throw new Exception("Set a theme for at least one channel on the Channels page.");
   string list=String.Join("\n",data.Channels.Where(HasTheme).Select(c=>"•  "+c.Name+"  —  "+c.Recipe.Topic.Trim()+
    "  ("+Recipe.Formats.First(f=>f.Id==c.Recipe.Format).Title+")"));
   var skipped=data.Channels.Where(c=>!HasTheme(c)).Select(c=>c.Name).ToList();
   if(skipped.Count>0)list+="\n\nSkipped, no theme: "+String.Join(", ",skipped);
   if(!Ask("Make "+count+" video(s) for each of these channels?\n\n"+list+"\n\nOpenAI API charges apply.","Generate for all channels"))return;
   RunMaker(root,runs,true,null);
  }catch(Exception e){Notice(Util.Friendly(e),true);}
 }
 async void RunMaker(string root,List<MakerRun> runs,bool online,PlanSlot slot){
  try{
   string python=Path.Combine(root,"create_video",".venv","Scripts","python.exe");
   if(!File.Exists(python))throw new Exception("Python environment not found. Follow the setup instructions in the README.");
   if(online){
    UpdateKey();
    if(String.IsNullOrEmpty(astraKey)){OpenAstraSettings();Notice("Add an OpenAI API key for Astra first.",true);return;}
   }
   T("MakerLog").Clear();shortLog.Clear();detailedLog.Clear();Show("MakerLogPanel",true);
   E<System.Windows.Controls.Expander>("MakerLogPanel").IsExpanded=true;makerStopping=false;
   var unfinished=new List<string>();
   foreach(var run in runs){
    var process=new Process{StartInfo=new ProcessStartInfo(python,run.Args){
     WorkingDirectory=root,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,
     RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8}};
    process.StartInfo.EnvironmentVariables["PYTHONUNBUFFERED"]="1";
    if(online)process.StartInfo.EnvironmentVariables["MAKER_OPENAI_KEY"]=astraKey;
    process.OutputDataReceived+=(s,e)=>MakerLine(e.Data);
    process.ErrorDataReceived+=(s,e)=>MakerLine(e.Data);
    if(!process.Start())throw new Exception("Could not start generation.");
    makerProcess=process;B("MakerStart").IsEnabled=B("MakerAll").IsEnabled=false;
    E<ListBox>("MakerTextStyle").IsEnabled=false;Show("MakerStop",true);
    if(run.Title!=null)AddLog("=== "+run.Title+" ===");
    AddLog(DetailPrefix+"app: "+python+" "+run.Args);
    process.BeginOutputReadLine();process.BeginErrorReadLine();
    await Task.Run(()=>process.WaitForExit());
    AddLog(DetailPrefix+"app: exit code "+process.ExitCode);
    if(process.ExitCode!=0)unfinished.Add(run.Name);
    process.Dispose();makerProcess=null;
    if(makerStopping)break;
   }
   if(makerStopping){Notice("Generation stopped. Completed videos remain in the queue.");return;}
   if(unfinished.Count>0)throw new Exception((unfinished[0]==null?"Batch did not finish.":"Not finished: "+String.Join(", ",unfinished)+".")+
    " Check the log; completed videos remain in the queue.");
   if(slot!=null&&activeSlot==slot)SetSlot(null);
   Notice("Generation complete. Review the videos in the queue.");
  }catch(Exception e){Notice(Util.Friendly(e),true);}
  finally{
   if(makerProcess!=null){makerProcess.Dispose();makerProcess=null;}
   B("MakerStart").IsEnabled=B("MakerAll").IsEnabled=true;E<ListBox>("MakerTextStyle").IsEnabled=true;Show("MakerStop",false);
   if(page=="Queue")RenderJobs();
   if(page=="Dashboard")DashboardView();
   if(page=="Planner")PlannerView();
  }
 }
 static List<GeneratedBundle> ReadGeneratedBundles(string output){
  var results=new List<GeneratedBundle>();
  if(!Directory.Exists(output))return results;
  foreach(string folder in Directory.GetDirectories(output)
   .Where(p=>!Path.GetFileName(p).StartsWith(".",StringComparison.Ordinal))
   .OrderByDescending(p=>File.GetLastWriteTimeUtc(Path.Combine(p,"metadata.json")))){
   string metadataPath=Path.Combine(folder,"metadata.json");
   if(!File.Exists(metadataPath))continue;
   var item=new GeneratedBundle{Folder=folder};
   try{
    var metadata=Util.Parse(File.ReadAllText(metadataPath,Encoding.UTF8));
    item.Owner=Util.Str(metadata,"channel_id");item.Id=Util.Str(metadata,"bundle_id");item.PlanId=Util.Str(metadata,"plan_id");
    item.Theme=Util.Str(metadata,"theme");item.Format=Util.Str(metadata,"format");item.Style=Util.Str(metadata,"text_style");
    item.Title=Util.Str(metadata,"title");string filename=Util.Str(metadata,"video_file");
    if(String.IsNullOrWhiteSpace(item.Title)||String.IsNullOrWhiteSpace(filename)||
       filename!=Path.GetFileName(filename)||filename.IndexOfAny(new[]{'/','\\'})>=0||
       !String.Equals(Path.GetExtension(filename),".mp4",StringComparison.OrdinalIgnoreCase))
     throw new InvalidDataException("Invalid title or video filename.");
    item.Video=Path.Combine(folder,filename);
    if(!File.Exists(item.Video))throw new InvalidDataException("Video file is missing.");
   }catch(InvalidDataException error){item.Error=error.Message;}
   catch(IOException error){item.Error=error.Message;}
   catch(UnauthorizedAccessException error){item.Error=error.Message;}
   catch(ArgumentException error){item.Error=error.Message;}
   catch(InvalidOperationException error){item.Error=error.Message;}
   catch(InvalidCastException error){item.Error=error.Message;}
   results.Add(item);
  }
  return results;
 }
 int RenderGeneratedQueue(){
  var host=E<System.Windows.Controls.StackPanel>("GeneratedQueue");host.Children.Clear();
  if(page!="Queue")return 0;
  string root=MakerRoot();
  var bundles=ReadGeneratedBundles(Path.Combine(root,"create_video","output"));
  if(bundles.Count==0)return 0;
  Text(host,"GENERATED VIDEOS",14,"#D0D0D0",true);
  foreach(var bundle in bundles){
   var current=bundle;
   System.Windows.Controls.StackPanel box;Card(host,out box);
   Text(box,String.IsNullOrEmpty(current.Title)?Path.GetFileName(current.Folder):current.Title,17,"#FAFAFA",true);
   if(current.Error!=null)Text(box,"Cannot open bundle: "+current.Error,13,"#FF6583");
   else{
    var ch=data.Channels.FirstOrDefault(c=>c.Id==current.Owner);
    Text(box,(String.IsNullOrEmpty(current.Owner)?"Unassigned":ch==null?current.Owner:ch.ToString())+
     (String.IsNullOrEmpty(current.Format)?"":"   /   "+current.Format+"   /   "+current.Style),13);
    var jobs=data.Jobs.Where(j=>String.Equals(j.SourceFile??j.File,current.Video,StringComparison.OrdinalIgnoreCase)).ToList();
    Text(box,jobs.Count==0?"Ready for review":String.Join(" · ",jobs.Select(j=>NameOf(j)+": "+j.PublicationLabel())),13);
   }
   var row=new System.Windows.Controls.WrapPanel();box.Children.Add(row);
   if(current.Error==null)Btn(row,"Review & upload",()=>{
    if(revise!=null||media!=null)throw new Exception("Finish the current edit or media operation first.");
    ImportGenerated(root,current.Video);Page("New");
   },true);
   Btn(row,"Open folder",()=>Open(current.Folder));
  }
  if(data.Jobs.Any(j=>!j.Committed))Text(host,"UPLOAD JOBS",14,"#D0D0D0",true);
  return bundles.Count;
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
  ResetStudio();SelectFile(path,false);BindReview(metadata);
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
