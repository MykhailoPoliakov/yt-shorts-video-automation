using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Web;
using System.Web.Script.Serialization;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Globalization;
using System.Threading;
using System.Text.RegularExpressions;
using System.Drawing;
using J=System.Collections.Generic.Dictionary<string,object>;
namespace Kadr {
public class Choice {
 public string Id {get;set;} public string Title {get;set;}
 public Choice() {}
 public Choice(string id,string title){Id=id;Title=title;}
 public override string ToString(){return Title;}
}
public partial class Channel {
 public string Profile,PreferredCategory,PreferredList,PreferredZone,PreferredTime,Lang,Targets;public int Lead,Audience,Artificial;public bool Notify;
 public string Alias,Id,Name,Refresh,Client,Secret,Region;
 public List<Choice> Categories=new List<Choice>(),Lists=new List<Choice>();
 [ScriptIgnore] public string Access;
 [ScriptIgnore] public DateTime Until;
 // Alias follows the YouTube channel name unless an earlier version stored a custom one.
 public string Label(string separator){return String.IsNullOrEmpty(Alias)||Alias==Name?Name:Alias+separator+Name;}
 public override string ToString(){return Label("  ·  ");}
}
public partial class Job {
 public string Lang,Targets,Created,SourceFile;
 public int Lead;
 public DateTime Starts(){return Mode==0&&Lead>0&&String.IsNullOrEmpty(Video)?Time().AddMinutes(-Lead):DateTime.MinValue;}
 public string Key=Guid.NewGuid().ToString("N"),Owner,Title,Desc,File,Image,Category,CatLabel,Playlist,ListLabel,When,Local,Zone,Video,Session;
 public List<string> Tags=new List<string>();
 public string Audience,Artificial;
 public int Mode;
 public bool Notify,ThumbOK,PlaylistOK,Committed,FinalSent;
 public long Size,Stamp,ImageStamp,Bytes,RetryUtc;
 public string PriorWhen; public int WaitCount;
 public string State="В очереди",Note="";
 public int DonePercent(){return Size==0?0:(int)(100*Bytes/Size);}
 public DateTime Time(){return DateTime.Parse(When,CultureInfo.InvariantCulture,DateTimeStyles.AdjustToUniversal|DateTimeStyles.AssumeUniversal);}
 public string Plan(){return Mode==0?Local+"  ·  "+When.Substring(11,5)+" UTC":new[]{"","Private","Unlisted","Public"}[Mode];}
}
public partial class Data { public string TranslationKey,StudioKey; public List<Channel> Channels=new List<Channel>();public List<Job> Jobs=new List<Job>(); }
public static class Util {
 public static string DisplayState(string state){
  switch(state){
   case "В очереди":return "Queued";case "Ожидает старта":return "Waiting";
   case "На паузе":return "Paused";case "Ошибка":return "Error";
   case "Перевод текста":return "Translating";case "Загрузка":return "Uploading";
   case "Восстановление связи":return "Reconnecting";case "Загружено":return "Uploaded";
   case "Запланировано":return "Scheduled";case "Опубликовано":return "Published";
   case "Закрытый доступ":return "Private";case "По ссылке":return "Unlisted";
   case "Проверка канала":return "Checking channel";case "Сверка с YouTube":return "Checking YouTube";
   case "Обработка видео":return "Processing";case "Установка превью":return "Setting thumbnail";
   case "Добавление в плейлист":return "Adding to playlist";case "Подтверждение доступа":return "Confirming visibility";
   default:return state;
  }
 }
 public static string Json(object o){return new JavaScriptSerializer(){MaxJsonLength=32000000}.Serialize(o);}
 public static J Parse(string s){return (J)new JavaScriptSerializer(){MaxJsonLength=32000000}.DeserializeObject(s);}
 public static string Str(J j,string key){return j!=null&&j.ContainsKey(key)?Convert.ToString(j[key],CultureInfo.InvariantCulture):"";}
 public static J Obj(J j,string key){return j!=null&&j.ContainsKey(key)?j[key] as J:null;}
 public static IEnumerable<J> Items(J j,string key="items"){return j!=null&&j.ContainsKey(key)&&j[key] is object[]?((object[])j[key]).OfType<J>():Enumerable.Empty<J>();}
 public static string Esc(string s){return Uri.EscapeDataString(s??"");}
 public static string B64(byte[] b){return Convert.ToBase64String(b).TrimEnd('=').Replace('+','-').Replace('/','_');}
 public static string RandomCode(){var b=new byte[48];using(var rng=RandomNumberGenerator.Create())rng.GetBytes(b);return B64(b);}
 public static string Challenge(string code){using(var sha=SHA256.Create())return B64(sha.ComputeHash(Encoding.ASCII.GetBytes(code)));}
 public static string Utc(DateTime t){return t.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'",CultureInfo.InvariantCulture);}
 public static DateTime ToUtc(DateTime date,string clock,TimeZoneInfo zone){
  DateTime t;if(!DateTime.TryParseExact(clock.Trim(),"HH:mm",CultureInfo.InvariantCulture,DateTimeStyles.None,out t))throw new Exception("Enter the time as HH:MM, e.g. 18:30.");
  DateTime local=DateTime.SpecifyKind(date.Date+t.TimeOfDay,DateTimeKind.Unspecified);
  if(zone.IsInvalidTime(local)||zone.IsAmbiguousTime(local))throw new Exception("This time is invalid or ambiguous due to daylight saving time. Choose another.");
  return TimeZoneInfo.ConvertTimeToUtc(local,zone);
 }
 public static void CheckTime(Job j){if(j.Mode==0 && j.Time()<=DateTime.UtcNow.AddSeconds(45))throw new Exception("The selected time is past or less than 45 seconds away. Choose a later time.");}
 public static string Mime(string path){
  switch(Path.GetExtension(path).ToLowerInvariant()){
   case ".mp4":case ".m4v":return "video/mp4";case ".mov":return "video/quicktime";case ".avi":return "video/x-msvideo";
   case ".webm":return "video/webm";case ".mkv":return "video/x-matroska";case ".wmv":return "video/x-ms-wmv";case ".mpeg":case ".mpg":return "video/mpeg";case ".3gp":return "video/3gpp";
   default:throw new Exception("Select a supported video file.");
  }
 }
 public static string ValidateImage(string p){
  var fi=new FileInfo(p);if(!fi.Exists||fi.Length==0||fi.Length>50L*1024*1024)throw new Exception("Select a nonempty JPG or PNG thumbnail under 50 MB.");
  try{using(var img=Image.FromFile(p)){
   if(img.RawFormat.Guid==System.Drawing.Imaging.ImageFormat.Jpeg.Guid)return "image/jpeg";
   if(img.RawFormat.Guid==System.Drawing.Imaging.ImageFormat.Png.Guid)return "image/png";
  }}catch{} throw new Exception("Could not read the thumbnail. Use JPEG or PNG.");
 }
 public static void Validate(Job j,bool create){
  if(String.IsNullOrEmpty(j.Owner)) throw new Exception("Connect a channel first.");
  if(String.IsNullOrWhiteSpace(j.Title)||j.Title.Length>100||j.Title.IndexOfAny(new[]{'<','>'})>=0)throw new Exception("The title must be at most 100 characters and contain no < or >.");
  if(Encoding.UTF8.GetByteCount(j.Desc??"")>5000||(j.Desc??"").IndexOfAny(new[]{'<','>'})>=0)throw new Exception("The description must be under 5000 UTF-8 bytes and contain no < or >.");
  if(j.Tags.Sum(x=>x.Length+(x.Contains(" ")?2:0))+Math.Max(0,j.Tags.Count-1)>500)throw new Exception("Tags must fit within 500 characters including separators.");
  if(String.IsNullOrWhiteSpace(j.Category))throw new Exception("Select a category.");
  if(j.Audience!="yes"&&j.Audience!="no")throw new Exception("Select whether this video is made for kids.");
  if(j.Mode<0||j.Mode>3)throw new Exception("Select visibility.");
  if(!j.FinalSent||String.IsNullOrEmpty(j.Video))CheckTime(j);
  if(String.IsNullOrEmpty(j.Video)&&String.IsNullOrEmpty(j.Session)&&(j.Bytes!=0||j.FinalSent||!String.IsNullOrEmpty(j.PriorWhen)))
   throw new Exception("Incomplete recovery data. Check YouTube Studio before uploading again.");
  if(String.IsNullOrEmpty(j.Video)){
   if(!File.Exists(j.File))throw new Exception("Video file not found. Restore it to its original location.");
   Mime(j.File);var fi=new FileInfo(j.File);
   if(fi.Length<1||fi.Length>256L*1024*1024*1024)throw new Exception("The file is empty or larger than 256 GiB.");
   if(create){j.Size=fi.Length;j.Stamp=fi.LastWriteTimeUtc.Ticks;}
   if(j.Size!=fi.Length||j.Stamp!=fi.LastWriteTimeUtc.Ticks)throw new Exception("The video changed. Create a separate upload for the new version.");
  }
  if(!String.IsNullOrEmpty(j.Image)&&!j.ThumbOK){
   ValidateImage(j.Image);long t=File.GetLastWriteTimeUtc(j.Image).Ticks;
   if(create)j.ImageStamp=t;
   if(t!=j.ImageStamp)throw new Exception("The thumbnail changed. Restore the original image.");
  }
 }
 public static string Friendly(Exception e){
  if(e is OperationCanceledException)return "Stopped. Resume from the queue.";
  if(e is WebException || e is SocketException)return "Could not reach Google. Check your connection and retry.";
  if(e is UnauthorizedAccessException)return "Cannot access a local file. Check read and write permissions.";
  if(e is CryptographicException)return "Windows could not read protected data. Use the same Windows account.";
  if(e is IOException)return "File read or write failed. Check file access and free space.";
  return e.Message;
 }
}
public sealed class Vault {
 public readonly string FileName;
 public string BackupName { get {return FileName+".bak";} }
 public bool Recovered {get;private set;}
 public Vault(string dir){Directory.CreateDirectory(dir);FileName=Path.Combine(dir,"channels.bin");}
 static Data Read(string file){
  var b=ProtectedData.Unprotect(File.ReadAllBytes(file),null,DataProtectionScope.CurrentUser);
  var data=new JavaScriptSerializer(){MaxJsonLength=32000000}.Deserialize<Data>(Encoding.UTF8.GetString(b));
  if(data==null||data.Jobs==null||data.Channels==null)throw new InvalidDataException("Invalid Maker vault.");
  return data;
 }
 public Data Load(){
  Recovered=false;
  if(!File.Exists(FileName)&&!File.Exists(BackupName))return new Data();
  try{return Read(FileName);}
  catch(Exception e){
   if(!(e is CryptographicException||e is InvalidDataException||e is FileNotFoundException||e is ArgumentException||e is InvalidOperationException)||!File.Exists(BackupName))throw;
   var backup=Read(BackupName);
   foreach(var job in backup.Jobs.Where(x=>!x.Committed)){
    job.RecoveryHold=true;job.State="На паузе";
    job.Note="Recovered from backup. Check Studio for later uploads before resuming.";
   }
   Recovered=true;
   return backup;
  }
 }
 public void Save(Data d){
  var b=ProtectedData.Protect(Encoding.UTF8.GetBytes(Util.Json(d)),null,DataProtectionScope.CurrentUser);
  var temp=FileName+"."+Guid.NewGuid().ToString("N")+".tmp";
  try{
   using(var f=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){f.Write(b,0,b.Length);f.Flush(true);}
   // Never replace a known-good backup with a corrupt primary.
   if(File.Exists(FileName))File.Replace(temp,FileName,Recovered?null:BackupName);else File.Move(temp,FileName);
   Recovered=false;
  }finally{if(File.Exists(temp))File.Delete(temp);}
 }
}
public sealed class Resp {
 public int Code; public string Body,Location,Range; public int Wait;
 public Resp(int code,string body=""){Code=code;Body=body??"";}
 public bool Temporary {get{return Code==0||Code>=500||Code==408||Code==429;}}
 public J Result(){
  J obj=null;try{obj=Util.Parse(Body);}catch{}
  if(Code>=200&&Code<=299)return obj??new J();
  var err=Util.Obj(obj,"error");var reason=Util.Str(Util.Items(err,"errors").FirstOrDefault(),"reason");
  if(reason=="")reason=Util.Str(obj,"error");
  switch(reason){
   case "invalid_grant":case "invalid_token":throw new Exception("Google rejected access. Reconnect the same channel.");
   case "invalid_client":throw new Exception("Google rejected the OAuth client. Check the desktop client JSON.");
   case "quotaExceeded":case "dailyLimitExceeded":throw new Exception("YouTube Data API quota exhausted. Retry after the quota resets.");
   case "uploadLimitExceeded":throw new Exception("YouTube temporarily limited channel uploads.");
   case "accessNotConfigured":throw new Exception("Enable YouTube Data API v3 in Google Cloud.");
   case "invalidPublishAt":throw new Exception("YouTube rejected the publication time. Choose another.");
   case "invalidCategoryId":throw new Exception("Category unavailable on this channel. Refresh categories.");
   case "playlistNotFound":case "playlistItemsNotAccessible":throw new Exception("Playlist deleted or unavailable.");
   case "invalidImage":case "mediaBodyRequired":throw new Exception("YouTube rejected the thumbnail. Try a smaller JPG or PNG.");
  }
  if(Code==0) throw new Exception("Connection interrupted. Check your internet and resume the upload.");
  if(!Regex.IsMatch(reason??"","^[A-Za-z0-9._-]{1,60}$"))reason="";
  string extra=Code==403?" Check channel permissions and YouTube Data API v3 access.":Code==401?" Reconnect the channel.":"";
  throw new Exception("Google HTTP response "+Code+(String.IsNullOrEmpty(reason)?"":" ("+reason+")")+"."+extra);
 }
}
public interface IWire {Resp Send(string method,string url,string token,string type,byte[] bytes,int count,J headers,CancellationToken cancel);}
public class Wire:IWire {
 public Resp Send(string method,string url,string token,string type,byte[] bytes,int count,J headers,CancellationToken cancel){
  var req=(HttpWebRequest)WebRequest.Create(url);req.Method=method;req.AllowAutoRedirect=false;
  req.Timeout=180000;req.ReadWriteTimeout=180000;req.UserAgent="KadrDesktop/1.0";req.AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate;
  if(!String.IsNullOrEmpty(token))req.Headers[HttpRequestHeader.Authorization]="Bearer "+token;
  if(type!=null)req.ContentType=type;
  if(headers!=null)foreach(var pair in headers)req.Headers[pair.Key]=(string)pair.Value;
  using(cancel.Register(req.Abort)){
   HttpWebResponse reply=null;
   try{
    if(method=="PUT"||method=="POST"){
     req.ContentLength=count;req.AllowWriteStreamBuffering=false;
     if(count>0)using(var s=req.GetRequestStream())s.Write(bytes,0,count);
    }
    reply=(HttpWebResponse)req.GetResponse();
   }catch(WebException e){cancel.ThrowIfCancellationRequested();reply=e.Response as HttpWebResponse;if(reply==null)return new Resp(0);}
   using(reply)using(var sr=new StreamReader(reply.GetResponseStream())){
    var r=new Resp((int)reply.StatusCode,sr.ReadToEnd());r.Location=reply.Headers["Location"];r.Range=reply.Headers["Range"];
    int.TryParse(reply.Headers["Retry-After"],out r.Wait);return r;
   }
  }
 }
}
}

