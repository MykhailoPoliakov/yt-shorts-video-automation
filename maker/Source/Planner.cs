using System;
using System.IO;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Kadr {
public class Recipe {
 public string Topic="",Style="classic",Format="ranked";
 public int Workers=1;
 public bool Normalize,Dynamic,Narrate,Subtitles,Mute,Smart;
 public static readonly Choice[] Formats={new Choice("ranked","Ranked · 5 clips"),new Choice("quick","Quick · 3 clips"),new Choice("story","Story · 3 scenes"),
  new Choice("memes","Long memes · 10–11 min")};
 public string Arguments(){
  if(!Formats.Any(x=>x.Id==Format)||Workers<1||Workers>4)throw new Exception("Choose a format and 1–4 workers.");
  return " --format "+Format+" --workers "+Workers+(Normalize?" --normalize":"")+(Dynamic?" --dynamic":"")+
   (Narrate?" --narrate":"")+(Subtitles?" --subtitles":"")+(Mute?" --mute-source":"")+(Smart&&Format!="story"?" --smart-order":"");
 }
}
public class PlanSlot {
 public string Id=Guid.NewGuid().ToString("N"),Owner,Day,Clock,Zone,Topic;
 public DateTime Date(){return DateTime.ParseExact(Day,"yyyy-MM-dd",CultureInfo.InvariantCulture);}
 public DateTime Utc(){return Util.ToUtc(Date(),Clock,TimeZoneInfo.FindSystemTimeZoneById(Zone));}
 public static readonly string[] Presets={"Roblox Obby","Roblox Brookhaven","Roblox Racing","Roblox Adopt Me",
  "Roblox Physics","Roblox BedWars","Roblox Dress to Impress","Roblox Blox Fruits","Roblox Tycoon","Roblox Co-op Challenges"};
 static readonly string[][] Ideas={
  new[]{"last second saves","impossible jumps","shortcut mistakes"},new[]{"secret rooms","unexpected rescues","roleplay plot twists"},
  new[]{"shortcut races","photo finishes","drift recoveries"},new[]{"budget rooms","pet makeovers","tiny house builds"},
  new[]{"gravity experiments","launch pad myths","vehicle collisions"},new[]{"bridge saves","defense mistakes","last bed clutch"},
  new[]{"one color outfits","last second makeovers","budget outfits"},new[]{"beginner mistakes","skill combos","speed trials"},
  new[]{"first upgrades","budget builds","factory speedruns"},new[]{"team rescues","two player puzzles","shared obstacle races"}
 };
 public static List<PlanSlot> Propose(Data d,IList<Channel> channels,DateTime first,bool pilot){
  var result=new List<PlanSlot>();
  for(int i=0;i<channels.Count;i++){
   var c=channels[i];var zone=TimeZoneInfo.FindSystemTimeZoneById(c.PreferredZone??TimeZoneInfo.Local.Id);
   var topic=(c.Recipe??new Recipe()).Topic;
   if(String.IsNullOrWhiteSpace(topic))topic=Presets[Math.Max(0,d.Channels.IndexOf(c))%Presets.Length];
   var ideas=Array.IndexOf(Presets,topic);
   var angles=ideas<0?new[]{"unexpected wins","close calls","surprising mistakes"}:Ideas[ideas];
   for(int day=0;day<(pilot?9:7);day++){
    if(pilot&&day%3!=(i<3?0:i<5?1:2))continue;
    int turn=pilot?day/3:day;
    string angle=angles[turn%3];
    if(turn>=3)angle+=new[]{""," challenge"," explained"}[turn/3];
    var s=new PlanSlot{Owner=c.Id,Day=first.AddDays(day).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture),
      Clock=c.PreferredTime??"21:00",Zone=zone.Id,Topic=topic+" "+angle};
    var utc=s.Utc();
    if(utc<=DateTime.UtcNow||Pilot.Occupied(d,c.Id,utc)||d.Slots.Any(x=>x.Owner==c.Id&&x.Day==s.Day))continue;
    result.Add(s);
   }
  }
  return result.OrderBy(x=>x.Utc()).ToList();
 }
}
public partial class MainUI {
 PlanSlot activeSlot;
 string planOwner="";
 DateTime? planStart;
 bool fillingDestinations;
 string Destination(){var choice=C("MakerChannel").SelectedItem as Choice;return choice==null?"":choice.Id;}
 void FillDestinations(){
  string previous=Destination();
  fillingDestinations=true;
  try{
   C("MakerChannel").ItemsSource=new[]{new Choice("","Unassigned draft")}.Concat(data.Channels.Select(c=>new Choice(c.Id,c.ToString()))).ToArray();
   C("MakerChannel").SelectedValue=data.Channels.Any(c=>c.Id==previous)?previous:"";
  }finally{fillingDestinations=false;}
  Show("MakerAll",data.Channels.Count>0);
  if(previous!=Destination())LoadRecipe();
 }
 void SetSlot(PlanSlot slot){
  activeSlot=slot;Show("SlotHint",slot!=null);
  L("SlotLabel").Text=slot==null?"":"Draft   "+slot.Day+"  "+slot.Clock+"   /   "+slot.Zone;
  if(slot!=null){T("MakerTopic").Text=slot.Topic;T("MakerCount").Text="1";}
 }
 Recipe ReadRecipe(){
  return new Recipe{Topic=T("MakerTopic").Text.Trim(),Format=(string)C("MakerFormat").SelectedValue,
   Style=(string)E<ListBox>("MakerTextStyle").SelectedValue,Workers=C("MakerWorkers").SelectedIndex+1,
   Normalize=Checked("OptNormalize"),Dynamic=Checked("OptDynamic"),Narrate=Checked("OptNarrate"),
   Subtitles=Checked("OptSubtitles"),Mute=Checked("OptMute"),Smart=Checked("OptSmart")};
 }
 void LoadRecipe(){
  SetSlot(null);SetInput(null);
  var c=data.Channels.FirstOrDefault(x=>x.Id==Destination());
  var r=(c==null?null:c.Recipe)??new Recipe();
  T("MakerTopic").Text=r.Topic??"";E<ListBox>("MakerTextStyle").SelectedValue=r.Style;
  C("MakerFormat").SelectedValue=r.Format;C("MakerWorkers").SelectedIndex=r.Workers-1;
  E<CheckBox>("OptNormalize").IsChecked=r.Normalize;E<CheckBox>("OptDynamic").IsChecked=r.Dynamic;
  E<CheckBox>("OptNarrate").IsChecked=r.Narrate;E<CheckBox>("OptSubtitles").IsChecked=r.Subtitles;
  E<CheckBox>("OptMute").IsChecked=r.Mute;E<CheckBox>("OptSmart").IsChecked=r.Smart&&r.Format!="story";
 }
 void SaveRecipe(){
  var ch=data.Channels.FirstOrDefault(c=>c.Id==Destination());
  if(ch==null)throw new Exception("Select a connected channel to save its generation profile.");
  var recipe=ReadRecipe();recipe.Arguments();
  ch.Recipe=recipe;Save();Notice("Saved the generation profile for "+ch.Alias+".");
 }
 void ThemeEditor(StackPanel box,Channel ch){
  var recipe=ch.Recipe??new Recipe();
  Text(box,"Theme and format of this channel's videos",12,"#8C8D98").Margin=new Thickness(0,8,0,4);
  var row=new DockPanel();box.Children.Add(row);
  var save=new Button{Content="Save theme",Margin=new Thickness(8,0,0,0)};DockPanel.SetDock(save,Dock.Right);row.Children.Add(save);
  var format=new ComboBox{ItemsSource=Recipe.Formats,SelectedValuePath="Id",SelectedValue=recipe.Format,Width=170,Margin=new Thickness(8,0,0,0)};
  DockPanel.SetDock(format,Dock.Right);row.Children.Add(format);
  var theme=new TextBox{Text=recipe.Topic,MaxLength=150,ToolTip="What this channel is about, e.g. Roblox obby"};
  row.Children.Add(theme);
  Action keep=()=>{
   if(ch.Recipe==null)ch.Recipe=new Recipe();
   ch.Recipe.Topic=theme.Text.Trim();ch.Recipe.Format=(string)format.SelectedValue;Save();
   if(Destination()==ch.Id&&activeSlot==null){T("MakerTopic").Text=ch.Recipe.Topic;C("MakerFormat").SelectedValue=ch.Recipe.Format;}
   Notice("Saved the theme for "+ch.Name+".");
  };
  save.Click+=(s,e)=>Try(keep);
  theme.KeyDown+=(s,e)=>{if(e.Key==System.Windows.Input.Key.Enter){e.Handled=true;Try(keep);}};
 }
 void CreateFor(Channel c,PlanSlot slot=null){
  if(revise!=null||media!=null)throw new Exception("Finish rescheduling or processing first.");
  C("MakerChannel").SelectedValue=c.Id;LoadRecipe();SetSlot(slot);
  Stage(false);Page("New");
 }
 void PlannerView(){
  L("Heading").Text="Content planner";
  var host=E<StackPanel>("PlannerPage");host.Children.Clear();
  Text(host,"Drafts only. Times use the channel’s time zone. Creating a plan does not generate or publish videos.");
  if(!data.Channels.Any()){Btn(host,"Connect channel",OpenChannelLogin,true);return;}
  if(!data.Channels.Any(c=>c.Id==planOwner))planOwner="";
  var row=new WrapPanel{Margin=new Thickness(0,8,0,14)};host.Children.Add(row);
  var pick=new ComboBox{Width=240,SelectedValuePath="Id",ItemsSource=new[]{new Choice("","All channels")}.Concat(data.Channels.Select(c=>new Choice(c.Id,c.ToString()))).ToArray(),SelectedValue=planOwner,Margin=new Thickness(0,6,8,0)};
  row.Children.Add(pick);
  pick.SelectionChanged+=(s,e)=>{var selected=pick.SelectedItem as Choice;if(selected!=null){planOwner=selected.Id;PlannerView();}};
  var day=new DatePicker{SelectedDate=planStart??DateTime.Today.AddDays(1),Width=145,Margin=new Thickness(0,6,8,0),VerticalAlignment=VerticalAlignment.Center};
  day.SelectedDateChanged+=(s,e)=>planStart=day.SelectedDate;row.Children.Add(day);
  var channels=data.Channels.Where(c=>planOwner==""||planOwner==c.Id).ToList();
  Action<bool> propose=pilot=>{
   if(!day.SelectedDate.HasValue||day.SelectedDate<DateTime.Today)throw new Exception("Choose a start date today or later.");
   var chosen=pilot?channels.Take(10).ToList():channels;
   var slots=PlanSlot.Propose(data,chosen,day.SelectedDate.Value,pilot);
   data.Slots.AddRange(slots);Save();PlannerView();
   Notice(slots.Count+" draft slots added. Existing dates, conflicts and past times skipped.");
  };
  Btn(row,"Plan 7 days",()=>propose(false));Btn(row,"Pilot 3 + 2 + 5",()=>propose(true)).ToolTip="First 10 channels, 3 releases each across 9 days";
  if(planOwner!="")ProfileEditor(host,channels.Single());
  else Text(host,"Choose a channel to set its topic and publication time. Pilot uses the first 10 channels in the list; 3 releases per channel.",13);
  var bundles=ReadAllBundles(MakerRoot()).Where(x=>x.Error==null&&!String.IsNullOrEmpty(x.PlanId)).ToLookup(x=>x.PlanId);
  var slotsList=data.Slots.Where(x=>planOwner==""||x.Owner==planOwner).OrderBy(x=>x.Utc()).ToList();
  Text(host,slotsList.Count+" planned releases",17,"#FAFAFA",true);
  foreach(var slot in slotsList){
   var c=channels.FirstOrDefault(x=>x.Id==slot.Owner);if(c==null)continue;
   StackPanel box;Card(host,out box);
   Text(box,slot.Day+"  "+slot.Clock+"  "+slot.Zone+"  ·  "+c.Alias,14,"#DCDCE4",true);
   var bundle=bundles[slot.Id].FirstOrDefault();var job=data.Jobs.FirstOrDefault(x=>x.PlanId==slot.Id);
   if(job!=null){Text(box,job.Title+"   /   "+job.PublicationLabel());continue;}
   if(bundle!=null){Text(box,bundle.Title);Btn(box,"Review",()=>{if(media!=null||revise!=null)throw new Exception("Finish the current operation first.");ImportGenerated(MakerRoot(),bundle.Video);Page("New");});continue;}
   var edit=new TextBox{Text=slot.Topic,MaxLength=180};box.Children.Add(edit);
   var actions=new WrapPanel();box.Children.Add(actions);
   Action keep=()=>{if(String.IsNullOrWhiteSpace(edit.Text))throw new Exception("Enter a topic.");slot.Topic=edit.Text.Trim();Save();};
   Btn(actions,"Prepare",()=>{keep();CreateFor(c,slot);},true);
   Btn(actions,"Save topic",()=>{keep();Notice("Draft updated.");});
   Btn(actions,"Remove draft",()=>{
    if(makerProcess!=null)throw new Exception("Wait for generation to finish.");
    data.Slots.Remove(slot);if(activeSlot==slot)SetSlot(null);Save();PlannerView();
   });
  }
 }
 void ProfileEditor(StackPanel host,Channel c){
  StackPanel box;Card(host,out box);Text(box,"Channel defaults   /   "+c.Id,15,"#ECECF0",true);
  var row=new WrapPanel();box.Children.Add(row);
  var preset=new ComboBox{ItemsSource=PlanSlot.Presets,Width=238,Margin=new Thickness(0,0,8,4)};
  var topic=new TextBox{Text=(c.Recipe??new Recipe()).Topic,Width=270,MaxLength=150,ToolTip="Topic or niche"};
  preset.SelectionChanged+=(s,e)=>topic.Text=(string)preset.SelectedItem;
  row.Children.Add(preset);row.Children.Add(topic);
  var clock=new TextBox{Text=c.PreferredTime??"21:00",Width=80,Margin=new Thickness(8,0,0,4)};
  row.Children.Add(clock);
  var zone=new ComboBox{ItemsSource=C("Zone").ItemsSource,SelectedValuePath="Id",SelectedValue=c.PreferredZone??TimeZoneInfo.Local.Id};
  box.Children.Add(zone);
  Btn(box,"Save defaults",()=>{
   string z=(string)zone.SelectedValue;
   Util.ToUtc(planStart??DateTime.Today.AddDays(1),clock.Text,TimeZoneInfo.FindSystemTimeZoneById(z));
   if(c.Recipe==null)c.Recipe=new Recipe();
   c.Recipe.Topic=topic.Text.Trim();c.PreferredZone=z;c.PreferredTime=clock.Text.Trim();
   Save();if(Destination()==c.Id&&activeSlot==null)T("MakerTopic").Text=c.Recipe.Topic;
   Notice("Defaults saved for future drafts. Existing slots are unchanged.");
  });
 }
}
}
