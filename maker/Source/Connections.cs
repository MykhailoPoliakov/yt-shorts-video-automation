using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using J=System.Collections.Generic.Dictionary<string,object>;

namespace Kadr {
public partial class Data { public string GoogleClient,GoogleSecret; }

// Free requests that show whether a service accepts a saved credential.
public partial class Api {
 static void Reachable(Resp response,string service){
  if(response.Code==0)throw new Exception("Could not reach "+service+". Check your connection.");
 }
 internal static string CheckOpenAI(IWire wire,string key,CancellationToken cancel){
  var response=wire.Send("GET","https://api.openai.com/v1/models/gpt-6.3-astra",key,null,null,0,null,cancel);
  Reachable(response,"OpenAI");
  if(response.Code==401)throw new Exception("OpenAI rejected the key.");
  if(response.Code==403||response.Code==404)throw new Exception("This key has no access to GPT-6.3 Astra.");
  if(response.Code!=200)throw new Exception("OpenAI returned HTTP "+response.Code+". Try again later.");
  return "key accepted (balance is not checked)";
 }
 internal static string CheckTranslation(IWire wire,string key,CancellationToken cancel){
  var response=wire.Send("GET","https://translation.googleapis.com/language/translate/v2/languages",null,null,null,0,new J{{"X-Goog-Api-Key",key}},cancel);
  Reachable(response,"Google");
  if(response.Code!=200)throw new Exception("Check the key and that Cloud Translation API is enabled. HTTP "+response.Code);
  return "key accepted";
 }
 internal static string CheckClient(IWire wire,string client,string secret,CancellationToken cancel){
  // A made-up code grants nothing; Google's error still shows whether it knows the client.
  var body=Encoding.UTF8.GetBytes("client_id="+Util.Esc(client)+"&client_secret="+Util.Esc(secret)+
   "&grant_type=authorization_code&code=maker-check&redirect_uri="+Util.Esc("http://127.0.0.1"));
  var response=wire.Send("POST",Auth.TokenUrl,null,"application/x-www-form-urlencoded",body,body.Length,null,cancel);
  Reachable(response,"Google");
  string error="";try{error=Util.Str(Util.Parse(response.Body),"error");}catch{}
  if(error=="invalid_grant")return "Google recognises this client";
  if(error=="invalid_client")throw new Exception("Google rejected the client. Download the JSON again.");
  throw new Exception("Google returned HTTP "+response.Code+". Try again later.");
 }
}

internal sealed class Check { public string Key,Detail; public bool? Ok; }

public partial class MainUI {
 readonly Dictionary<string,Check> checks=new Dictionary<string,Check>();
 bool clientFromEnv;string clientEnvError;

 // A one-line GOOGLE_OAUTH_CLIENT_JSON in .env takes precedence over a JSON added in Settings.
 void LoadEnvClient(){
  clientFromEnv=false;clientEnvError=null;
  try{
   if(!File.Exists(makerEnv))return;
   // The shorter CLIENT_JSON name is still read.
   var entry=Regex.Match(File.ReadAllText(makerEnv,Encoding.UTF8),@"(?m)^\uFEFF?[ \t]*(?:export[ \t]+)?(?:GOOGLE_OAUTH_)?CLIENT_JSON[ \t]*=(?<value>[^\r\n]*)");
   string value=entry.Groups["value"].Value.Trim().Trim('\'');
   if(value=="")return;
   var app=Auth.Client(value);
   clientFromEnv=true;
   if(app.Client!=data.GoogleClient||app.Secret!=data.GoogleSecret){data.GoogleClient=app.Client;data.GoogleSecret=app.Secret;Save();}
  }catch(Exception){clientEnvError="GOOGLE_OAUTH_CLIENT_JSON in .env must be the whole Desktop client JSON on one line.";}
 }

 void InitConnections(){
  LoadEnvClient();
  // Earlier versions kept the client only on each connected channel.
  var used=data.Channels.FirstOrDefault(c=>!String.IsNullOrEmpty(c.Client)&&!String.IsNullOrEmpty(c.Secret));
  if(String.IsNullOrEmpty(data.GoogleClient)&&used!=null){data.GoogleClient=used.Client;data.GoogleSecret=used.Secret;}
  On("CheckAll",()=>CheckConnections(true));
  On("AddChannel",OpenChannelLogin);
  var manual=E<CheckBox>("Manual");
  RoutedEventHandler change=(s,e)=>Show("ProfileRow",manual.IsChecked==true);
  manual.Checked+=change;manual.Unchecked+=change;
  instagramTool=InstagramCommand;
  On("InstagramSignIn",SignInInstagram);
  On("MemeAccounts",()=>Open(Path.Combine(MakerRoot(),"downloaders","instagram","accounts.txt")));
  RenderConnections();
 }
 // Runs the Instagram downloader's --login or --status; tests replace it.
 Func<string,string> instagramTool;
 bool instagramSigningIn;
 string InstagramCommand(string action){
  string root=MakerRoot(),python=Path.Combine(root,".venv","Scripts","python.exe");
  if(!File.Exists(python))throw new Exception("Python environment not found. Follow the setup instructions in the README.");
  var info=new ProcessStartInfo(python,"-X utf8 "+QuoteArg(Path.Combine(root,"downloaders","instagram","instagram_finder.py"))+" --"+action){
   WorkingDirectory=root,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,
   StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
  using(var process=Process.Start(info)){
   var errors=process.StandardError.ReadToEndAsync();
   string output=process.StandardOutput.ReadToEnd();
   process.WaitForExit();
   if(process.ExitCode!=0){
    string message=(errors.Result.Trim()+"\n"+output.Trim()).Trim().Split('\n').Last().Trim();
    throw new Exception(message.StartsWith("Error: ")?message.Substring(7):message);
   }
   return output;
  }
 }
 async void SignInInstagram(){
  if(instagramSigningIn)return;
  if(makerProcess!=null){Notice("Wait for generation to finish.",true);return;}
  instagramSigningIn=true;B("InstagramSignIn").IsEnabled=false;
  Notice("Sign in to Instagram in the browser window that opens. It closes by itself.");
  try{await Task.Run(()=>instagramTool("login"));Notice("Instagram connected.");}
  catch(Exception e){Notice(Util.Friendly(e),true);}
  finally{instagramSigningIn=false;B("InstagramSignIn").IsEnabled=true;CheckInstagram(true);}
 }
 void CheckInstagram(bool again){
  // Generation and sign-in use the same browser profile, so don't open it twice.
  if(makerProcess!=null||instagramSigningIn)return;
  Verify("instagram","profile",ct=>{instagramTool("status");return "signed in";},again);
 }
 void OpenSettings(){Page("Setup");CheckConnections(false);}
 void SelectJson(string path){
  if(!path.EndsWith(".json",StringComparison.OrdinalIgnoreCase))throw new Exception("Select a JSON file.");
  LoadEnvClient();
  if(clientFromEnv)throw new Exception("Maker is using the OAuth client from .env. Change or remove that line first.");
  var app=Auth.Read(path);
  data.GoogleClient=app.Client;data.GoogleSecret=app.Secret;Save();
  Show("Notice",false);RenderConnections();CheckClient(true);
 }
 void ShowStatus(TextBlock block,string id,string key,string ok="Connected",string missing="Not set"){
  Check check;string text,color="#8C8D98";
  if(String.IsNullOrEmpty(key))text=missing;
  else if(!checks.TryGetValue(id,out check)||check.Key!=key)text="Saved, not checked yet";
  else if(check.Ok==null){text="Checking…";color="#E8C877";}
  else if(check.Ok==true){text=ok+"  ·  "+check.Detail;color="#74E1B0";}
  else{text="Not connected  ·  "+check.Detail;color="#FFB6BE";}
  block.Text="●  "+text;block.Foreground=Ink(color);
 }
 void ShowAIStatus(){ShowStatus(L("AIStatus"),"openai",astraKey,"Connected","Not set  ·  needed to make Shorts");}
 void RenderConnections(){
  ShowAIStatus();
  LoadYouTubeKey();
  ShowStatus(L("GoogleStatus"),"google",data.GoogleClient+data.GoogleSecret,"Ready","Not set  ·  needed to upload videos");
  if(clientEnvError!=null){L("GoogleStatus").Text="●  "+clientEnvError;L("GoogleStatus").Foreground=Ink("#FFB6BE");}
  L("JsonName").Text=clientFromEnv?"Using the OAuth client from .env":String.IsNullOrEmpty(data.GoogleClient)?"Drop JSON here":
   "Saved client "+data.GoogleClient.Substring(0,Math.Min(12,data.GoogleClient.Length))+"…  ·  select another to replace";
  ShowStatus(L("KeyStatus"),"translate",data.TranslationKey,"Connected","Not set  ·  optional, only for translations");
  ShowStatus(L("InstagramStatus"),"instagram","profile");
  if(!checks.ContainsKey("instagram"))L("InstagramStatus").Text="●  Not checked yet";
  var host=E<StackPanel>("SignIns");host.Children.Clear();
  foreach(var ch in data.Channels){
   Text(host,ch+"  ·  "+ch.Id,14,"#FAFAFA",true);
   var status=Text(host,"",13);status.Margin=new Thickness(0,0,0,10);
   ShowStatus(status,"channel:"+ch.Id,ch.Refresh,"Connected","Sign-in needed");
  }
  if(data.Channels.Count==0)Text(host,"●  No channel signed in yet",13,"#8C8D98");
 }
 async void Verify(string id,string key,Func<CancellationToken,string> test,bool again){
  Check previous;
  if(String.IsNullOrEmpty(key)||(!again&&checks.TryGetValue(id,out previous)&&previous.Key==key&&previous.Ok!=false))return;
  var check=checks[id]=new Check{Key=key};
  RenderConnections();
  using(var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(20))){
   try{check.Detail=await Task.Run(()=>test(timeout.Token));check.Ok=true;}
   catch(Exception e){check.Detail=e is OperationCanceledException?"Check timed out. Try again.":Util.Friendly(e);check.Ok=false;}
  }
  RenderConnections();
 }
 void CheckOpenAI(bool again){
  string key=astraKey;
  Verify("openai",key,ct=>Api.CheckOpenAI(wire,key,ct),again);
 }
 void CheckYouTube(bool again){
  string key=LoadYouTubeKey();
  Verify("youtube",key,ct=>{
   if(key.EndsWith(".apps.googleusercontent.com"))throw new Exception("This is an OAuth client ID, not an API key.");
   return "Key verified  ·  "+Api.CheckYouTubeKey(wire,key,ct)+" public video categories";
  },again);
 }
 void CheckClient(bool again){
  string client=data.GoogleClient,secret=data.GoogleSecret;
  Verify("google",client+secret,ct=>Api.CheckClient(wire,client,secret,ct),again);
 }
 void CheckTranslationKey(bool again){
  string key=data.TranslationKey;
  Verify("translate",key,ct=>Api.CheckTranslation(wire,key,ct),again);
 }
 void CheckChannel(Channel ch,bool again){
  var copy=new Channel{Client=ch.Client,Secret=ch.Secret,Refresh=ch.Refresh};
  Verify("channel:"+ch.Id,ch.Refresh,ct=>{
   Auth.Token(copy,wire,ct);
   if(copy.Refresh!=ch.Refresh)Win.Dispatcher.BeginInvoke(new Action(()=>{
    ch.Refresh=copy.Refresh;checks["channel:"+ch.Id].Key=copy.Refresh;Save();RenderConnections();
   }));
   return "sign-in is valid";
  },again);
 }
 void CheckConnections(bool again){
  UpdateKey();LoadEnvClient();
  CheckOpenAI(again);CheckYouTube(again);CheckClient(again);CheckTranslationKey(again);CheckInstagram(again);
  foreach(var ch in data.Channels.ToArray())CheckChannel(ch,again);
  RenderConnections();
 }
}
}
