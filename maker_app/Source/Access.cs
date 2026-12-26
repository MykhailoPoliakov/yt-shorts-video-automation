using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Web;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using System.Text.RegularExpressions;
using J=System.Collections.Generic.Dictionary<string,object>;
namespace Kadr {
public static class Auth {
 public const string TokenUrl="https://oauth2.googleapis.com/token",Scope="https://www.googleapis.com/auth/youtube.force-ssl";
 public const string AnalyticsScope="https://www.googleapis.com/auth/yt-analytics.readonly";
 public static Channel Read(string path){
  if(!File.Exists(path)||new FileInfo(path).Length>262144)throw new Exception("Select the downloaded Google OAuth client JSON.");
  return Client(File.ReadAllText(path));
 }
 public static Channel Client(string json){
  J j;try{j=Util.Obj(Util.Parse(json),"installed");}catch{j=null;}
  var c=new Channel{Alias="",Client=Util.Str(j,"client_id"),Secret=Util.Str(j,"client_secret")};
  if(!Regex.IsMatch(c.Client,@"^[a-zA-Z0-9._-]+\.apps\.googleusercontent\.com$")||String.IsNullOrWhiteSpace(c.Secret))
   throw new Exception("Uploads require a desktop OAuth client JSON. A YouTube API key only reads public data.");
  return c;
 }
 public static string AuthUrl(Channel c,string redirect,string state,string verifier){
  var scopes=c.RequestAnalytics?Scope+" "+AnalyticsScope:Scope;
  return "https://accounts.google.com/o/oauth2/v2/auth?response_type=code&access_type=offline&prompt=consent%20select_account&client_id="+Util.Esc(c.Client)+"&redirect_uri="+Util.Esc(redirect)+"&scope="+Util.Esc(scopes)+"&state="+state+"&code_challenge="+Util.Challenge(verifier)+"&code_challenge_method=S256";
 }
 public static string ReadCallback(TcpListener server,string state,CancellationToken cancel){
  var until=DateTime.UtcNow.AddMinutes(6);
  while(DateTime.UtcNow<until){
   cancel.ThrowIfCancellationRequested();
   if(!server.Pending()){cancel.WaitHandle.WaitOne(120);continue;}
   using(var client=server.AcceptTcpClient()){
    client.ReceiveTimeout=2500;client.SendTimeout=2500;
    using(var stream=client.GetStream()){
     string line="";try{
      var sb=new StringBuilder();int ch;
      while(sb.Length<8192 && (ch=stream.ReadByte())>=0 && ch!=10)sb.Append((char)ch);
      line=sb.ToString().Trim();
      int end=0;
      for(int i=0;i<16384 && end<2;i++){int b=stream.ReadByte();if(b==-1)break;if(b==10)end++;else if(b!=13)end=0;}
     }catch(IOException){continue;}
     string[] a=line.Split(' ');if(a.Length!=3||a[0]!="GET"||!a[1].StartsWith("/?"))continue;
     var q=HttpUtility.ParseQueryString(a[1].Substring(2));
     if(q["state"]!=state)continue;
     bool ok=!String.IsNullOrEmpty(q["code"])&&q["error"]==null;
     string body="<!doctype html><meta charset=utf-8><title>Maker</title><body style='background:#080808;color:#eeeeee;font:20px monospace;padding:10vw'>"+(ok?"Google responded. Return to Maker to finish signing in.":"Permission was not granted. Return to Maker.")+"</body>";
     var bytes=Encoding.UTF8.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nConnection: close\r\nContent-Length: "+Encoding.UTF8.GetByteCount(body)+"\r\n\r\n"+body);
     try{stream.Write(bytes,0,bytes.Length);}catch(IOException){}
     if(!ok)throw new Exception("Sign-in was cancelled or Google did not grant permission.");
     return q["code"];
    }
   }
  }
  throw new Exception("Sign-in timed out. Connect the channel again.");
 }
 public static void Login(Channel c,IWire wire,CancellationToken cancel,Action<string> manual=null){
  var server=new TcpListener(IPAddress.Loopback,0);server.Start();
  string verifier=Util.RandomCode(),state=Util.RandomCode();
  try{
   string redirect="http://127.0.0.1:"+((IPEndPoint)server.LocalEndpoint).Port+"/";
   if(manual!=null)manual(AuthUrl(c,redirect,state,verifier));else Process.Start(new ProcessStartInfo(AuthUrl(c,redirect,state,verifier)){UseShellExecute=true});
   string code=ReadCallback(server,state,cancel);
   Token(c,wire,cancel,"grant_type=authorization_code&code="+Util.Esc(code)+"&redirect_uri="+Util.Esc(redirect)+"&code_verifier="+verifier);
   if(String.IsNullOrEmpty(c.Refresh))throw new Exception("Google did not grant offline access. Sign in again and approve access.");
  }finally{server.Stop();}
 }
 public static void Token(Channel c,IWire wire,CancellationToken cancel,string args=null){
  var b=Encoding.UTF8.GetBytes("client_id="+Util.Esc(c.Client)+"&client_secret="+Util.Esc(c.Secret)+"&"+(args??("grant_type=refresh_token&refresh_token="+Util.Esc(c.Refresh))));
  var token=wire.Send("POST",TokenUrl,null,"application/x-www-form-urlencoded",b,b.Length,null,cancel).Result();
  string access=Util.Str(token,"access_token");if(access=="")throw new Exception("Google did not return an access token.");
  int ttl;if(!Int32.TryParse(Util.Str(token,"expires_in"),out ttl))ttl=3600;
  c.Access=access;c.Until=DateTime.UtcNow.AddSeconds(ttl-90);
  if(!String.IsNullOrEmpty(Util.Str(token,"refresh_token")))c.Refresh=Util.Str(token,"refresh_token");
 }
}
public partial class Api {
 public const string Root="https://www.googleapis.com/youtube/v3/",Upload="https://www.googleapis.com/upload/youtube/v3/";
 readonly Channel c;readonly IWire wire; readonly CancellationToken cancel;readonly Action save;
 public Api(Channel ch,IWire w,CancellationToken ct,Action persist){c=ch;wire=w;cancel=ct;save=persist;}
 public static bool Trusted(string url){
  Uri u;return Uri.TryCreate(url,UriKind.Absolute,out u)&&u.Scheme=="https"&&u.IsDefaultPort&&u.UserInfo==""&&(u.Host=="www.googleapis.com"||u.Host=="youtube.googleapis.com"||u.Host=="upload.youtube.com"||u.Host=="www.youtube.com"||u.Host=="youtubei.googleapis.com"||u.Host=="upload.youtube.googleapis.com");
 }
 void Renew(){string old=c.Refresh;Auth.Token(c,wire,cancel);if(old!=c.Refresh)save();}
 public void Delay(int ms){if(cancel.WaitHandle.WaitOne(ms))throw new OperationCanceledException();}
 public Resp Request(string method,string url,byte[] b=null,string type=null,J headers=null,int n=-1,bool retry=true){
  Uri endpoint;
  bool analytics=method=="GET"&&Uri.TryCreate(url,UriKind.Absolute,out endpoint)&&endpoint.Scheme=="https"&&endpoint.IsDefaultPort&&
   endpoint.UserInfo==""&&endpoint.Host=="youtubeanalytics.googleapis.com"&&endpoint.AbsolutePath=="/v2/reports"&&endpoint.Fragment=="";
  if(!Trusted(url)&&!analytics)throw new Exception("YouTube returned an untrusted address. Request stopped.");
  bool refreshed=false;
  for(int tries=0;;tries++){
   cancel.ThrowIfCancellationRequested();
   if(c.Until<=DateTime.UtcNow||String.IsNullOrEmpty(c.Access))Renew();
   var r=wire.Send(method,url,c.Access,type,b,n<0?(b==null?0:b.Length):n,headers,cancel);
   if(r.Code==401&&!refreshed){Renew();refreshed=true;continue;}
   if(retry&&r.Temporary&&tries<3){Delay(Math.Max(1000<<tries,Math.Min(120,r.Wait)*1000));continue;}
   return r;
  }
 }
 public J Get(string path){return Request("GET",Root+path).Result();}
 public J Send(string method,string path,object body){return Request(method,Root+path,Encoding.UTF8.GetBytes(Util.Json(body)),"application/json; charset=utf-8",null,-1,false).Result();}
 public void Identity(){
  var list=Util.Items(Get("channels?mine=true&part=snippet&maxResults=50")).ToList();
  if(list.Count==0)throw new Exception("The selected account has no YouTube channel. Choose another account.");
  if(list.Count!=1)throw new Exception("Select one channel in the Google sign-in window.");
  J ch=list[0],sn=Util.Obj(ch,"snippet");string id=Util.Str(ch,"id");
  if(id==""||(!String.IsNullOrEmpty(c.Id)&&id!=c.Id))throw new Exception("Google returned a different channel. Upload stopped.");
  string title=Util.Str(sn,"title");
  if(String.IsNullOrEmpty(c.Alias)||c.Alias==c.Name)c.Alias=title;
  c.Id=id;c.Name=title;c.Region=Util.Str(sn,"country");
  if(!Regex.IsMatch(c.Region,"^[A-Z]{2}$"))c.Region="US";
 }
 const string CategoriesPath="videoCategories?part=snippet&hl=en&regionCode=";
 static List<Choice> Categories(J result){
  return Util.Items(result).Where(x=>Util.Str(Util.Obj(x,"snippet"),"assignable")=="True")
   .Select(o=>new Choice(Util.Str(o,"id"),Util.Str(Util.Obj(o,"snippet"),"title"))).OrderBy(x=>x.Title).ToList();
 }
 // Only public category requests use the key. Never send it with OAuth or in a URL.
 static Resp PublicCategories(IWire wire,string key,string region,CancellationToken cancel){
  return wire.Send("GET",Root+CategoriesPath+region,null,null,null,0,new J{{"X-Goog-Api-Key",key}},cancel);
 }
 internal static int CheckYouTubeKey(IWire wire,string key,CancellationToken cancel){
  var response=PublicCategories(wire,key,"US",cancel);
  if(response.Code==0)throw new Exception("Could not reach YouTube. Check your connection.");
  if(response.Code==400||response.Code==401)throw new Exception("YouTube rejected the API key. Check the key and try again.");
  if(response.Code==403)throw new Exception("Access denied. Check YouTube Data API v3, key restrictions and quota.");
  if(response.Code!=200)throw new Exception("YouTube returned HTTP "+response.Code+". Try again later.");
  int count=Categories(response.Result()).Count;
  if(count==0)throw new Exception("YouTube returned no categories. Try again later.");
  return count;
 }
 public void Options(string youtubeKey=null){
  var response=String.IsNullOrEmpty(youtubeKey)?null:PublicCategories(wire,youtubeKey,c.Region,cancel);
  // A missing or restricted public key must not prevent an authorized channel refresh.
  var cats=response!=null&&response.Code==200?Categories(response.Result()):null;
  if(cats==null||cats.Count==0)cats=Categories(Get(CategoriesPath+c.Region));
  if(cats.Count==0)throw new Exception("YouTube returned no categories. Refresh the channel.");
  var lists=new List<Choice>();string token="";
  do{
   var page=Get("playlists?part=snippet&mine=true&maxResults=50"+(token==""?"":"&pageToken="+Util.Esc(token)));
   foreach(var pl in Util.Items(page))lists.Add(new Choice(Util.Str(pl,"id"),Util.Str(Util.Obj(pl,"snippet"),"title")));
   token=Util.Str(page,"nextPageToken");
  }while(token!="");
  c.Categories=cats;c.Lists=lists.OrderBy(x=>x.Title).ToList();
 }
 public J Info(Job j){
  if(j.Owner!=c.Id||String.IsNullOrEmpty(j.Video))throw new Exception("Check the channel and video ID before continuing.");
  J info=null;
  for(int n=0;n<4;n++){
   if(n!=0)Delay(1000<<n);
   info=Util.Items(Get("videos?part=snippet,status,processingDetails&id="+Util.Esc(j.Video))).FirstOrDefault();
   if(info!=null)break;
  }
  if(info==null)throw new Exception("YouTube has not returned the uploaded video yet. Wait and select Resume.");
  if(Util.Str(info,"id")!=j.Video||Util.Str(Util.Obj(info,"snippet"),"channelId")!=j.Owner)throw new Exception("The video ID or channel does not match. Operation stopped.");
  return info;
 }
 // Only exact IDs are accepted; missing items remain unverified, never inferred deleted.
 public Dictionary<string,J> ReadStatuses(IEnumerable<Job> jobs){
  var batch=jobs.ToArray();
  if(batch.Length==0||batch.Length>50||batch.Any(x=>x.Owner!=c.Id||String.IsNullOrEmpty(x.Video)))throw new Exception("Check the channel and video IDs.");
  string ids=String.Join(",",batch.Select(x=>Util.Esc(x.Video)).Distinct());
  string fields="items(id,snippet(channelId,publishedAt),status(privacyStatus,publishAt,uploadStatus),processingDetails(processingStatus))";
  var results=Get("videos?part=snippet,status,processingDetails&id="+ids+"&fields="+Util.Esc(fields));
  return Util.Items(results).ToDictionary(x=>Util.Str(x,"id"),StringComparer.Ordinal);
 }
 public void Playlist(Job j){
  J page=Get("playlistItems?part=id&maxResults=1&videoId="+Util.Esc(j.Video)+"&playlistId="+Util.Esc(j.Playlist));
  if(!Util.Items(page).Any())Send("POST","playlistItems?part=snippet",new{snippet=new{playlistId=j.Playlist,resourceId=new{kind="youtube#video",videoId=j.Video}}});
 }
}
}

