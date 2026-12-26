using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Input;

namespace Kadr {
// Edit just the API key, without importing the rest of .env into the process or vault.
internal sealed class ApiKeyFile {
 internal static readonly ApiKeyFile YouTube=new ApiKeyFile("YOUTUBE_API_V3","YouTube");
 internal static readonly ApiKeyFile OpenAI=new ApiKeyFile("OPENAI_API_KEY","OpenAI");
 readonly string Variable,label;
 readonly Regex Entry;
 static readonly UTF8Encoding Utf8=new UTF8Encoding(false,true);
 ApiKeyFile(string variable,string name){
  Variable=variable;label=name;
  Entry=new Regex(@"(?m)^\uFEFF?[ \t]*(?:export[ \t]+)?"+Variable+@"[ \t]*=(?<value>[^#\r\n]*)");
 }

 Match Find(string text){
  var entry=Entry.Match(text);
  if(entry.Success&&entry.NextMatch().Success)throw new FormatException("Keep only one "+Variable+" entry in .env.");
  return entry;
 }
 string Value(string input){
  string key=input.Trim();
  if(key.Length>=2&&(key[0]=='"'||key[0]=='\'')&&key[key.Length-1]==key[0])key=key.Substring(1,key.Length-2);
  if(key!=""&&(!Regex.IsMatch(key,@"\A[a-zA-Z0-9_.-]{20,512}\z")||
    (this==OpenAI?!key.StartsWith("sk-",StringComparison.Ordinal):key.StartsWith("sk-",StringComparison.Ordinal))))
   throw new FormatException("Check the "+label+" API key format.");
  return key;
 }
 static string ReadText(string path){
  // Keep the original BOM and line endings. Refuse to rewrite undecodable bytes.
  try{return File.Exists(path)?Utf8.GetString(File.ReadAllBytes(path)):"";}
  catch(DecoderFallbackException){throw new FormatException("Save .env as UTF-8 before editing API keys.");}
 }
 internal string Read(string path){
  return Value(Find(ReadText(path)).Groups["value"].Value);
 }
 internal void Write(string path,string input){
  string key="";
  if(input!=null){
   input=input.Trim();
   if(input.Contains("\n")||input.Contains("\r"))throw new FormatException("Paste only the "+label+" API key.");
   var pasted=Entry.Match(input);
   key=Value(pasted.Success?pasted.Groups["value"].Value:input);
   if(key=="")throw new FormatException("Paste a "+label+" API key.");
  }
  bool exists=File.Exists(path);
  string text=ReadText(path);
  var entry=Find(text);
  if(entry.Success){
   var value=entry.Groups["value"];
   string old=value.Value.Trim();
   int position=value.Index+value.Value.IndexOf(old,StringComparison.Ordinal);
   text=text.Remove(position,old.Length).Insert(position,key);
  }else{
   if(key=="")return;
   string newline=text.Contains("\n")&&!text.Contains("\r\n")?"\n":Environment.NewLine;
   if(text.Length>0&&!text.EndsWith("\n"))text+=newline;
   text+=Variable+"="+key+newline;
  }
  string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
  try{
   File.WriteAllText(temp,text,Utf8);
   if(exists)File.Replace(temp,path,null);else File.Move(temp,path);
  }finally{if(File.Exists(temp))File.Delete(temp);}
 }
}

public partial class MainUI {
 string makerEnv=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,".env");
 void InitYouTubeKey(){
  var box=E<PasswordBox>("YouTubeKey");
  On("GetYouTubeKey",()=>Open("https://console.cloud.google.com/apis/credentials"));
  box.PasswordChanged+=(s,e)=>{
   bool empty;
   using(var password=box.SecurePassword)empty=password.Length==0;
   Show("YouTubeKeyHint",empty);
   B("SaveYouTubeKey").IsEnabled=!empty;
   E<StackPanel>("YouTubeKeyActions").IsEnabled=empty;
  };
  box.KeyDown+=(s,e)=>{if(e.Key==Key.Enter){e.Handled=true;Try(()=>SaveYouTubeKey(box.Password));}};
  On("SaveYouTubeKey",()=>SaveYouTubeKey(box.Password));
  On("RemoveYouTubeKey",()=>{
   if(Ask("Remove the YouTube API key from .env? Connected channels will stay signed in."))SaveYouTubeKey(null);
  });
  On("CheckYouTubeKey",CheckYouTubeKey);
 }
 string LoadYouTubeKey(string message=null){
  string key="",error=null;
  try{key=ApiKeyFile.YouTube.Read(makerEnv);}
  catch(Exception e){error=Util.Friendly(e);}
  bool saved=key!="";
  Show("YouTubeKeyActions",saved);
  B("SaveYouTubeKey").Content=saved?"Replace key":"Save key";
  L("YouTubeKeyHint").Text=saved?"Paste a new key to replace the saved key":"Paste your YouTube API key";
  var status=L("YouTubeKeyStatus");
  status.Text=error??message??(saved?"Key loaded from .env":"No key saved in .env");
  status.Foreground=Ink(error!=null?"#FFB6BE":message!=null?"#74E1B0":"#A4A5B0");
  return key;
 }
 void SaveYouTubeKey(string input){
  ApiKeyFile.YouTube.Write(makerEnv,input);
  E<PasswordBox>("YouTubeKey").Clear();
  Show("Notice",false);
  LoadYouTubeKey(input==null?"Key removed from .env":"Key saved to .env");
 }
 async void CheckYouTubeKey(){
  string key=LoadYouTubeKey();
  if(key=="")return;
  var panel=E<StackPanel>("YouTubeKeyPanel");
  var status=L("YouTubeKeyStatus");
  panel.IsEnabled=false;status.Text="Checking with YouTube…";
  using(var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(15))){
   try{
    int count=await Task.Run(()=>Api.CheckYouTubeKey(wire,key,timeout.Token));
    status.Text="Key verified  ·  "+count+" public video categories";
    status.Foreground=Ink("#74E1B0");
   }catch(Exception e){
    status.Text=e is OperationCanceledException?"Check timed out. Try again.":Util.Friendly(e);
    status.Foreground=Ink("#FFB6BE");
   }
   finally{panel.IsEnabled=true;}
  }
 }
}
}
