using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using J=System.Collections.Generic.Dictionary<string,object>;

namespace Kadr {
public partial class MainUI {
 J brand;
 byte[] avatarBytes,bannerBytes;
 CancellationTokenSource brandWork;
 bool applyingBrand;

 void OpenAstraSettings(){
  Page("Setup");E<PasswordBox>("AIKey").Focus();
 }
 void InitBranding(){
  On("GetAstraKey",()=>Open("https://platform.openai.com/api-keys"));
  On("BrandSettings",OpenAstraSettings);
  T("BrandTopic").TextChanged+=(s,e)=>Show("BrandHint",T("BrandTopic").Text.Length==0);
  On("BrandGenerate",()=>GenerateBrand(null));
  On("NewAvatar",()=>GenerateBrand("avatar"));
  On("NewBanner",()=>GenerateBrand("banner"));
  On("BrandStop",()=>{if(brandWork!=null)brandWork.Cancel();});
  Win.Closed+=(s,e)=>{if(brandWork!=null)brandWork.Cancel();};
  foreach(string part in new[]{"Name","Handle","Description","Keywords"}){
   string field="Brand"+part;
   On("Copy"+field,()=>{Clipboard.SetText(T(field).Text);BrandStatus("Copied to clipboard.");});
  }
  foreach(string part in new[]{"Avatar","Banner"}){
   string field="Brand"+part;
   On("Copy"+field,()=>{Clipboard.SetImage((BitmapSource)E<Image>(field).Source);BrandStatus("Image copied.");});
  }
  On("SaveBrand",SaveBrand);
  On("BrandStudio",()=>{
   var c=C("BrandChannel").SelectedItem as Channel;
   Open(c==null?"https://studio.youtube.com/":"https://studio.youtube.com/channel/"+Util.Esc(c.Id)+"/editing/profile");
  });
  C("BrandChannel").SelectionChanged+=(s,e)=>Show("BrandChannelHint",C("BrandChannel").SelectedItem==null);
  On("BrandApply",ApplyBrand);
 }
 void SyncBrandChannels(){
  var picker=C("BrandChannel");
  var selected=picker.SelectedItem as Channel;
  picker.ItemsSource=data.Channels.ToArray();
  picker.SelectedItem=selected==null?null:data.Channels.FirstOrDefault(x=>x.Id==selected.Id);
  Show("BrandChannelHint",picker.SelectedItem==null);
 }
 void BrandStatus(string message,bool error=false){
  var status=L("BrandStatus");
  status.Text=message;status.Foreground=Ink(error?"#FFB6BE":"#A4A5B0");
  L("BrandProgressText").Text=message;
  Show("BrandStatus",message!=""&&(brandWork==null||applyingBrand));
 }
 void BrandBusy(bool active){
  E<DockPanel>("BrandInputs").IsEnabled=!active;
  E<StackPanel>("BrandDraft").IsEnabled=!active;
  E<CheckBox>("BrandImages").IsEnabled=!active;
  Show("BrandProgress",active&&!applyingBrand);
  Show("BrandStatus",(!active||applyingBrand)&&L("BrandStatus").Text!="");
 }
 void SetArt(bool banner,byte[] bytes){
  string part=banner?"Banner":"Avatar";
  BitmapImage image=null;
  if(bytes!=null)using(var stream=new MemoryStream(bytes)){
   image=new BitmapImage();image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;
   image.StreamSource=stream;image.EndInit();image.Freeze();
  }
  E<Image>("Brand"+part).Source=image;
  B("CopyBrand"+part).IsEnabled=image!=null;
  if(banner){
   bannerBytes=bytes;
   E<CheckBox>("ApplyBanner").IsEnabled=bytes!=null;
   E<CheckBox>("ApplyBanner").IsChecked=bytes!=null;
  }else{
   avatarBytes=bytes;
   E<CheckBox>("ApplyWatermark").IsChecked=false;
   E<CheckBox>("ApplyWatermark").IsEnabled=bytes!=null;
  }
 }
 void ShowProfile(J profile){
  brand=profile;
  T("BrandName").Text=Util.Str(brand,"name");T("BrandHandle").Text=Util.Str(brand,"handle");
  T("BrandDescription").Text=Util.Str(brand,"description");T("BrandKeywords").Text=Util.Str(brand,"keywords");
  SetArt(true,null);SetArt(false,null);
  T("BrandLang").Clear();T("BrandCountry").Clear();T("BrandTrailer").Clear();
  C("BrandChannel").SelectedIndex=-1;
  E<CheckBox>("ApplyDescription").IsChecked=E<CheckBox>("ApplyKeywords").IsChecked=true;
  Show("BrandDraft",true);
 }
 async void GenerateBrand(string part){
  if(brandWork!=null)return;
  string topic=T("BrandTopic").Text.Trim();
  if(part==null&&topic==""){BrandStatus("Enter a channel topic first.",true);T("BrandTopic").Focus();return;}
  UpdateKey();string key=astraKey;
  if(String.IsNullOrEmpty(key)){OpenAstraSettings();Notice("Save your OpenAI key, then return to Channels.",true);return;}
  if(part==null&&brand!=null&&!Ask("Generate a new kit and replace this draft? Save the current kit first if you need it."))return;
  string language=(string)((ComboBoxItem)C("BrandLanguage").SelectedItem).Content;
  bool images=Checked("BrandImages");
  var work=brandWork=new CancellationTokenSource();var ct=work.Token;
  BrandBusy(true);Show("Notice",false);
  try{
   if(part==null){
    BrandStatus("Astra is drafting your channel profile…");
    var result=await Task.Run(()=>Astra.Profile(wire,key,topic,language,ct));
    ct.ThrowIfCancellationRequested();ShowProfile(result);
   }
   string failure="";
   foreach(bool banner in new[]{false,true}){
    string what=banner?"banner":"avatar";
    if(part!=null?part!=what:!images)continue;
    BrandStatus("Generating "+what+"…");
    brand["name"]=T("BrandName").Text;
    try{
     var bytes=await Task.Run(()=>Astra.Artwork(wire,key,brand,banner,ct));
     ct.ThrowIfCancellationRequested();SetArt(banner,bytes);
    }catch(OperationCanceledException){throw;}
    catch(Exception e){failure+=what+": "+Util.Friendly(e)+" ";}
   }
   BrandStatus(failure==""?"Draft ready. Review it before applying.":failure,failure!="");
  }catch(OperationCanceledException){BrandStatus("Generation stopped. Completed items kept.");}
  catch(Exception e){BrandStatus(Util.Friendly(e),true);}
  finally{
   brandWork=null;work.Dispose();BrandBusy(false);
   if(page=="Accounts"&&brand!=null)L("BrandStatus").BringIntoView();
  }
 }
 void SaveBrand(){
  var dlg=new Microsoft.Win32.SaveFileDialog{Title="Save channel kit as a new folder",FileName="channel-kit",AddExtension=false,CheckPathExists=true};
  if(dlg.ShowDialog(Win)!=true)return;
  string path=dlg.FileName;
  if(Directory.Exists(path)||File.Exists(path))throw new Exception("Choose a new folder name.");
  Directory.CreateDirectory(path);
  File.WriteAllText(Path.Combine(path,"profile.txt"),String.Join("\r\n\r\n",new[]{
   T("BrandName").Text,T("BrandHandle").Text,T("BrandDescription").Text,T("BrandKeywords").Text}),Encoding.UTF8);
  if(avatarBytes!=null)File.WriteAllBytes(Path.Combine(path,"avatar.jpg"),avatarBytes);
  if(bannerBytes!=null)File.WriteAllBytes(Path.Combine(path,"banner.jpg"),bannerBytes);
  BrandStatus("Saved to "+path);Open(path);
 }
 async void ApplyBrand(){
  if(brandWork!=null||busy||connecting){BrandStatus("Wait for the current operation to finish.",true);return;}
  var channel=C("BrandChannel").SelectedItem as Channel;
  if(channel==null||!data.Channels.Contains(channel)){
   BrandStatus("Select a connected channel first.",true);
   if(data.Channels.Count==0){
    var login=E<Expander>("ChannelLogin");login.IsExpanded=true;login.BringIntoView();
   }
   return;
  }
  var changes=new J();
  if(Checked("ApplyDescription"))changes["description"]=T("BrandDescription").Text.Trim();
  if(Checked("ApplyKeywords"))changes["keywords"]=T("BrandKeywords").Text.Trim();
  if(T("BrandLang").Text.Trim()!="")changes["defaultLanguage"]=T("BrandLang").Text.Trim();
  if(T("BrandCountry").Text.Trim()!="")changes["country"]=T("BrandCountry").Text.Trim().ToUpperInvariant();
  if(T("BrandTrailer").Text.Trim()!="")changes["unsubscribedTrailer"]=T("BrandTrailer").Text.Trim();
  var banner=Checked("ApplyBanner")?bannerBytes:null;
  var watermark=Checked("ApplyWatermark")?avatarBytes:null;
  var selected=changes.Keys.ToList();
  if(banner!=null)selected.Add("banner");
  if(watermark!=null)selected.Add("video watermark");
  if(selected.Count==0){BrandStatus("Select at least one change.",true);return;}
  string fields=String.Join(", ",selected);
  if(!Ask("Replace "+fields+" on YouTube?\n\n"+channel.Name+"\n"+channel.Id+
     "\n\nThe name, handle and avatar will not change.","Review channel changes"))return;
  if(!data.Channels.Contains(channel)||busy||connecting)return;
  var work=op=brandWork=new CancellationTokenSource();var ct=work.Token;
  applyingBrand=connecting=true;BrandBusy(true);AccountCards();
  BrandStatus("Checking channel and applying changes…");
  try{
   var api=new Api(channel,wire,ct,()=>Win.Dispatcher.Invoke(Save));
   await Task.Run(()=>api.ApplyProfile(changes,banner,watermark));
   BrandStatus("Applied to "+channel.Name+": "+fields+".");
  }catch(Exception e){
   BrandStatus((e is OperationCanceledException?"Interrupted.":Util.Friendly(e))+" Check Studio before retrying.",true);
  }finally{
   op=brandWork=null;work.Dispose();connecting=applyingBrand=false;BrandBusy(false);AccountCards();
   if(quitting)Win.Close();
  }
 }
}
}
