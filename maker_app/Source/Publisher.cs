using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Globalization;
using System.Text.RegularExpressions;
using J=System.Collections.Generic.Dictionary<string,object>;
namespace Kadr {
public class ProcessingWait:Exception {}
public sealed class Publisher {
 readonly Api api;readonly string key;readonly IWire wire; readonly Channel c; readonly Job j; readonly CancellationToken ct;
 readonly Action<Job,bool> changed; public const int Block=8*1024*1024;
 public Publisher(Channel channel,Job job,IWire w,CancellationToken cancel,Action<Job,bool> report,string translationKey=null){key=translationKey;wire=w;
  c=channel;j=job;ct=cancel;changed=report;api=new Api(c,w,ct,()=>changed(j,true));
 }
 void Step(string s,bool save=true){j.State=s;changed(j,save);}
 J Status(string visibility){
  var st=new J{{"privacyStatus",visibility},{"selfDeclaredMadeForKids",j.Audience=="yes"}};
  if(j.Artificial=="yes"||j.Artificial=="no")st["containsSyntheticMedia"]=j.Artificial=="yes";
  return st;
 }
 void Start(){
  var snippet=new J{{"title",j.Title},{"categoryId",j.Category},{"description",j.Desc??""}};
  if(j.Tags.Count>0)snippet["tags"]=j.Tags;
  var payload=new J{{"snippet",snippet},{"status",Status("private")}};
  string parts="snippet,status";
  if(!String.IsNullOrEmpty(j.Lang)){snippet["defaultLanguage"]=j.Lang;snippet["defaultAudioLanguage"]=j.Lang;}
  if(!String.IsNullOrEmpty(j.Targets)){
   Step("Перевод текста");payload["localizations"]=Extras.Localize(wire,ct,j,key);parts+=",localizations";
  }
  Util.CheckTime(j);
  var body=Encoding.UTF8.GetBytes(Util.Json(payload));
  var r=api.Request("POST",Api.Upload+"videos?uploadType=resumable&part="+parts+"&notifySubscribers="+(j.Notify?"true":"false"),body,"application/json; charset=utf-8",new J{{"X-Upload-Content-Length",j.Size.ToString(CultureInfo.InvariantCulture)},{"X-Upload-Content-Type",Util.Mime(j.File)}});
  r.Result();
  if(!Api.Trusted(r.Location))throw new Exception("Google did not return a trusted session URL.");
  j.Session=r.Location;Step("Загрузка");
 }
 void AcceptVideo(Resp result){
  string id=Util.Str(result.Result(),"id");
  if(!Regex.IsMatch(id,@"^[A-Za-z0-9_-]{1,60}$"))throw new Exception("YouTube did not confirm the video ID. Resume to check the session.");
  j.Bytes=j.Size;j.Video=id;j.Session=null;Step("Загружено");
 }
 long Offset(Resp result){
  if(result.Code==404||result.Code==410)throw new Exception("The upload session expired. Check YouTube Studio before starting a new upload.");
  if(result.Code!=308){AcceptVideo(result);return j.Size;}
  if(String.IsNullOrEmpty(result.Range))return 0;
  var m=Regex.Match(result.Range,@"^(?:bytes=)?0-(\d+)$");long last;
  if(!m.Success||!Int64.TryParse(m.Groups[1].Value,out last)||last<0||last>=j.Size)throw new Exception("YouTube returned an invalid byte range.");
  return last+1;
 }
 void ProbeSession(){
  if(j.Size<=0)throw new Exception("Missing original upload size. Check Studio before continuing.");
  Step("Сверка с YouTube");
  var reply=api.Request("PUT",j.Session,null,Util.Mime(j.File),new J{{"Content-Range","bytes */"+j.Size}},0);
  long offset=Offset(reply);
  if(String.IsNullOrEmpty(j.Video)){
   j.Bytes=offset;changed(j,true);
   if(offset==j.Size)throw new Exception("All bytes received but the video ID is not available yet. Resume to check this session again.");
  }
 }
 void Upload(){
  bool probe=false;
  using(var fs=new FileStream(j.File,FileMode.Open,FileAccess.Read,FileShare.Read)){
   if(fs.Length!=j.Size||File.GetLastWriteTimeUtc(j.File).Ticks!=j.Stamp)throw new Exception("The source file changed.");
   if(!String.IsNullOrEmpty(j.FileHash)&&Pilot.Hash(fs)!=j.FileHash)throw new Exception("The video content changed. Review the new file before uploading.");
   if(String.IsNullOrEmpty(j.Session))Start();
   byte[] b=new byte[Block];int fails=0,stalls=0;
   while(true){
    ct.ThrowIfCancellationRequested();Util.CheckTime(j);
    int len=probe?0:(int)Math.Min(Block,j.Size-j.Bytes);
    if(len<0)throw new Exception("Invalid session size.");
    string range="bytes */"+j.Size;
    if(len>0){
     fs.Position=j.Bytes;int p=0;while(p<len){int n=fs.Read(b,p,len-p);if(n==0)throw new IOException();p+=n;}
     range="bytes "+j.Bytes+"-"+(j.Bytes+len-1)+"/"+j.Size;
    }
    var r=api.Request("PUT",j.Session,b,Util.Mime(j.File),new J{{"Content-Range",range}},len,false);
    if(r.Temporary){
     if(++fails>5)r.Result();probe=true;Step("Восстановление связи",false);
     api.Delay(Math.Max(1000<<fails,Math.Min(120,r.Wait)*1000));continue;
    }
    long next=Offset(r);
    if(String.IsNullOrEmpty(j.Video)){
     if(next<=j.Bytes){if(++stalls>5)throw new Exception("The upload stalled. Resume later.");}else{stalls=0;fails=0;}
     j.Bytes=next;probe=next==j.Size;Step("Загрузка",false);
     if(r.Wait>0||probe)api.Delay(Math.Max(probe?1000:0,Math.Min(120,r.Wait)*1000));
     continue;
    }
    return;
   }
  }
 }
 internal static bool Matches(Job x,J info){
  if(Publication.Failed(info))return false;
  var st=Util.Obj(info,"status");string privacy=Util.Str(st,"privacyStatus"),when=Util.Str(st,"publishAt");
  if(x.Mode!=0)return privacy==new[]{"","private","unlisted","public"}[x.Mode]&&String.IsNullOrEmpty(when);
  DateTime dt;return (privacy=="private"&&DateTime.TryParse(when,CultureInfo.InvariantCulture,DateTimeStyles.AdjustToUniversal|DateTimeStyles.AssumeUniversal,out dt)&&Math.Abs((dt-x.Time()).TotalSeconds)<1)||(privacy=="public"&&DateTime.UtcNow>=x.Time()&&x.FinalSent);
 }
 void CheckPrivate(J info){
  if(Publication.Failed(info))throw new Exception("YouTube rejected the video or processing failed. Check Studio.");
  if(!String.IsNullOrEmpty(j.PriorWhen)){
   var prior=new Job{Mode=0,When=j.PriorWhen};
   if(!Matches(prior,info)||prior.Time()<=DateTime.UtcNow.AddSeconds(15))throw new Exception("The previous schedule changed or publication has started. Check YouTube Studio.");
   return;
  }
  var st=Util.Obj(info,"status");if(Util.Str(st,"privacyStatus")!="private"||Util.Str(st,"publishAt")!="")throw new Exception("Visibility has already changed on YouTube. Check Studio.");
 }
 void Done(J info){
  j.PriorWhen=null;j.Committed=true;j.Note="";
  Publication.Observe(j,info,DateTime.UtcNow);
  changed(j,true);
 }
 public void Run(){
  if(j.Committed)return;
  if(j.RecoveryHold)throw new Exception("Recovered job: check the channel in Studio and confirm before continuing.");
  j.Note="";
  if(String.IsNullOrEmpty(j.Owner)||j.Owner!=c.Id)throw new Exception("Select the original channel.");
  bool recover=!String.IsNullOrEmpty(j.Session)&&String.IsNullOrEmpty(j.Video);
  if(!recover)Util.Validate(j,false);
  Step("Проверка канала");api.Identity();
  // A lost final response can leave the video safely on YouTube even when
  // the source was later moved or the requested publication time has passed.
  if(recover){ProbeSession();Util.Validate(j,false);}
  if(String.IsNullOrEmpty(j.Video))Upload();
  Step("Сверка с YouTube");var info=api.Info(j);
  if((j.FinalSent||!String.IsNullOrEmpty(j.PriorWhen))&&Matches(j,info)){Done(info);return;}
  if(j.FinalSent)throw new Exception("The previous visibility change is not confirmed. Check Studio and confirm before retrying it.");
  CheckPrivate(info);Util.CheckTime(j);
  if(j.Mode!=1||(!j.ThumbOK&&!String.IsNullOrEmpty(j.Image))){
   if(!Publication.Processed(info)){
    if(j.WaitCount>=180){j.WaitCount=0;throw new Exception("Processing has taken over an hour. Check Studio, then resume.");}
    j.WaitCount++;j.RetryUtc=DateTime.UtcNow.AddSeconds(20).Ticks;
    j.Note="YouTube is processing the video. Maker will continue when processing finishes. Keep Maker open.";
    Step("Обработка видео");throw new ProcessingWait();
   }
   j.WaitCount=0;j.RetryUtc=0;
  }
  if(!j.ThumbOK&&!String.IsNullOrEmpty(j.Image)){
   Step("Установка превью");var type=Util.ValidateImage(j.Image);var bytes=Extras.ImageBytes(j.Image,ref type);
   if(File.GetLastWriteTimeUtc(j.Image).Ticks!=j.ImageStamp)throw new Exception("The thumbnail changed.");
   var thumbnail=api.Request("POST",Api.Upload+"thumbnails/set?uploadType=media&videoId="+Util.Esc(j.Video),bytes,type);
   j.ThumbRejected=thumbnail.Code==400||thumbnail.Code==403;
   thumbnail.Result();
   j.ThumbOK=true;j.ThumbRejected=false;changed(j,true);
  }
  if(!j.PlaylistOK&&!String.IsNullOrEmpty(j.Playlist)){
   Step("Добавление в плейлист");api.Playlist(j);j.PlaylistOK=true;changed(j,true);
  }
  ct.ThrowIfCancellationRequested();
  if(j.Mode!=1){
   CheckPrivate(api.Info(j));Util.CheckTime(j);
   var status=Status(j.Mode==0?"private":j.Mode==2?"unlisted":"public");
   if(j.Mode==0)status["publishAt"]=j.When;
   j.FinalSent=true;Step("Подтверждение доступа");
   api.Send("PUT","videos?part=status",new{id=j.Video,status=status});
  }
  for(int n=0;n<3;n++){
   if(n!=0)api.Delay(1600);
   info=api.Info(j);
   if(Matches(j,info)){Done(info);return;}
  }
  throw new Exception("YouTube did not confirm visibility or schedule. Check Studio and channel restrictions.");
 }
}
}

