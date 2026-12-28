using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using J=System.Collections.Generic.Dictionary<string,object>;

namespace Kadr {
public partial class Data {
 public List<UploadRecord> Uploads=new List<UploadRecord>();
 public List<PlanSlot> Slots=new List<PlanSlot>();
}
public partial class Channel {
 public bool RequestAnalytics;
 public Recipe Recipe=new Recipe();
}
public partial class Job {
 public string FileHash,BundleId,PlanId,Theme,Format,Style,RightsProof,ReviewedUtc,SourceNotes;
 public string[] SourceKeys=new string[0];
 public double? CostUsd,ElapsedSeconds,Duration;
 public int? AiCalls;
}
public class UploadRecord {
 public string Key,Owner,Video,FileHash,BundleId,When;
 public string[] SourceKeys;
}
public static class Pilot {
 public static string Hash(Stream fs){
  fs.Position=0;
  try{using(var hash=SHA256.Create())return BitConverter.ToString(hash.ComputeHash(fs)).Replace("-","").ToLowerInvariant();}
  finally{fs.Position=0;}
 }
 public static string Fingerprint(string path){
  using(var fs=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.SequentialScan))return Hash(fs);
 }
 public static bool Occupied(Data d,string owner,DateTime utc,string except=null){
  return d.Jobs.Any(j=>j.Owner==owner&&j.Key!=except&&j.Mode==0&&Math.Abs((j.Time()-utc).TotalSeconds)<60);
 }
 // Keep a small, independent tombstone even after the job or its channel is removed.
 public static void Archive(Data d){
  foreach(var j in d.Jobs.Where(j=>!String.IsNullOrEmpty(j.FileHash)&&
    (!String.IsNullOrEmpty(j.Video)||!String.IsNullOrEmpty(j.Session)))){
   var record=d.Uploads.FirstOrDefault(x=>x.Key==j.Key);
   if(record==null){
    record=new UploadRecord{Key=j.Key,Owner=j.Owner,FileHash=j.FileHash,BundleId=j.BundleId,SourceKeys=j.SourceKeys,When=j.Created};
    d.Uploads.Add(record);
   }
   if(!String.IsNullOrEmpty(j.Video))record.Video=j.Video;
  }
 }
 public static void CheckReview(Job j,J metadata,string proof,bool confirmed){
  string owner=Util.Str(metadata,"channel_id");
  if(owner!=""&&j.Owner!=owner)throw new Exception("Wrong destination. Select the assigned channel: "+owner);
  if(!confirmed||String.IsNullOrWhiteSpace(proof))
   throw new Exception("Review all sources and document permission for both the footage and the audio.");
  j.RightsProof=proof.Trim();j.ReviewedUtc=Util.Utc(DateTime.UtcNow);
  j.BundleId=Util.Str(metadata,"bundle_id");j.PlanId=Util.Str(metadata,"plan_id");
  j.Theme=Util.Str(metadata,"theme");j.Format=Util.Str(metadata,"format");j.Style=Util.Str(metadata,"text_style");
  var usage=Util.Obj(metadata,"usage");
  j.CostUsd=Number(usage,"cost_usd");j.ElapsedSeconds=Number(usage,"elapsed_seconds");
  j.AiCalls=(int?)Number(usage,"ai_calls");
  j.SourceNotes=SourceNotes(metadata);
  j.Duration=Number(metadata,"duration_seconds");
  j.SourceKeys=Util.Items(metadata,"sources").SelectMany(s=>new[]{Util.Str(s,"video_id"),Util.Str(s,"sha256"),Util.Str(s,"similar_to")})
   .Where(s=>!String.IsNullOrWhiteSpace(s)).Distinct().ToArray();
 }
 public static double? Number(J item,string key){
  double n;
  return Double.TryParse(Util.Str(item,key),NumberStyles.Float,CultureInfo.InvariantCulture,out n)&&n>=0&&!Double.IsInfinity(n)?(double?)n:null;
 }
 public static string SourceNotes(J metadata){
  var sources=Util.Items(metadata,"sources").Select((s,i)=>(i+1)+". "+String.Join("  ",new[]{
   Util.Str(s,"author"),Util.Str(s,"url"),Util.Str(s,"video_id"),Util.Str(s,"filename"),Util.Str(s,"similar_to")==""?"":"Possible reused footage"
  }.Where(x=>x!=""))).ToArray();
  return sources.Length==0?"No source manifest. Verify the original files and record their origin below.":String.Join("\n",sources);
 }
 public static string Collision(Data d,Job j){
  if(String.IsNullOrEmpty(j.FileHash))throw new Exception("Missing video fingerprint.");
  foreach(var old in d.Jobs.Where(x=>String.IsNullOrEmpty(x.FileHash)&&File.Exists(x.File))){
   var fi=new FileInfo(old.File);
   if(fi.Length==old.Size&&fi.LastWriteTimeUtc.Ticks==old.Stamp)old.FileHash=Fingerprint(old.File);
  }
  Archive(d);
  var candidates=d.Uploads.Concat(d.Jobs.Select(x=>new UploadRecord{Owner=x.Owner,FileHash=x.FileHash,
    Video=x.Video,Key=x.Key,SourceKeys=x.SourceKeys,BundleId=x.BundleId}));
  string overlap=null;
  foreach(var old in candidates.Where(x=>x.Key!=j.Key)){
   if(old.FileHash==j.FileHash||(!String.IsNullOrEmpty(j.BundleId)&&j.BundleId==old.BundleId))
    throw new Exception("Duplicate file or draft on "+old.Owner+". Check "+(String.IsNullOrEmpty(old.Video)?"the existing upload session":"YouTube video "+old.Video)+" instead of uploading again.");
   if(old.SourceKeys!=null&&j.SourceKeys!=null&&old.SourceKeys.Intersect(j.SourceKeys).Any())overlap=old.Owner;
  }
  return overlap;
 }
}
public partial class MainUI {
 J reviewMetadata;
 string inputFolder;
 void InitPilot(){
  On("DashboardNav",()=>Page("Dashboard"));On("PlannerNav",()=>Page("Planner"));
  On("SaveRecipe",SaveRecipe);
  On("ClearSlot",()=>SetSlot(null));
  On("PickBundle",ChooseInput);
  On("ClearBundle",()=>SetInput(null));
  On("ImportReady",()=>Pick("Finished Short|*.mp4",OpenFinished));
  On("EditMetadata",()=>SetEditing(T("Title").IsReadOnly));
  T("RightsProof").TextChanged+=(s,e)=>E<CheckBox>("RightsOK").IsChecked=false;
  C("MakerFormat").ItemsSource=Recipe.Formats;C("MakerFormat").SelectedIndex=0;
  C("MakerFormat").SelectionChanged+=(s,e)=>{
   var selected=C("MakerFormat").SelectedItem as Choice;bool rank=selected!=null&&selected.Id!="story"&&selected.Id!="memes";
   var smart=E<CheckBox>("OptSmart");smart.IsEnabled=rank;if(!rank)smart.IsChecked=false;
   ShowFormat();
  };
  C("MakerChannel").SelectionChanged+=(s,e)=>{if(!fillingDestinations)LoadRecipe();};
  var tick=new DispatcherTimer{Interval=TimeSpan.FromMinutes(1)};
  tick.Tick+=(s,e)=>Try(()=>{CollectAnalytics(false);if(page=="Dashboard")UpdateSummary();});
  tick.Start();Win.Closed+=(s,e)=>{tick.Stop();analyticsStop.Cancel();};
  ResetReview();
 }
 // SelectedItem, not SelectedValue: WPF updates the latter only after SelectionChanged.
 bool Memes(){var choice=C("MakerFormat").SelectedItem as Choice;return choice!=null&&choice.Id=="memes";}
 // Text styles are drawn only on Shorts; the source line shows where clips come from.
 void ShowFormat(){
  E<ListBox>("MakerTextStyle").IsEnabled=!Memes()&&makerProcess==null;
  if(inputFolder==null)UpdateKey();
 }
 void SetEditing(bool editable){
  foreach(var name in new[]{"Title","Desc","Tags"})T(name).IsReadOnly=!editable;
  B("EditMetadata").Content=editable?"Lock details":"Edit details";
  Show("PickImage",editable);
 }
 void ResetReview(){
  reviewMetadata=null;SetEditing(false);E<System.Windows.Controls.Image>("Frame").Stretch=System.Windows.Media.Stretch.UniformToFill;
  T("RightsProof").Clear();E<CheckBox>("RightsOK").IsChecked=false;
  L("RightsSources").Text=Pilot.SourceNotes(null);L("BindingLabel").Text="";
 }
 void UpdateBinding(){
  var ch=C("ChannelPick").SelectedItem as Channel;
  string expected=Util.Str(reviewMetadata,"channel_id");
  bool wrong=expected!=""&&(ch==null||ch.Id!=expected);
  L("BindingLabel").Foreground=Ink(wrong?"#FF8487":"#A4A5B0");
  L("BindingLabel").Text=wrong?"Assigned to "+expected+" — connect or select that channel":
   (ch==null?"Select a destination":(expected==""?"Selected: ":"Assigned: ")+ch.Id);
 }
 void BindReview(J metadata){
  reviewMetadata=metadata;
  string expected=Util.Str(metadata,"channel_id");
  C("ChannelPick").SelectedItem=data.Channels.FirstOrDefault(x=>x.Id==expected);
  C("Mode").SelectedIndex=-1;C("Audience").SelectedIndex=0;C("Artificial").SelectedIndex=0;
  E<RadioButton>("Now").IsChecked=false;
  E<RadioButton>("Timed").IsChecked=false;
  ApplyReviewCategory();UpdateBinding();
  L("RightsSources").Text=Pilot.SourceNotes(metadata);
  var slot=data.Slots.FirstOrDefault(x=>x.Id==Util.Str(metadata,"plan_id")&&x.Owner==expected);
  if(slot!=null){
   C("Zone").SelectedValue=slot.Zone;T("Hour").Text=slot.Clock;
   E<DatePicker>("Day").SelectedDate=slot.Date();
   L("BindingLabel").Text+="  ·  Plan: "+slot.Day+" "+slot.Clock+" (select Scheduled to use)";
  }
 }
 // Generated videos can suggest a YouTube category, such as Entertainment for compilations.
 void ApplyReviewCategory(){
  string id=Util.Str(reviewMetadata,"category_id");
  var options=C("Category").ItemsSource as System.Collections.Generic.IEnumerable<Choice>;
  if(id==""||options==null)return;
  var match=options.FirstOrDefault(x=>x.Id==id);
  if(match!=null)C("Category").SelectedItem=match;
 }
 void OpenFinished(string path){
  if(revise!=null||media!=null)throw new Exception("Finish rescheduling or processing first.");
  var directory=Path.GetDirectoryName(Path.GetFullPath(path));
  var root=MakerRoot();
  if(File.Exists(Path.Combine(directory,"metadata.json"))&&IsGeneratedPath(root,path)){
   ImportGenerated(root,path);Page("New");return;
  }
  if(!File.Exists(path)||!String.Equals(Path.GetExtension(path),".mp4",StringComparison.OrdinalIgnoreCase))
   throw new Exception("Select a finished MP4.");
  ResetStudio();T("Title").Clear();T("Desc").Clear();T("Tags").Clear();
  SelectFile(path,false);BindReview(null);SetEditing(true);T("Lang").Text="en";
  rendered=path;renderStamp=File.GetLastWriteTimeUtc(path).Ticks;generatedReady=true;
  Show("PreviewMovie",true);Show("ShowFolder",true);Show("DropPrompt",true);
  L("StudioStatus").Text="Local MP4 · watch the video and check its format before upload.";
  Stage(true);Page("New");
 }
 void SetInput(string folder){
  inputFolder=folder;Show("ClearBundle",folder!=null);
  if(folder==null)UpdateKey();else L("InputBundle").Text="Offline: "+Path.GetFileName(folder);
  L("InputBundle").ToolTip=folder;
  if(folder!=null){
   T("MakerCount").Text="1";
   string info=Path.Combine(folder,"info.json");
   if(File.Exists(info))T("MakerTopic").Text=Util.Str(Util.Parse(File.ReadAllText(info)),"search_title");
  }
 }
 void ChooseInput(){
  using(var dlg=new System.Windows.Forms.FolderBrowserDialog{Description="Choose a folder of ranked MP4 clips or a saved info.json bundle",ShowNewFolderButton=false}){
   if(dlg.ShowDialog()==System.Windows.Forms.DialogResult.OK)SetInput(dlg.SelectedPath);
  }
 }
 bool ReviewPilot(Job j){
  Pilot.CheckReview(j,reviewMetadata,T("RightsProof").Text,Checked("RightsOK"));
  j.FileHash=Pilot.Fingerprint(j.File);
  string expected=Util.Str(reviewMetadata,"video_sha256");
  if(expected!=""&&!String.Equals(expected,j.FileHash,StringComparison.OrdinalIgnoreCase))
   throw new Exception("The rendered video no longer matches its manifest. Restore the original or render it again.");
  string overlap=Pilot.Collision(data,j);
  if(overlap!=null&&!Ask("A source clip was already used on "+overlap+". Have you checked that this is a distinct, permitted edit?","Source overlap"))return false;
  return true;
 }
}
}
