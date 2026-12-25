using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using J=System.Collections.Generic.Dictionary<string,object>;

namespace Kadr {
public partial class Job {
 // Committed means the requested action was accepted. Observed records what
 // YouTube actually reported. Old vaults have no observation: never infer one.
 public string Observed,LastCheckedUtc,PublishedUtc,CheckNote,ObservedWhen;
 public long NextCheckUtc;
 public int CheckFailures;
 public bool ThumbRejected,RecoveryHold;
 public bool VerifiedPublic(){
  return Observed=="public"&&!String.IsNullOrEmpty(LastCheckedUtc)&&!String.IsNullOrEmpty(Video);
 }
 public string PublicationLabel(){
  if(!Committed)return Util.DisplayState(State);
  if(VerifiedPublic())return "Published";
  switch(Observed){
   case "scheduled":return Time()<=DateTime.UtcNow?"Awaiting publication check":"Scheduled";
   case "private":return Mode==1?"Private":"Still private";
   case "unlisted":return Mode==2?"Unlisted":"Now unlisted";
   case "processing":return "Processing";
   case "changed":return "Schedule changed";
   case "missing":return "Unavailable";
   case "failed":return "Processing failed";
   default:return "Unverified";
  }
 }
 public bool NeedsAttention(){
  return State=="Ошибка"||Observed=="failed"||Observed=="missing"||Observed=="changed"||Observed=="unknown"||
   (Committed&&((Observed=="private"&&Mode!=1)||(Observed=="unlisted"&&Mode!=2)||(VerifiedPublic()&&(Mode==1||Mode==2))));
 }
}

static class Publication {
 internal static bool Failed(J info){
  string status=Util.Str(Util.Obj(info,"status"),"uploadStatus");
  string proc=Util.Str(Util.Obj(info,"processingDetails"),"processingStatus");
  return status=="failed"||status=="rejected"||status=="deleted"||proc=="failed"||proc=="terminated";
 }
 internal static bool Processed(J info){
  string proc=Util.Str(Util.Obj(info,"processingDetails"),"processingStatus");
  return !Failed(info)&&(proc=="succeeded"||(proc==""&&Util.Str(Util.Obj(info,"status"),"uploadStatus")=="processed"));
 }
 static void Record(Job job,DateTime now,string observation,string state,string note,long next){
  job.Observed=observation;job.CheckNote=note;job.NextCheckUtc=next;job.LastCheckedUtc=Util.Utc(now);
  if(job.Committed){job.State=state;job.Note="";}
 }
 internal static void Unknown(Job job,DateTime now,string note,string observation="unknown"){
  job.CheckFailures=Math.Min(8,job.CheckFailures+1);
  int wait=Math.Min(3600,30<<(job.CheckFailures-1));
  Record(job,now,observation,"Не подтверждено",note,now.AddSeconds(wait).Ticks);
 }
 internal static void Observe(Job job,J info,DateTime now){
  if(info==null){
   Unknown(job,now,"Not returned by YouTube. Check access or deletion in Studio.","missing");return;
  }
  var snippet=Util.Obj(info,"snippet");
  if(String.IsNullOrEmpty(job.Video)||String.IsNullOrEmpty(job.Owner)||Util.Str(info,"id")!=job.Video||Util.Str(snippet,"channelId")!=job.Owner){
   Unknown(job,now,"The video or channel ID does not match. Check Studio.");return;
  }
  var status=Util.Obj(info,"status");
  string privacy=Util.Str(status,"privacyStatus"),when=Util.Str(status,"publishAt");
  job.ObservedWhen=when;
  if(Failed(info)){
   Record(job,now,"failed","Ошибка обработки","Rejected, deleted or processing failed. Inspect the video in Studio.",0);return;
  }
  if(privacy!="private"&&privacy!="public"&&privacy!="unlisted"){
   Unknown(job,now,"YouTube did not report visibility. Check access in Studio.");return;
  }
  if(!job.Committed&&job.FinalSent&&Publisher.Matches(job,info)){
   job.Committed=true;job.PriorWhen=null;job.RecoveryHold=false;
  }
  if(!Processed(info)){
   Unknown(job,now,"Waiting for YouTube to finish processing. Do not upload another copy.","processing");return;
  }
  if(privacy=="public"){
   DateTime published;
   if(DateTime.TryParse(Util.Str(snippet,"publishedAt"),CultureInfo.InvariantCulture,
     DateTimeStyles.AdjustToUniversal|DateTimeStyles.AssumeUniversal,out published))job.PublishedUtc=Util.Utc(published);
   else job.PublishedUtc=null;
   string note=job.Mode==1||job.Mode==2?"Visibility changed to public. Review in Studio.":"Public and processed on YouTube.";
   if(job.PublishedUtc==null)note+=" Publication timestamp unavailable.";
   Record(job,now,"public","Опубликовано",note,job.PublishedUtc==null?now.AddHours(1).Ticks:0);
  }else if(privacy=="private"&&when!=""&&job.Mode==0&&Publisher.Matches(job,info)){
   if(job.Time()<=now){
    Unknown(job,now,"The scheduled time has passed but the video is still private. Inspect Studio.","private");return;
   }
   Record(job,now,"scheduled","Запланировано","YouTube accepted the schedule. Publication not yet confirmed.",Math.Min(job.Time().Ticks,now.AddHours(6).Ticks));
  }else if(privacy=="private"&&when!=""){
   Record(job,now,"changed","Изменено расписание","YouTube reports a different schedule: "+when+". Check Studio.",now.AddMinutes(10).Ticks);
  }else{
   bool intended=privacy=="private"?job.Mode==1:job.Mode==2;
   if(!intended){
    Unknown(job,now,"YouTube reports "+privacy+" without the expected schedule. Check visibility and restrictions in Studio.",privacy);return;
   }
   Record(job,now,privacy,privacy=="private"?"Закрытый доступ":"По ссылке","Visibility confirmed by YouTube.",0);
  }
  job.CheckFailures=0;
 }
 internal static void Restore(Job j){
  if(j.Committed){
   if(String.IsNullOrEmpty(j.Observed)){
    j.State="Не подтверждено";j.Note="";j.CheckNote="This history entry needs a fresh YouTube check.";
   }
  }else if(j.State!="Ошибка"&&j.State!="Ожидает старта"&&j.State!="Обработка видео"&&j.State!="На паузе"){
   j.State="На паузе";j.Note="Interrupted. Resume checks the saved video or session first.";
  }
  if(j.Committed||j.FinalSent)j.NextCheckUtc=String.IsNullOrEmpty(j.Video)?0:DateTime.UtcNow.Ticks;
 }
}

public partial class MainUI {
 CancellationTokenSource statusCheck;
 System.Windows.Forms.NotifyIcon publicationAlert;
 System.Drawing.Icon publicationIcon;
 bool closed;
 void OnNetworkChanged(object sender,NetworkAvailabilityEventArgs args){
  if(!args.IsAvailable||Win.Dispatcher.HasShutdownStarted)return;
  Win.Dispatcher.BeginInvoke(new Action(()=>{
   if(closed)return;
   foreach(var job in data.Jobs.Where(j=>j.Observed=="unknown"&&j.NextCheckUtc>0))job.NextCheckUtc=DateTime.UtcNow.Ticks;
   PollPublicationStatus();
  }));
 }
 void InitPublicationChecks(){
  foreach(var job in data.Jobs){
   Publication.Restore(job);
   if(!job.Committed&&!job.RecoveryHold&&(String.IsNullOrWhiteSpace(job.RightsProof)||String.IsNullOrEmpty(job.FileHash))){
    job.RecoveryHold=true;job.State="На паузе";
    job.Note="Legacy job. Recheck the channel, file and usage rights before continuing.";
   }
  }
  if(vault.Recovered)Win.Loaded+=(s,e)=>Notice("Loaded the encrypted backup. Check Studio for more recent activity. Pending jobs are paused.",true);
  Win.Loaded+=(s,e)=>NetworkChange.NetworkAvailabilityChanged+=OnNetworkChanged;
  Win.Closed+=(s,e)=>{
   closed=true;
   NetworkChange.NetworkAvailabilityChanged-=OnNetworkChanged;
   if(statusCheck!=null)statusCheck.Cancel();
   if(publicationAlert!=null)publicationAlert.Dispose();
   if(publicationIcon!=null)publicationIcon.Dispose();
  };
 }
 bool ConfirmRecovery(Job job){
  if(!data.Channels.Any(c=>c.Id==job.Owner))throw new Exception("Reconnect the original channel first.");
  if(String.IsNullOrEmpty(job.Video)){
   if(File.Exists(job.File)){
    var file=new System.IO.FileInfo(job.File);
    if(file.Length!=job.Size||file.LastWriteTimeUtc.Ticks!=job.Stamp)throw new Exception("The source changed. Restore the original video.");
    var hash=Pilot.Fingerprint(job.File);
    if(!String.IsNullOrEmpty(job.FileHash)&&job.FileHash!=hash)throw new Exception("The video does not match the reviewed file.");
    job.FileHash=hash;
   }else if(String.IsNullOrEmpty(job.Session))throw new Exception("Restore the original file first.");
  }
  string overlap=String.IsNullOrEmpty(job.FileHash)?null:Pilot.Collision(data,job);
  var panel=new StackPanel{Margin=new Thickness(18)};
  var dialog=new Window{Owner=Win,Title="Review recovered upload",Content=new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto},
   Width=510,Resources=Root.Resources,MaxHeight=SystemParameters.WorkArea.Height,SizeToContent=SizeToContent.Height,
   WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Ink("#141414"),Foreground=Ink("#FAFAFA")};
  Text(panel,job.Title,17,"#FAFAFA",true);
  Text(panel,NameOf(job)+" · "+job.Owner+"\n"+job.Plan()+"\n"+(job.Video??job.File));
  if(overlap!=null)Text(panel,"Some source clips were used on "+overlap+". Verify this edit.",14,"#FFD046");
  Text(panel,"Check Studio for any newer copy or schedule. Record permission for footage and audio before resuming.");
  var proof=new TextBox{Text=job.RightsProof??"",TextWrapping=TextWrapping.Wrap,MaxLength=1500,MinHeight=42,MaxHeight=120,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
  panel.Children.Add(proof);
  var confirm=Btn(panel,"I checked Studio, the destination and rights — resume",()=>dialog.DialogResult=true,true);
  confirm.IsEnabled=!String.IsNullOrWhiteSpace(proof.Text);
  proof.TextChanged+=(s,e)=>confirm.IsEnabled=!String.IsNullOrWhiteSpace(proof.Text);
  Btn(panel,"Cancel",()=>dialog.DialogResult=false);
  if(dialog.ShowDialog()!=true)return false;
  job.RightsProof=proof.Text.Trim();job.ReviewedUtc=Util.Utc(DateTime.UtcNow);job.RecoveryHold=false;
  return true;
 }
 void ResumeJob(Job job){
  if(connecting||revise==job.Key||activeId==job.Key||job.Committed||Waiting(job)||!data.Jobs.Contains(job))
   throw new Exception("The job changed. Reopen the queue before continuing.");
  var pending=Copy(job);
  if(pending.RecoveryHold&&!ConfirmRecovery(pending))return;
  if(!data.Jobs.Contains(job)||job.Committed||job.Key==activeId)throw new Exception("The job changed. Reopen the queue before continuing.");
  pending.State=pending.Starts()>DateTime.UtcNow?"Ожидает старта":"В очереди";
  pending.Note="";pending.RetryUtc=0;
  int index=data.Jobs.IndexOf(job);data.Jobs[index]=pending;
  try{Save();}catch{data.Jobs[index]=job;throw;}
  Pump();RenderJobs();
 }
 void CheckDetails(Panel details,Panel buttons,Job job){
  if(String.IsNullOrEmpty(job.Video))return;
  string latest=String.IsNullOrEmpty(job.LastCheckedUtc)?"Not checked":job.LastCheckedUtc.Replace("T"," ").Replace("Z"," UTC");
  Text(details,job.Video+" · "+latest+" · "+job.CheckNote,12,job.NeedsAttention()?"#FFB6BE":"#A1A5AD");
  if(job.Key!=activeId&&job.Key!=revise&&(job.Committed||!Waiting(job)))Btn(buttons,"Check again",()=>RefreshPublicationStatus(job));
 }
 void PublicationNotice(Job job){
  string summary=NameOf(job)+" · "+job.Title+" — "+job.PublicationLabel();
  Notice(summary,job.NeedsAttention());
  if(!Win.IsLoaded||Win.WindowState!=WindowState.Minimized)return;
  try{
   if(publicationAlert==null){
    publicationIcon=System.Drawing.Icon.ExtractAssociatedIcon(System.Reflection.Assembly.GetExecutingAssembly().Location);
    publicationAlert=new System.Windows.Forms.NotifyIcon{Icon=publicationIcon,Visible=true,Text="Maker"};
    publicationAlert.BalloonTipClicked+=(s,e)=>{Win.WindowState=WindowState.Normal;Win.Activate();Page((string)publicationAlert.Tag);};
   }
   publicationAlert.Tag=job.Committed?"History":"Queue";
   publicationAlert.ShowBalloonTip(5000,"Maker",summary,job.NeedsAttention()?System.Windows.Forms.ToolTipIcon.Warning:System.Windows.Forms.ToolTipIcon.Info);
  }catch(Exception e){System.Diagnostics.Trace.TraceWarning("Windows notification failed: "+e.GetType().Name);}
 }
 void RefreshPublicationStatus(Job selected=null){
  int count=0;
  foreach(var job in data.Jobs.Where(x=>(selected==null||x==selected)&&!String.IsNullOrEmpty(x.Video)&&
    x.Key!=activeId&&x.Key!=revise&&(x.Committed||!Waiting(x)))){
   job.NextCheckUtc=DateTime.UtcNow.Ticks;count++;
  }
  Notice(count==0?"No uploaded videos to check.":"Requested "+count+" YouTube check(s). See the last check time on each video.");
  PollPublicationStatus(true);
 }
 // Read only; never let a slow history check hold the upload queue. Snapshot
 // identities protect against concurrent edits, retries, sign-in or removal.
 async void PollPublicationStatus(bool manual=false){
  if(statusCheck!=null||closed||quitting||connecting||(!manual&&!Win.IsLoaded))return;
  var now=DateTime.UtcNow;
  var due=data.Jobs.Where(j=>j.NextCheckUtc>0&&j.NextCheckUtc<=now.Ticks&&!String.IsNullOrEmpty(j.Video)&&
   j.Key!=activeId&&j.Key!=revise&&(j.Committed||!Waiting(j))).OrderBy(j=>j.NextCheckUtc).ToList();
  if(due.Count==0)return;
  string owner=due[0].Owner;
  var jobs=due.Where(j=>j.Owner==owner).Take(50).ToArray();
  var ch=data.Channels.FirstOrDefault(c=>c.Id==owner);
  var cancel=statusCheck=new CancellationTokenSource(TimeSpan.FromSeconds(25));
  try{
   Dictionary<string,J> statuses=null;string error=null;
   if(ch==null)error="Channel disconnected. Reconnect the original channel.";
   else{
    var session=new Channel{Id=ch.Id,Refresh=ch.Refresh,Client=ch.Client,Secret=ch.Secret,Access=ch.Access,Until=ch.Until};
    var oldRefresh=ch.Refresh;
    var snapshot=jobs.Select(Copy).ToArray();
    try{
     statuses=await Task.Run(()=>{
      var api=new Api(session,wire,cancel.Token,()=>{});
      api.Identity();
      return api.ReadStatuses(snapshot);
     });
    }catch(Exception e){
     error=cancel.IsCancellationRequested?"Check timed out. Check your connection.":Util.Friendly(e);
    }
    if(closed||!data.Channels.Contains(ch))return;
    if(ch.Refresh==oldRefresh){
     ch.Refresh=session.Refresh;
     if(session.Until>ch.Until){ch.Access=session.Access;ch.Until=session.Until;}
    }
   }
   foreach(var job in jobs){
    if(!data.Jobs.Contains(job)||job.Key==revise||job.Key==activeId||(!job.Committed&&Waiting(job)))continue;
    string previous=job.Observed;bool wasAttention=job.NeedsAttention();
    if(error!=null)Publication.Unknown(job,DateTime.UtcNow,error);
    else{
     J info;statuses.TryGetValue(job.Video,out info);Publication.Observe(job,info,DateTime.UtcNow);
    }
    if(previous!=job.Observed&&(job.VerifiedPublic()||(!wasAttention&&job.NeedsAttention())))PublicationNotice(job);
   }
   Save();RenderJobs();
   if(page=="Dashboard")DashboardView();
  }catch(Exception e){if(!closed)Notice(Util.Friendly(e),true);}
  finally{cancel.Dispose();statusCheck=null;}
 }
}
}
