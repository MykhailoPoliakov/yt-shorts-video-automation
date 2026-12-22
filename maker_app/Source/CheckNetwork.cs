using System;
using System.Net;
using System.Threading;
using System.Linq;
using Kadr;
class Network {
 static int Main(){
  try{
   ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
   Wire w=new Wire();
   var oauth=w.Send("GET","https://accounts.google.com/.well-known/openid-configuration",null,null,null,0,null,CancellationToken.None).Result();
   if(Util.Str(oauth,"token_endpoint")!=Auth.TokenUrl||!Auth.AuthUrl(new Channel{Client="demo"},"http://127.0.0.1/","s","v").StartsWith(Util.Str(oauth,"authorization_endpoint")+"?"))throw new Exception("OAuth endpoints mismatch");
   Console.WriteLine("PASS Google TLS + public OAuth discovery");
   var discovery=w.Send("GET","https://www.googleapis.com/discovery/v1/apis/youtube/v3/rest",null,null,null,0,null,CancellationToken.None).Result();
   var root=Util.Obj(discovery,"resources");
   foreach(var spec in new[]{"videos.insert","videos.list","videos.update","channels.list","playlists.list","playlistItems.list","playlistItems.insert","thumbnails.set","videoCategories.list"}){
    string[] p=spec.Split('.');
    var method=Util.Obj(Util.Obj(Util.Obj(root,p[0]),"methods"),p[1]);
    if(method==null||!((object[])method["scopes"]).Contains(Auth.Scope))throw new Exception(spec);
    Console.WriteLine("PASS "+spec+" "+Util.Str(method,"httpMethod")+" "+Util.Str(method,"path"));
   }
   Console.WriteLine("PASS public API revision "+Util.Str(discovery,"revision"));return 0;
  }catch(Exception e){Console.WriteLine(e.Message);return 1;}
 }
}
