using System.Net;
using System.Text;
using System.Text.Json;
using System.Xml;
static void Check(bool ok,string label){if(!ok)throw new Exception(label);Console.WriteLine("PASS "+label);}
var old=new Version(3,1,2);
var current=new Version(4,0,0);
string Json(params string[] files) => JsonSerializer.Serialize(new {
    schemaVersion=1,tag_name="v4.0.0",
    assets=files.Prepend("ScreenRec-Setup.exe").Select(x=>new{
        name=x,size=800,digest="sha256:"+new string('a',64),
        browser_download_url=Updater.ReleasesUrl+"/download/v4.0.0/"+x
    })
});
var xml=Json("thumbnail.tbn","page.xml");
var html=Json("thumbnail.tbn","page.html");
Check(Updater.ParseRelease(xml,old).Page.Name=="page.xml","XML compatibility");
Check(Updater.ParseRelease(html,old).Page.Name=="page.html","HTML card");
Check(Updater.ParseRelease(xml,current)==null,"same release");
Check(!Updater.ParseRelease(Json("page.xml"),old).IsFeatureRelease,"no thumbnail");
Check(!Updater.ParseRelease(Json("thumbnail.tbn"),old).IsFeatureRelease,"no page");
var conflict=Updater.ParseRelease(Json("page.html","page.xml","thumbnail.tbn"),old);
Check(conflict.IsFeatureRelease&&conflict.Conflict&&conflict.Page==null,"ambiguous release cannot auto-install");
Check(await new FeatureUpdateService().Load(conflict,default)==null,"ambiguous assets ignored");
bool rejected=false;
try{Updater.ParseRelease(html.Replace("github.com","invalid.example"),old);}catch(InvalidDataException){rejected=true;}
Check(rejected,"installer origin");
using var main=new HttpClient(new Stub(_=>new(HttpStatusCode.OK){Content=new StringContent(xml)}));
using var probes=new HttpClient(new Stub(r=>new(r.RequestUri.AbsolutePath.EndsWith("/page.html")?HttpStatusCode.OK:HttpStatusCode.NotFound)));
Check((await Updater.CheckCore(main,probes,old,default)).Conflict,"second format added after publishing");
using var rate=new HttpClient(new Stub(_=>new(HttpStatusCode.TooManyRequests)));
try{await Updater.CheckCore(rate,probes,old,default);throw new Exception("rate");}
catch(UpdateCheckException ex){Check(ex.RetryAt!=null,"rate limit respected");}
try{FeatureUpdateService.ParsePage(Encoding.UTF8.GetBytes("<!DOCTYPE a><a/>"),current);throw new Exception("doctype");}
catch(XmlException){Check(true,"reject XML doctype");}
if(File.Exists("release-assets/page.xml")){
    var cardVersion=System.Xml.Linq.XDocument.Load("release-assets/page.xml").Root.Attribute("version")?.Value.TrimStart('v');
    Check(FeatureUpdateService.ParsePage(File.ReadAllBytes("release-assets/page.xml"),cardVersion==null?current:Version.Parse(cardVersion)).Title.Length>0,"shipped card");
}
if(File.Exists("release-assets/thumbnail.tbn"))Check(FeatureUpdateService.ValidThumbnail(File.ReadAllBytes("release-assets/thumbnail.tbn")),"shipped image bounds");
Check(!FeatureUpdateService.ValidThumbnail(new byte[1024]),"malformed image");
var box=new MemoryStream();
void Add(string type){box.Write(new byte[]{0,0,0,8});box.Write(Encoding.ASCII.GetBytes(type));}
Add("ftyp");Add("moov");Add("moof");
Check(Recovery.CompleteLength(box)==0,"no complete fragment");
box.Position=box.Length;Add("mdat");Add("moof");box.Write(new byte[]{0,0,0,30,109,100,97,116,1});
Check(Recovery.CompleteLength(box)==32,"drop truncated fragment");
Check(MotionMath.PulseMs==1500&&MotionMath.PageMs==200,"tile and navigation durations independent");
Check(MotionMath.Page(1).scale==1f&&MotionMath.Page(1).opacity==1f,"transition ends at full size");
static class HtmlFeature{
    public static Task<FeaturePage> Parse(byte[] b,Version v,CancellationToken ct)=>throw new NotSupportedException("Only the Windows worker renders HTML.");
}
static class L{public static string T(string k)=>k;}
class Stub(Func<HttpRequestMessage,HttpResponseMessage> response):HttpMessageHandler{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r,CancellationToken t)=>Task.FromResult(response(r));
}
