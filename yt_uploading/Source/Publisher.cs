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
  if(!Api.Trusted(r.Location))throw new Exception("Google не вернул безопасный адрес сессии.");
  j.Session=r.Location;Step("Загрузка");
 }
 void Upload(){
  bool probe=!String.IsNullOrEmpty(j.Session);
  using(var fs=new FileStream(j.File,FileMode.Open,FileAccess.Read,FileShare.Read)){
   if(fs.Length!=j.Size||File.GetLastWriteTimeUtc(j.File).Ticks!=j.Stamp)throw new Exception("Исходный файл изменился.");
   if(!probe)Start();
   byte[] b=new byte[Block];int fails=0,stalls=0;
   while(true){
    ct.ThrowIfCancellationRequested();Util.CheckTime(j);
    int len=probe?0:(int)Math.Min(Block,j.Size-j.Bytes);
    if(len<0)throw new Exception("Ошибка размера сессии.");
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
    if(r.Code==404||r.Code==410)throw new Exception("Срок сессии истёк. Проверьте раздел «Контент» в YouTube Studio перед созданием новой загрузки.");
    if(r.Code==308){
     var m=Regex.Match(r.Range??"",@"^(?:bytes=)?0-(\d+)$");long next=0;
     if(m.Success)next=Int64.Parse(m.Groups[1].Value)+1;
     else if(!String.IsNullOrEmpty(r.Range))throw new Exception("Некорректный диапазон байтов от YouTube.");
     if(next<0||next>j.Size)throw new Exception("Некорректная позиция загрузки.");
     if(next<=j.Bytes){if(++stalls>5)throw new Exception("Передача остановилась. Попробуйте продолжить позже.");}else{stalls=0;fails=0;}
     j.Bytes=next;probe=next==j.Size;Step("Загрузка",false);
     if(r.Wait>0||probe)api.Delay(Math.Max(probe?1000:0,Math.Min(120,r.Wait)*1000));
     continue;
    }
    string id=Util.Str(r.Result(),"id");
    if(!Regex.IsMatch(id,@"^[A-Za-z0-9_-]{1,60}$"))throw new Exception("YouTube не подтвердил идентификатор ролика. Продолжите для проверки сессии.");
    j.Bytes=j.Size;j.Video=id;j.Session=null;Step("Загружено");return;
   }
  }
 }
 static bool Matches(Job x,J info){
  var st=Util.Obj(info,"status");string privacy=Util.Str(st,"privacyStatus"),when=Util.Str(st,"publishAt");
  if(x.Mode!=0)return privacy==new[]{"","private","unlisted","public"}[x.Mode]&&String.IsNullOrEmpty(when);
  DateTime dt;return (privacy=="private"&&DateTime.TryParse(when,CultureInfo.InvariantCulture,DateTimeStyles.AdjustToUniversal|DateTimeStyles.AssumeUniversal,out dt)&&Math.Abs((dt-x.Time()).TotalSeconds)<1)||(privacy=="public"&&DateTime.UtcNow>=x.Time()&&x.FinalSent);
 }
 void CheckPrivate(J info){
  if(!String.IsNullOrEmpty(j.PriorWhen)){
   var prior=new Job{Mode=0,When=j.PriorWhen};
   if(!Matches(prior,info)||prior.Time()<=DateTime.UtcNow.AddSeconds(15))throw new Exception("Прежняя дата изменилась или публикация уже началась. Проверьте YouTube Studio.");
   return;
  }
  var st=Util.Obj(info,"status");if(Util.Str(st,"privacyStatus")!="private"||Util.Str(st,"publishAt")!="")throw new Exception("Параметры доступа уже изменены на YouTube. Проверьте ролик в Studio.");
  if(new[]{"failed","rejected","deleted"}.Contains(Util.Str(st,"uploadStatus")))throw new Exception("YouTube отклонил или удалил ролик. Проверьте причину в Studio.");
 }
 void Done(){
  j.PriorWhen=null;j.Committed=true;j.Note="Подтверждено через YouTube API";
  Step(j.Mode==0?(j.Time()>DateTime.UtcNow?"Запланировано":"Опубликовано"):new[]{"","Закрытый доступ","По ссылке","Опубликовано"}[j.Mode]);
 }
 public void Run(){
  if(j.Committed)return;
  j.Note="";
  Util.Validate(j,false);
  if(j.Owner!=c.Id)throw new Exception("Выберите исходный канал.");
  Step("Проверка канала");api.Identity();
  if(String.IsNullOrEmpty(j.Video))Upload();
  Step("Сверка с YouTube");var info=api.Info(j);
  if((j.FinalSent||!String.IsNullOrEmpty(j.PriorWhen))&&Matches(j,info)){Done();return;}
  CheckPrivate(info);Util.CheckTime(j);
  if(!j.ThumbOK&&!String.IsNullOrEmpty(j.Image)){
   string proc=Util.Str(Util.Obj(info,"processingDetails"),"processingStatus");
   if(proc=="failed"||proc=="terminated")throw new Exception("YouTube не смог обработать видео. Проверьте Studio.");
   if(proc!="succeeded"&&Util.Str(Util.Obj(info,"status"),"uploadStatus")!="processed"){
    if(j.WaitCount>=180){j.WaitCount=0;throw new Exception("Обработка длится больше часа. Продолжите позже, чтобы поставить превью.");}
    j.WaitCount++;j.RetryUtc=DateTime.UtcNow.AddSeconds(20).Ticks;
    j.Note="YouTube обрабатывает видео. Превью и расписание будут применены автоматически. Оставьте приложение открытым.";
    Step("Обработка видео");throw new ProcessingWait();
   }
   j.WaitCount=0;j.RetryUtc=0;
   Step("Установка превью");var type=Util.ValidateImage(j.Image);var bytes=Extras.ImageBytes(j.Image,ref type);
   if(File.GetLastWriteTimeUtc(j.Image).Ticks!=j.ImageStamp)throw new Exception("Превью изменилось.");
   api.Request("POST",Api.Upload+"thumbnails/set?uploadType=media&videoId="+j.Video,bytes,type).Result();
   j.ThumbOK=true;changed(j,true);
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
   if(Matches(j,api.Info(j))){Done();return;}
  }
  throw new Exception("YouTube не подтвердил выбранный доступ или дату. Проверьте Studio и ограничения канала.");
 }
}
}

