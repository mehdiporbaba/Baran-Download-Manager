using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;

namespace Baran {
  public sealed class FusionProfile {
    public string Id,Name,Color;
    public long Limit;
    public object Export(){return J.Obj("id",Id,"name",Name,"color",Color,"speedLimit",Limit);}
    public static FusionProfile[] Parse(object input) {
      if(!(input is object[])&&!(input is System.Collections.ArrayList))throw new ArgumentException("Expected a list of selected interfaces");
      var rows=J.List(input);
      if(rows.Length>8)throw new ArgumentException("At most eight selected interfaces");
      var ids=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
      var result=new List<FusionProfile>();
      foreach(var row in rows) {
        string id=J.Str(row,"id").Trim(),name=J.Str(row,"name").Trim(),color=J.Str(row,"color","#2563eb");
        long limit=J.Num(row,"speedLimit",-1);
        if(id.Length==0||id.Length>128||!ids.Add(id)||name.Length>100||!System.Text.RegularExpressions.Regex.IsMatch(color,@"^#[0-9a-fA-F]{6}$")||limit<0||limit>1099511627776L)
          throw new ArgumentException("Invalid interface profile");
        result.Add(new FusionProfile{Id=id,Name=name,Color=color,Limit=limit});
      }
      return result.ToArray();
    }
  }
  // HTTP requests use authenticated loopback tunnels; the actual TCP and DNS
  // sockets are pinned to the selected Windows IPv4 adapter. No default-route
  // fallback. A lease belongs to one response body and accounts received bytes.
  public sealed class FusionRoutes : IDisposable {
    internal sealed class Route : IDisposable {
      public readonly string Id;
      public readonly VpnBinding Binding;
      public readonly RateLimiter Limiter=new RateLimiter();
      public ProxyTunnel Tunnel;
      public int Active;
      public long Bytes,LastBytes,LastSample,Rate,Cooldown;
      public Route(StateStore store,string id){Id=id;Binding=new VpnBinding(store,id);}
      public bool Available(){try{Binding.Ensure();return true;}catch(IOException){return false;}catch(InvalidOperationException){return false;}catch(System.Net.NetworkInformation.NetworkInformationException){return false;}}
      public void Dispose(){if(Tunnel!=null)Tunnel.Dispose();Binding.Dispose();}
    }
    public sealed class Lease : IDisposable {
      readonly Route route; FusionRoutes owner;
      internal Lease(FusionRoutes pool,Route value){owner=pool;route=value;}
      public string Id {get{return route==null?null:route.Id;}}
      public async Task Receive(int bytes,CancellationToken token){
        if(route==null)return;
        Interlocked.Add(ref route.Bytes,bytes);
        await route.Limiter.Consume(bytes,token).ConfigureAwait(false);
      }
      public void Dispose(){
        var pool=Interlocked.Exchange(ref owner,null);
        if(pool!=null&&route!=null)lock(pool.gate){route.Active=Math.Max(0,route.Active-1);}
      }
    }
    readonly StateStore store;
    readonly object gate=new object();
    readonly Dictionary<string,Route> routes=new Dictionary<string,Route>(StringComparer.OrdinalIgnoreCase);
    long sequence;
    public FusionRoutes(StateStore state){store=state;}
    FusionProfile[] Profiles(){return FusionProfile.Parse(J.Get(store.Settings,"fusionRoutes",new object[0]));}
    public bool Enabled{get{return Profiles().Length>0;}}
    static long Clock(){return (long)(Stopwatch.GetTimestamp()*1000.0/Stopwatch.Frequency);}
    Route Get(FusionProfile p){
      Route value;
      if(!routes.TryGetValue(p.Id,out value)){value=new Route(store,p.Id);routes.Add(p.Id,value);}
      value.Limiter.Set(p.Limit);return value;
    }
    public string[] AvailableIds(){
      lock(gate)return Profiles().Select(Get).Where(r=>r.Available()).Select(r=>r.Id).ToArray();
    }
    Route Choose(string[] allowed,string explicitId){
      var all=Profiles().Where(p=>(allowed==null||allowed.Contains(p.Id,StringComparer.OrdinalIgnoreCase))&&(explicitId==null||p.Id.Equals(explicitId,StringComparison.OrdinalIgnoreCase))).Select(Get).Where(r=>r.Available()&&r.Cooldown<=Clock()).ToArray();
      if(all.Length==0)return null;
      int min=all.Min(r=>r.Active);var best=all.Where(r=>r.Active==min).ToArray();
      return best[(int)((sequence++ & Int64.MaxValue)%best.Length)];
    }
    public string SelectId(){
      lock(gate){
        if(!Enabled)return null;
        var route=Choose(null,null);if(route==null)throw new IOException("All selected download interfaces are unavailable; default routing is blocked.");
        return route.Id;
      }
    }
    public IWebProxy ProxyFor(string id){
      lock(gate){
        if(!Enabled)throw new IOException("Selected download route was disabled.");
        var route=Choose(null,id);
        if(route==null)throw new IOException("Selected download interface unavailable; no default route fallback.");
        if(route.Tunnel==null)route.Tunnel=new ProxyTunnel(null,route.Binding);
        return route.Tunnel.Proxy;
      }
    }
    public async Task<Lease> Acquire(string[] allowed,CancellationToken token){
      long until=Clock()+30000;
      while(true){
        token.ThrowIfCancellationRequested();
        lock(gate){
          if(!Enabled){if(allowed!=null)throw new IOException("Download route configuration changed");return new Lease(this,null);}
          var route=Choose(allowed,null);
          if(route!=null){route.Active++;return new Lease(this,route);}
        }
        if(Clock()>=until)throw new IOException("No verified selected interface is connected; partial file kept.");
        await Task.Delay(250,token).ConfigureAwait(false);
      }
    }
    public void Failed(string id){
      if(id==null)return;
      lock(gate){Route route;if(routes.TryGetValue(id,out route))route.Cooldown=Clock()+1000;}
    }
    public object[] Snapshot(){
      lock(gate){
        long now=Clock();
        return Profiles().Select(p=>{
          var r=Get(p);long bytes=Interlocked.Read(ref r.Bytes);
          if(r.LastSample==0){r.LastSample=now;r.LastBytes=bytes;}
          else if(now-r.LastSample>=500){r.Rate=(long)((bytes-r.LastBytes)*1000.0/(now-r.LastSample));r.LastBytes=bytes;r.LastSample=now;}
          return J.Obj("id",p.Id,"name",p.Name,"color",p.Color,"speedLimit",p.Limit,"bytes",bytes,"speed",r.Rate,"active",r.Active,"up",r.Available());
        }).Cast<object>().ToArray();
      }
    }
    public void Reset(){lock(gate){foreach(var r in routes.Values)r.Dispose();routes.Clear();}}
    public void Dispose(){Reset();}
  }
}
