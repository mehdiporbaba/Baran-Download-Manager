using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;

namespace Baran {
  // Cross-origin assembly requires a user-supplied trusted SHA-256. A mirror
  // is never given any primary request header, session cookie or credential.
  public sealed class MirrorSources {
    public sealed class Source {
      public string Url,Tag;
      public bool Primary,Disabled;
      internal int Active;
    }
    public sealed class Lease:IDisposable {
      MirrorSources pool;
      public readonly Source Value;
      internal Lease(MirrorSources owner,Source source){pool=owner;Value=source;}
      public void Dispose(){var p=Interlocked.Exchange(ref pool,null);if(p!=null)lock(p.gate)Value.Active--;}
    }
    readonly List<Source> sources=new List<Source>();
    readonly object gate=new object();long round;
    public MirrorSources(string url,string tag){sources.Add(new Source{Url=url,Tag=tag,Primary=true});}
    public int Accepted {get{lock(gate)return sources.Count(s=>!s.Primary&&!s.Disabled);}}
    public Lease Acquire(){
      lock(gate){
        var active=sources.Where(s=>!s.Disabled).ToArray();
        int min=active.Min(s=>s.Active);var candidates=active.Where(s=>s.Active==min).ToArray();
        var chosen=candidates[(int)((round++&Int64.MaxValue)%candidates.Length)];chosen.Active++;return new Lease(this,chosen);
      }
    }
    public void Drop(Source value){if(value!=null&&!value.Primary)lock(gate)value.Disabled=true;}
    public static string[] Parse(object input) {
      if(input==null)return new string[0];
      if(!(input is object[])&&!(input is System.Collections.ArrayList))throw new ArgumentException("Expected mirror URLs");
      var raw=J.List(input);if(raw.Length>8)throw new ArgumentException("At most eight mirrors");
      return raw.Select(v=>J.Url(Convert.ToString(v)).AbsoluteUri).Distinct(StringComparer.Ordinal).ToArray();
    }
    static bool Strong(string tag){return System.Text.RegularExpressions.Regex.IsMatch(tag??"","^\"[^\"\\r\\n]*\"$");}
    static async Task<byte[]> Sample(NativeNetwork network,string url,string tag,long start,int count,long total,IDictionary<string,string> headers,CancellationToken token){
      var scoped=new Dictionary<string,string>(headers??new Dictionary<string,string>(),StringComparer.OrdinalIgnoreCase);
      scoped["If-Range"]=tag;
      using(await network.Budget.Enter(url,token).ConfigureAwait(false))
      using(var response=await network.Open(url,scoped,token,start,start+count-1,false).ConfigureAwait(false))
      using(token.Register(response.Close)){
        string encoding=response.Headers["Content-Encoding"]??"";
        if((int)response.StatusCode!=206||response.Headers["ETag"]!=tag||response.Headers["Content-Range"]!="bytes "+start+"-"+(start+count-1)+"/"+total||(encoding.Length>0&&!encoding.Equals("identity",StringComparison.OrdinalIgnoreCase)))throw new InvalidDataException("Mirror sample did not match representation");
        byte[] data=await NativeNetwork.Read(response.GetResponseStream(),count,token).ConfigureAwait(false);
        if(data.Length!=count)throw new InvalidDataException("Short mirror sample");return data;
      }
    }
    public static async Task<MirrorSources> Prepare(NativeNetwork network,DownloadRecord task,object meta,CancellationToken token) {
      string primary=J.Str(meta,"finalUrl"),tag=J.Str(meta,"etag"),expected=J.Str(task.Data,"expectedSha256");
      var result=new MirrorSources(primary,tag);
      var urls=Parse(J.Get(task.Data,"mirrors"));
      if(urls.Length==0||network.Fusion.Enabled||!J.Bool(meta,"resumable")||!Strong(tag)||expected.Length!=64)return result;
      long total=J.Num(meta,"size");if(total<=0)return result;
      int count=(int)Math.Min(8192,total);
      long[] offsets=new[]{0L,Math.Max(0,total/2-count/2),Math.Max(0,total-count)}.Distinct().ToArray();
      var samples=new List<byte[]>();var primaryHeaders=NativeNetwork.ScopedHeaders(J.Str(task.Data,"url"),primary,NativeNetwork.Headers(J.Get(task.Data,"headers")));
      using(var limit=CancellationTokenSource.CreateLinkedTokenSource(token)){
        limit.CancelAfter(30000);
        try{
          foreach(long offset in offsets)samples.Add(await Sample(network,primary,tag,offset,count,total,primaryHeaders,limit.Token).ConfigureAwait(false));
        }catch(Exception error){token.ThrowIfCancellationRequested();if(!(error is IOException)&&!(error is InvalidDataException)&&!(error is WebException)&&!(error is OperationCanceledException)&&!(error is InvalidOperationException))throw;return result;}
      }
      var seen=new HashSet<string>(StringComparer.Ordinal){primary};
      foreach(string input in urls){
        using(var limit=CancellationTokenSource.CreateLinkedTokenSource(token)){
          limit.CancelAfter(30000);
          try{
            var probe=await network.Probe(input,null,limit.Token).ConfigureAwait(false);
            string url=J.Str(probe,"finalUrl"),validator=J.Str(probe,"etag"),digest=J.Str(probe,"serverSha256");
            if(!seen.Add(url)||J.Num(probe,"size")!=total||!J.Bool(probe,"resumable")||!Strong(validator)||(digest.Length>0&&!digest.Equals(expected,StringComparison.OrdinalIgnoreCase)))continue;
            bool same=true;
            for(int i=0;i<offsets.Length;i++)if(!samples[i].SequenceEqual(await Sample(network,url,validator,offsets[i],count,total,null,limit.Token).ConfigureAwait(false))){same=false;break;}
            if(same)result.sources.Add(new Source{Url=url,Tag=validator,Primary=false});
          }catch(Exception error){token.ThrowIfCancellationRequested();if(!(error is IOException)&&!(error is InvalidDataException)&&!(error is WebException)&&!(error is OperationCanceledException)&&!(error is InvalidOperationException))throw;}
        }
      }
      return result;
    }
  }
}
