using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Threading;

namespace Baran {
  public static class AppUpdate {
    const string Repo="mehdiporbaba/Baran-Download-Manager";
    public static object Parse(object release,string installed){
      Version current,version;
      string tag=J.Str(release,"tag_name");
      if(!Version.TryParse(installed,out current)||!Regex.IsMatch(tag,@"^v[0-9]+\.[0-9]+\.[0-9]+$")||!Version.TryParse(tag.Substring(1),out version)||J.Bool(release,"draft")||J.Bool(release,"prerelease"))throw new InvalidDataException("Only a stable versioned release is supported");
      if(version.CompareTo(current)<=0)return J.Obj("available",false,"version",version.ToString());
      string name="Baran-Download-Manager-Native-Setup-"+version+"-x64.exe";
      var candidates=J.List(J.Get(release,"assets")).Where(a=>J.Str(a,"name")==name).ToArray();
      if(candidates.Length!=1)throw new InvalidDataException("Native installer asset is missing or ambiguous");
      var asset=candidates[0];string expected="https://github.com/"+Repo+"/releases/download/"+tag+"/"+name;
      string digest=J.Str(asset,"digest");
      if(J.Str(asset,"browser_download_url")!=expected||!Regex.IsMatch(digest,@"^sha256:[a-fA-F0-9]{64}$")||J.Num(asset,"size")<=0||J.Num(asset,"size")>512L*1024*1024)throw new InvalidDataException("Installer metadata or SHA-256 digest is unavailable");
      string manifestName="Baran-Update-Manifest-"+tag+".p7s";
      var manifests=J.List(J.Get(release,"assets")).Where(a=>J.Str(a,"name")==manifestName).ToArray();
      string manifestUrl="";
      if(manifests.Length==1&&J.Num(manifests[0],"size")>0&&J.Num(manifests[0],"size")<=128*1024){
        string proposed="https://github.com/"+Repo+"/releases/download/"+tag+"/"+manifestName;
        if(J.Str(manifests[0],"browser_download_url")==proposed)manifestUrl=proposed;
      }
      return J.Obj("available",true,"version",version.ToString(),"name",name,"url",expected,"sha256",digest.Substring(7).ToLowerInvariant(),"size",J.Num(asset,"size"),"signatureVerified",false,"manifestAvailable",manifestUrl.Length>0,"manifestUrl",manifestUrl);
    }
    public static async Task<object> Check(NativeNetwork network,string installed){
      return Parse(J.Decode(await network.GithubText("https://api.github.com/repos/"+Repo+"/releases/latest",null).ConfigureAwait(false)),installed);
    }
    public static async Task<byte[]> SignedManifest(NativeNetwork network,object update){
      string url=J.Str(update,"manifestUrl");
      if(!J.Bool(update,"manifestAvailable")||!url.StartsWith("https://github.com/"+Repo+"/releases/download/",StringComparison.Ordinal))throw new InvalidDataException("This release has no signed update manifest; automatic handoff is unavailable");
      using(var cancel=new CancellationTokenSource(30000))
      using(var response=await network.Open(url,null,cancel.Token).ConfigureAwait(false)){
        if((int)response.StatusCode!=200||response.ContentLength>128*1024)throw new InvalidDataException("Signed update manifest is unavailable or oversized");
        return await NativeNetwork.Read(response.GetResponseStream(),128*1024,cancel.Token).ConfigureAwait(false);
      }
    }
  }
}
