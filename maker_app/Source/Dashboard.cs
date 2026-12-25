using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using J=System.Collections.Generic.Dictionary<string,object>;

namespace Kadr {
static class Journal {
 // Escape formulas in all text columns (including titles imported from elsewhere).
 internal static string Csv(params object[] row){
  return String.Join(",",row.Select(value=>{
   string text=Convert.ToString(value,CultureInfo.InvariantCulture)??"";
   if(value is string&&text.TrimStart().Length>0&&"=+-@".Contains(text.TrimStart()[0]))text="'"+text;
   return "\""+text.Replace("\"","\"\"")+"\"";
  }));
 }
 internal static IEnumerable<string> Export(Data d){
  yield return Csv("channel_id","job_id","bundle_id","plan_id","video_id","topic","format","style","title",
    "status","scheduled_utc","published_utc","verified_utc","reviewed_utc","sha256","source_ids","sources",
    "rights_evidence","duration_s","gemini_calls","estimated_usd","generation_s","window_h","origin","taken_utc",
    "views","engaged_views","stayed_pct","avg_viewed_pct","avg_seconds","gained","lost","gained_per_1000_engaged");
  foreach(var j in d.Jobs){
   foreach(var m in j.Metrics.DefaultIfEmpty(new Measurement())){
    yield return Csv(j.Owner,j.Key,j.BundleId,j.PlanId,j.Video,j.Theme,j.Format,j.Style,j.Title,j.PublicationLabel(),
     j.When,j.PublishedUtc,j.LastCheckedUtc,j.ReviewedUtc,j.FileHash,String.Join(";",j.SourceKeys??new string[0]),
     j.SourceNotes,j.RightsProof,j.Duration,j.AiCalls,j.CostUsd,j.ElapsedSeconds,m.Hours==0?"":m.Hours.ToString(),m.Source,m.TakenUtc,
     m.Views,m.Engaged,m.Stayed,m.Percent,m.Seconds,m.Subscribers,m.Lost,m.PerThousand());
   }
  }
 }
 internal static J Usage(string root,DateTime today){
  string path=Path.Combine(root,"get_data",".maker","usage.json");
  if(!File.Exists(path))return null;
  J summary;
  using(var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
  using(var reader=new StreamReader(input))summary=Util.Parse(reader.ReadToEnd());
  return Util.Str(summary,"date")==today.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)?summary:null;
 }
 internal static string Suggestion(IEnumerable<Job> jobs){
  var rows=jobs.Select(j=>new{Job=j,Metric=j.Metrics.FirstOrDefault(x=>x.Hours==72)})
   .Where(x=>x.Metric!=null&&x.Metric.Percent.HasValue&&x.Metric.Engaged>0&&!String.IsNullOrEmpty(x.Job.Theme))
   .OrderByDescending(x=>x.Metric.Percent).ThenByDescending(x=>x.Metric.PerThousand()).ToArray();
  if(rows.Length<2)return "Compare at least two 72h readings to get a follow-up idea.";
  return "72h · highest average viewed: "+rows.First().Job.Theme+" ("+Measurement.Print(rows.First().Metric.Percent)+"%)"+
   " · lowest: "+rows.Last().Job.Theme+" ("+Measurement.Print(rows.Last().Metric.Percent)+"%). Try a new story on the first topic, keeping length similar.";
 }
}
public partial class MainUI {
 TextBlock totals,usageLabel;
 StackPanel channelStats;
 void UpdateSummary(){
  if(totals==null)return;
  var jobs=data.Jobs;
  var bundles=ReadGeneratedBundles(Path.Combine(MakerRoot(),"create_video","output"));
  totals.Text=String.Format("{0} channels    /    {1} local renders    /    {2} pending    /    {3} scheduled    /    {4} public    /    {5} alerts",
   data.Channels.Count,bundles.Count(b=>b.Error==null),jobs.Count(j=>!j.Committed),
   jobs.Count(j=>j.Committed&&j.Observed=="scheduled"&&j.Time()>DateTime.UtcNow),
   jobs.Count(j=>j.VerifiedPublic()),jobs.Count(j=>j.NeedsAttention())+bundles.Count(b=>b.Error!=null));
  try{
   var usage=Journal.Usage(MakerRoot(),DateTime.Today);
   if(usage==null)usageLabel.Text="No generation report for today. Configure daily Gemini limits in get_data/config.json.";
   else{
    double? cost=Pilot.Number(usage,"cost_usd"),done=Pilot.Number(usage,"completed");
    usageLabel.Text="Today · Gemini "+Util.Str(usage,"ai_calls")+" / "+Util.Str(usage,"daily_ai_calls")+
     " calls    ·    "+Util.Str(usage,"completed")+" rendered    ·    "+Util.Str(usage,"failed")+" failed attempts\n"+
     (cost.HasValue?"Estimated $"+cost.Value.ToString("0.######")+(done>0?"  /  $"+(cost/done).Value.ToString("0.######")+" per render incl. failed attempts":""):
     "Cost unknown · set estimated_usd_per_call in get_data/config.json")+
     (Pilot.Number(usage,"daily_budget_usd").HasValue?"   ·   daily cap $"+Util.Str(usage,"daily_budget_usd"):"");
   }
  }catch(Exception){usageLabel.Text="Cannot read today’s usage report. Check get_data/.maker/usage.json.";}
  channelStats.Children.Clear();
  foreach(var c in data.Channels){
   var subset=jobs.Where(j=>j.Owner==c.Id).ToArray();
   var next=subset.Where(j=>j.Mode==0&&j.Time()>DateTime.UtcNow&&(!j.Committed||j.Observed=="scheduled")).OrderBy(j=>j.Time()).FirstOrDefault();
   string last=subset.Select(j=>j.LastCheckedUtc).Where(s=>!String.IsNullOrEmpty(s)).OrderByDescending(s=>s).FirstOrDefault();
   var error=subset.FirstOrDefault(j=>j.NeedsAttention());
   StackPanel box;Card(channelStats,out box);
   var row=new DockPanel();box.Children.Add(row);
   DockPanel.SetDock(Btn(row,"Plan",()=>{planOwner=c.Id;Page("Planner");}),Dock.Right);
   Text(row,c.ToString(),16,"#FAFAFA",true);
   Text(box,c.Id+"    ·    "+(c.RequestAnalytics?"Analytics requested":"Studio entry only")+"    ·    Last check: "+(last??"—"),12);
   Text(box,"Public "+subset.Count(j=>j.VerifiedPublic())+"    /    Drafts "+bundles.Count(b=>b.Owner==c.Id&&b.Error==null&&!subset.Any(j=>j.SourceFile==b.Video))+
    "    /    Next: "+(next==null?"—":next.Plan()),13);
   if(error!=null)Text(box,error.Title+"  ·  "+(String.IsNullOrWhiteSpace(error.Note)?error.CheckNote:error.Note),13,"#FF8487");
  }
 }
 void DashboardView(){
  L("Heading").Text="Dashboard";
  var host=E<StackPanel>("DashboardPage");host.Children.Clear();
  StackPanel box;Card(host,out box);
  totals=Text(box,"",15,"#ECECF0",true);usageLabel=Text(box,"",13);
  var buttons=new WrapPanel();box.Children.Add(buttons);
  Btn(buttons,"Check visibility",()=>RefreshPublicationStatus());
  Btn(buttons,"Fetch due reports",()=>CollectAnalytics(true));
  Btn(buttons,"Export journal",ExportJournal);
  Btn(buttons,"Refresh",DashboardView);
  if(data.Channels.Count==0)Btn(buttons,"Connect channel",()=>Page("Accounts"),true);
  Text(host,"Channels",17,"#FAFAFA",true);
  channelStats=new StackPanel();host.Children.Add(channelStats);UpdateSummary();
  Text(host,"Performance · 24h / 72h",17,"#FAFAFA",true);
  Text(host,"API snapshots are taken after each milestone while Maker is open. Reports can lag and use Pacific calendar dates. Add exact readings and Stayed to watch from Studio. A dash means unavailable.",13);
  Text(host,Journal.Suggestion(data.Jobs),14,"#DCDCE4",true);
  var measured=data.Jobs.Where(j=>j.Metrics.Count!=0||j.VerifiedPublic()).OrderByDescending(j=>j.PublishedUtc).ToArray();
  foreach(int h in new[]{24,72}){
   var observations=measured.SelectMany(j=>j.Metrics.Where(m=>m.Hours==h)).ToArray();
   if(observations.Length>0)Text(host,h+"h   /   "+observations.Length+" videos   /   Views "+Total(observations.Select(m=>m.Views))+
    "   /   Gained "+Total(observations.Select(m=>m.Subscribers))+"   /   Lost "+Total(observations.Select(m=>m.Lost)),13);
  }
  foreach(var job in measured){
   StackPanel video;Card(host,out video);
   Text(video,job.Title,15,"#ECECF0",true);Text(video,NameOf(job)+"   ·   "+job.Video+"   ·   "+job.PublicationLabel(),13);
   if(job.AiCalls.HasValue)Text(video,job.AiCalls+" Gemini calls · "+(job.CostUsd.HasValue?"$"+job.CostUsd.Value.ToString("0.######")+" est.":"unpriced")+" · "+Measurement.Print(job.ElapsedSeconds)+" s generation",12);
   foreach(var m in job.Metrics.OrderBy(m=>m.Hours))Text(video,m.Summary(),13);
   if(!String.IsNullOrEmpty(job.MetricsError))Text(video,job.MetricsError,13,"#FFB6BE");
   var row=new WrapPanel();video.Children.Add(row);
   foreach(int hours in new[]{24,72}){
    var button=Btn(row,"Studio · "+hours+"h",()=>EnterMetric(job,hours));
    button.IsEnabled=!String.IsNullOrEmpty(job.PublishedUtc)&&Measurement.ParseUtc(job.PublishedUtc).AddHours(hours)<=DateTime.UtcNow;
   }
   Btn(row,"YouTube Studio ↗",()=>Open("https://studio.youtube.com/video/"+Util.Esc(job.Video)+"/analytics"));
  }
 }
 static string Total(IEnumerable<double?> values){return values.All(x=>x.HasValue)?Measurement.Print(values.Sum()):"—";}
 void ExportJournal(){
  var dialog=new SaveFileDialog{FileName="maker-journal-"+DateTime.Now.ToString("yyyyMMdd-HHmm")+".csv",Filter="CSV|*.csv",OverwritePrompt=true,
   Title="Export local journal including rights evidence and sources"};
  if(dialog.ShowDialog(Win)!=true)return;
  File.WriteAllLines(dialog.FileName,Journal.Export(data),new UTF8Encoding(true));
  Notice("Journal saved. Keep source and rights notes private.");
 }
}
}
