using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using J=System.Collections.Generic.Dictionary<string,object>;

namespace Kadr {
public partial class Job {
 public List<Measurement> Metrics=new List<Measurement>();
 public long RetryMetrics;
 public string MetricsError;
}

// Analytics API totals cover reporting dates, not a trailing number of hours.
// Keep their source and measurement time distinct from a manual Studio reading.
public class Measurement {
 public int Hours;
 public string TakenUtc,Source;
 public double? Views,Engaged,Seconds,Percent,Subscribers,Lost,Stayed;
 public double? PerThousand(){return Engaged>0?Subscribers*1000/Engaged:null;}
 public static string Print(double? number){return number.HasValue?number.Value.ToString("0.##",CultureInfo.InvariantCulture):"—";}
 public static DateTime ParseUtc(string value){
  return DateTime.Parse(value,CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal);
 }
 public static int Due(Job j,DateTime now){
  if(!j.VerifiedPublic()||String.IsNullOrEmpty(j.PublishedUtc))return 0;
  double elapsed=(now-ParseUtc(j.PublishedUtc)).TotalHours;
  // Never label a 72h backfill as a 24h reading.
  int h=elapsed>=72?72:elapsed>=24?24:0;
  return h>0&&!j.Metrics.Any(m=>m.Hours==h)?h:0;
 }
 public static Measurement ParseReport(J response,int hours,DateTime taken){
  var names=Util.Items(response,"columnHeaders").Select(x=>Util.Str(x,"name")).ToArray();
  object raw;
  var rows=response.TryGetValue("rows",out raw)?raw as object[]:null;
  var row=rows!=null&&rows.Length==1?rows[0] as object[]:null;
  if(row==null||row.Length!=names.Length)throw new Exception("No report yet. Analytics can lag behind Studio.");
  var record=new J();for(int i=0;i<row.Length;i++)record[names[i]]=row[i];
  var m=new Measurement{Hours=hours,TakenUtc=Util.Utc(taken),Source="API",Views=Pilot.Number(record,"views"),
    Engaged=Pilot.Number(record,"engagedViews"),Seconds=Pilot.Number(record,"averageViewDuration"),
    Percent=Pilot.Number(record,"averageViewPercentage"),Subscribers=Pilot.Number(record,"subscribersGained"),
    Lost=Pilot.Number(record,"subscribersLost")};
  if(!m.Engaged.HasValue||!m.Views.HasValue)throw new Exception("Incomplete YouTube Analytics response.");
  return m;
 }
 public static double? Input(string value,bool whole=false,bool rate=false){
  if(String.IsNullOrWhiteSpace(value))return null;
  double n;
  if(!Double.TryParse(value.Trim().Replace(',','.'),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out n)
    ||Double.IsInfinity(n)||Double.IsNaN(n)||n<0||rate&&n>100||whole&&Math.Truncate(n)!=n)
   throw new Exception("Check the values. Use non-negative counts and a 0–100 stayed percentage.");
  return n;
 }
 public string Summary(){
  return Hours+"h · "+Source+"  "+ParseUtc(TakenUtc).ToLocalTime().ToString("dd MMM HH:mm")+
   "    Views "+Print(Views)+"  /  Engaged "+Print(Engaged)+"  /  Stayed % "+Print(Stayed)+
   "\nAvg seconds "+Print(Seconds)+"  /  Viewed % "+Print(Percent)+"  /  Subs +"+Print(Subscribers)+" −"+Print(Lost)+"  /  Gained per 1k "+Print(PerThousand());
 }
}
public partial class Api {
 internal Measurement Report(string id,string published,int hours){
  var now=DateTime.UtcNow;
  var zone=TimeZoneInfo.FindSystemTimeZoneById("Pacific Standard Time");
  Func<DateTime,string> date=utc=>TimeZoneInfo.ConvertTimeFromUtc(utc,zone).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
  var from=date(Measurement.ParseUtc(published));
  var to=date(now);
  var url="https://youtubeanalytics.googleapis.com/v2/reports?ids=channel%3D%3DMINE&startDate="+from+
    "&endDate="+to+"&filters="+Util.Esc("video=="+id)+
    "&metrics=views,engagedViews,averageViewDuration,averageViewPercentage,subscribersGained,subscribersLost";
  return Measurement.ParseReport(Request("GET",url).Result(),hours,now);
 }
}
public partial class MainUI {
 readonly CancellationTokenSource analyticsStop=new CancellationTokenSource();
 bool collecting;
 async void CollectAnalytics(bool manual){
  if(collecting||quitting||connecting||analyticsStop.IsCancellationRequested)return;
  collecting=true;
  int saved=0,failed=0;
  try{
   var now=DateTime.UtcNow;
   var queue=data.Jobs.Where(j=>j.Committed&&Measurement.Due(j,now)>0&&(manual||j.RetryMetrics<=now.Ticks))
    .OrderBy(x=>x.RetryMetrics).GroupBy(j=>j.Owner).ToArray();
   foreach(var group in queue){
    var channel=data.Channels.FirstOrDefault(x=>x.Id==group.Key);
    if(channel==null||!channel.RequestAnalytics)continue;
    var session=new Channel{Id=channel.Id,Access=channel.Access,Until=channel.Until,Client=channel.Client,
     Secret=channel.Secret,Refresh=channel.Refresh};
    string oldRefresh=channel.Refresh;
    bool identified=false;
    foreach(var job in group){
     if(analyticsStop.IsCancellationRequested||!data.Channels.Contains(channel))break;
     if(!data.Jobs.Contains(job)||job.Key==revise)continue;
     int hours=Measurement.Due(job,DateTime.UtcNow);if(hours==0)continue;
     using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(analyticsStop.Token)){
      timeout.CancelAfter(TimeSpan.FromSeconds(30));
      try{
       string video=job.Video,published=job.PublishedUtc;
       var metric=await Task.Run(()=>{
        var api=new Api(session,wire,timeout.Token,()=>{});
        if(!identified)api.Identity();
        return api.Report(video,published,hours);
       });
       identified=true;
       if(analyticsStop.IsCancellationRequested||!data.Channels.Contains(channel))break;
       if(!data.Jobs.Contains(job)||job.Video!=video||job.PublishedUtc!=published||Measurement.Due(job,DateTime.UtcNow)!=hours)continue;
       job.Metrics.Add(metric);job.MetricsError=null;job.RetryMetrics=0;saved++;
      }catch(Exception e){
       if(analyticsStop.IsCancellationRequested)return;
       failed++;
       job.MetricsError=timeout.IsCancellationRequested?"Report timed out.":Util.Friendly(e);
       job.RetryMetrics=DateTime.UtcNow.AddHours(3).Ticks;
       if(!identified){
        foreach(var next in group.Where(x=>x.RetryMetrics<=now.Ticks))next.RetryMetrics=job.RetryMetrics;
        break;
       }
      }finally{
       if(data.Channels.Contains(channel)&&channel.Refresh==oldRefresh){
        channel.Refresh=session.Refresh;
        if(session.Until>channel.Until){channel.Access=session.Access;channel.Until=session.Until;}
       }
      }
     }
    }
   }
   if(saved+failed>0){Save();if(page=="Dashboard")DashboardView();}
   if(manual)Notice(saved+failed==0?"No due reports. Enable Analytics at sign-in or add a Studio reading.":saved+" readings saved · "+failed+" unavailable. Missing reports retry later.",failed>0);
  }catch(Exception e){if(!analyticsStop.IsCancellationRequested)Notice(Util.Friendly(e),true);}
  finally{collecting=false;}
 }
 void EnterMetric(Job job,int hours){
  var old=job.Metrics.FirstOrDefault(x=>x.Hours==hours);
  var m=old??new Measurement{Hours=hours};
  var body=new StackPanel{Margin=new Thickness(18)};
  var dialog=new Window{Owner=Win,Title=hours+"h · YouTube Studio",WindowStartupLocation=WindowStartupLocation.CenterOwner,
   Width=510,Height=Math.Min(620,SystemParameters.WorkArea.Height),Background=Ink("#101010"),
   Content=new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto},Resources=Root.Resources};
  Text(body,job.Title,16,"#FAFAFA",true);
  Text(body,"Enter the "+hours+"h Studio values. Leave unavailable fields empty. This replaces that reading only.",13);
  var inputs=new List<TextBox>();
  Action<string,double?> field=(label,value)=>{
   var row=new DockPanel{Margin=new Thickness(0,4,0,4)};body.Children.Add(row);
   var edit=new TextBox{Width=120,Text=value.HasValue?Measurement.Print(value):""};
   inputs.Add(edit);DockPanel.SetDock(edit,Dock.Right);row.Children.Add(edit);Text(row,label).VerticalAlignment=VerticalAlignment.Center;
  };
  field("Views",m.Views);field("Engaged views",m.Engaged);field("Stayed to watch (%)",m.Stayed);
  field("Average percentage viewed",m.Percent);field("Average duration (seconds)",m.Seconds);
  field("Subscribers gained",m.Subscribers);field("Subscribers lost",m.Lost);
  var error=Text(body,"",13,"#FF8487");
  var button=new Button{Content="Save Studio reading",IsDefault=true,Margin=new Thickness(0,8,0,0)};
  body.Children.Add(button);
  button.Click+=(s,e)=>{
   try{
    if(!data.Jobs.Contains(job))throw new Exception("Reopen the current video in Dashboard.");
    var reading=new Measurement{Hours=hours,Source="Studio",TakenUtc=Util.Utc(DateTime.UtcNow),
     Views=Measurement.Input(inputs[0].Text,true),Engaged=Measurement.Input(inputs[1].Text,true),
     Stayed=Measurement.Input(inputs[2].Text,false,true),Percent=Measurement.Input(inputs[3].Text),
     Seconds=Measurement.Input(inputs[4].Text),Subscribers=Measurement.Input(inputs[5].Text,true),Lost=Measurement.Input(inputs[6].Text,true)};
    if(inputs.All(t=>String.IsNullOrWhiteSpace(t.Text)))throw new Exception("Enter at least one metric.");
    job.Metrics.RemoveAll(x=>x.Hours==hours);job.Metrics.Add(reading);job.MetricsError=null;Save();dialog.Close();
   }catch(Exception ex){error.Text=Util.Friendly(ex);}
  };
  dialog.ShowDialog();DashboardView();
 }
}
}
