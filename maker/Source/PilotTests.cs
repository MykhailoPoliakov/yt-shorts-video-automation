using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using J=System.Collections.Generic.Dictionary<string,object>;

namespace Kadr {
class PilotTests {
 static void Reject(Action test,string name){
  try{test();}catch(Exception){return;}
  throw new Exception("FAIL did not reject "+name);
 }
 sealed class Reports:IWire {
  public Resp Send(string method,string url,string token,string type,byte[] buffer,int count,J headers,CancellationToken cancel){
   Tests.Must(method=="GET"&&url.StartsWith("https://youtubeanalytics.googleapis.com/v2/reports?")&&
    url.Contains("video%3D%3DtestVideo")&&url.Contains("engagedViews"),"Analytics report filters");
   return new Resp(200,Util.Json(new {
    columnHeaders=new[]{"engagedViews","views","subscribersGained","averageViewPercentage","averageViewDuration","subscribersLost"}.Select(k=>new{name=k}).ToArray(),
    rows=new[]{new double[]{500,1012,5,109.5,26,1}}
   }));
  }
 }
 public static void Run(){
  string dir=Path.GetFullPath("testing/pilot");
  Directory.CreateDirectory(dir);
  var d=new Data();var vault=new Vault(dir);
  for(int n=0;n<10;n++)d.Channels.Add(new Channel{Alias="Channel "+n,Name=PlanSlot.Presets[n],Id="channel"+n,PreferredZone="UTC",PreferredTime="18:00",
    Categories={new Choice("22","People")},Recipe=new Recipe{Topic=PlanSlot.Presets[n],Format=n==1?"story":"quick",Workers=3,Normalize=n==0}});
  var start=DateTime.Today.AddDays(3);
  d.Slots=PlanSlot.Propose(d,d.Channels,start,true);
  Tests.Must(d.Slots.Count==30&&d.Slots.GroupBy(x=>x.Day).Select(g=>g.Count()).SequenceEqual(new[]{3,2,5,3,2,5,3,2,5}),"pilot waves");
  Tests.Must(PlanSlot.Propose(d,d.Channels,start,true).Count==0&&PlanSlot.Propose(d,d.Channels,start.AddDays(10),false).Count==70,"repeat planner and week");
  var file=Path.Combine(dir,"a.mp4");File.WriteAllBytes(file,new byte[]{3,4,5});
  var copy=Path.Combine(dir,"renamed.mp4");File.Copy(file,copy,true);
  string digest=Pilot.Fingerprint(file);
  var j=new Job{Owner="channel0",Title="=unsafe",File=file,FileHash=digest,Mode=0,When=Util.Utc(d.Slots[0].Utc()),Session="secretSession"};
  var manifest=Util.Parse(Util.Json(new {channel_id="channel0",bundle_id="abc",theme="Test",sources=new[]{new{video_id="123",sha256="sha",author="Creator"}},usage=new{ai_calls=7,cost_usd=0.021}}));
  Reject(()=>Pilot.CheckReview(j,manifest,"",true),"missing evidence");
  Reject(()=>Pilot.CheckReview(j,manifest,"owned",false),"missing review");
  Reject(()=>Pilot.CheckReview(new Job{Owner="channel1"},manifest,"owned",true),"wrong channel");
  Pilot.CheckReview(j,manifest,"owned",true);
  Tests.Must(j.AiCalls==7&&j.CostUsd==0.021&&j.SourceKeys.Contains("sha"),"provenance and cost");
  d.Jobs.Add(j);
  Tests.Must(Pilot.Occupied(d,j.Owner,j.Time())&&!Pilot.Occupied(d,"channel1",j.Time()),"per-channel scheduling");
  var dupe=new Job{Owner="channel3",FileHash=Pilot.Fingerprint(copy)};
  Reject(()=>Pilot.Collision(d,dupe),"duplicate renamed file in queue");
  j.Video="testVideo";j.Session=null;Pilot.Archive(d);d.Jobs.Clear();
  vault.Save(d);d=vault.Load();
  Reject(()=>Pilot.Collision(d,dupe),"duplicate after history deletion");
  dupe.FileHash="new";dupe.SourceKeys=new[]{"sha"};
  Tests.Must(Pilot.Collision(d,dupe)==j.Owner,"source warning");
  var now=DateTime.UtcNow;
  j.Observed="public";j.Committed=true;j.PublishedUtc=Util.Utc(now.AddHours(-25));j.LastCheckedUtc=Util.Utc(now);
  Tests.Must(Measurement.Due(j,now)==24&&Measurement.Due(j,now.AddHours(48))==72,"no false backfill");
  var c=d.Channels[0];c.Until=now.AddDays(1);c.Access="token";c.RequestAnalytics=true;
  Tests.Must(Auth.AuthUrl(c,"http://127.0.0.1:33/","state","verifier").Contains("yt-analytics.readonly"),"opt-in Analytics");
  var api=new Api(c,new Reports(),CancellationToken.None,()=>{});
  var m=api.Report(j.Video,j.PublishedUtc,24);
  Tests.Must(m.PerThousand()==10&&m.Stayed==null&&m.Percent==109.5&&m.Lost==1,"report by header and no fabricated stayed rate");
  Tests.Must(Measurement.Input("78,5",false,true)==78.5&&new Measurement{Engaged=0}.PerThousand()==null,"missing and locale metrics");
  Reject(()=>Measurement.Input("101",false,true),"invalid stayed percentage");
  Reject(()=>Measurement.ParseReport(new J(),24,now),"unavailable report");
  j.Metrics.Add(m);d.Jobs.Add(j);
  Tests.Must(Measurement.Due(j,now)==0,"snapshot recorded once");
  var export=Journal.Export(d).Last();
  Tests.Must(export.Contains("'=unsafe")&&!export.Contains("secretSession")&&!export.Contains("token"),"safe CSV export");
  var ui=new MainUI(vault,d);ui.PilotControls(file);
  Console.WriteLine("PASS 10-channel planner, rights, cross-channel dedup, Analytics snapshots, export and WPF");
 }
}
public partial class MainUI {
 public void PilotControls(string file){
  CreateFor(data.Channels[0],data.Slots[0]);
  string args=MakerArguments("project",T("MakerTopic").Text,1);
  Tests.Must(args.Contains("--channel-id \"channel0\"")&&args.Contains("--format quick")&&args.Contains("--normalize")&&args.Contains(data.Slots[0].Id),"profile and plan to CLI");
  Capture("profile",980,710);
  C("MakerChannel").SelectedValue="channel1";
  Tests.Must(!Checked("OptNormalize")&&(string)C("MakerFormat").SelectedValue=="story"&&activeSlot==null,"no profile leak");
  SetInput(Path.GetDirectoryName(file));
  string local=MakerArguments("project","-topic",1);
  Tests.Must(local.Contains("--offline --from-folder")&&!local.Contains(" -b ")&&local.EndsWith(" -- \"-topic\""),"safe local CLI");
  SetInput(null);
  string theme=data.Channels[2].Recipe.Topic;data.Channels[2].Recipe.Topic=" ";
  var runs=ChannelRuns("project",2);
  data.Channels[2].Recipe.Topic=theme;
  Tests.Must(runs.Count==9&&runs[0].Args.Contains("--auto -b -c 2 --channel-id \"channel0\" --format quick")&&
   runs[1].Args.Contains("--format story")&&runs[1].Args.EndsWith(" -- \""+data.Channels[1].Recipe.Topic+"\"")&&
   !runs.Any(r=>r.Args.Contains("\"channel2\"")),"each themed channel gets its own theme and profile");
  Page("Dashboard");Capture("dashboard",980,710);
  planOwner="channel0";Page("Planner");Capture("planner",980,710);
  OpenFinished(file);
  Tests.Must(C("ChannelPick").SelectedIndex<0&&!Checked("RightsOK")&&C("Mode").SelectedIndex<0&&T("Title").IsReadOnly==false,"manual review defaults");
  BindReview(new J{{"channel_id","channel1"},{"plan_id",data.Slots.First(s=>s.Owner=="channel1").Id}});
  Tests.Must(C("ChannelPick").SelectedItem==data.Channels[1]&&C("Mode").SelectedIndex==-1,"assigned channel, explicit visibility");
  data.Channels[1].Categories.Add(new Choice("24","Entertainment"));FillOptions();
  BindReview(new J{{"channel_id","channel1"},{"category_id","24"}});
  Tests.Must(((Choice)C("Category").SelectedItem).Id=="24","compilations are filed under Entertainment");
  C("MakerChannel").SelectedValue="channel3";C("MakerFormat").SelectedValue="memes";
  string memes=MakerArguments("project","",1);
  Tests.Must(memes.Contains("yt_long_memes")&&memes.EndsWith("-c 1 --channel-id \"channel3\"")&&!E<ListBox>("MakerTextStyle").IsEnabled&&
   L("InputBundle").Text.Contains("Instagram"),"long memes command");
  var saved=data.Channels[3].Recipe;data.Channels[3].Recipe=new Recipe{Format="memes"};
  Tests.Must(ChannelRuns("project",1).Any(r=>r.Args.Contains("yt_long_memes")&&r.Args.Contains("\"channel3\"")),"meme channels need no theme");
  data.Channels[3].Recipe=saved;
  C("MakerChannel").SelectedValue="channel1";
  Tests.Must(E<ListBox>("MakerTextStyle").IsEnabled&&L("InputBundle").Text.Contains("TikTok"),"back to Shorts");
  BindReview(new J{{"channel_id","channel1"},{"plan_id",data.Slots.First(s=>s.Owner=="channel1").Id}});
  T("RightsProof").Text="Owned";E<CheckBox>("RightsOK").IsChecked=true;ResetStudio();
  Tests.Must(!Checked("RightsOK")&&T("RightsProof").Text=="","new file invalidates permission");
 }
}
}
