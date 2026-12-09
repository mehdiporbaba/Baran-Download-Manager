using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;

namespace Baran {
  // HTTP only. Opt-in adapter selection never silently adds the default route.
  // The chosen adapter owns the actual bound TCP and DNS sockets in VpnBinding.
  public sealed class BondedRoutePool {
    sealed class State {public string Name; public int Active,Failures; public long RetryAt,LastPick; public readonly RateLimiter Limiter=new RateLimiter();}
    public sealed class Lease : IDisposable {
      BondedRoutePool owner; readonly string id;
      public string Id {get{return id;}}
      public string Name {get;private set;}
      internal Lease(BondedRoutePool owner,string id,string name){this.owner=owner;this.id=id;Name=name;}
      public void Failed(){var pool=owner;if(pool!=null)pool.Failed(id);}
      public void Succeeded(){var pool=owner;if(pool!=null)pool.Succeeded(id);}
      public Task Consume(int bytes,CancellationToken token){var pool=owner;return pool==null?Task.FromResult(0):pool.Consume(id,bytes,token);}
      public void Dispose(){var pool=Interlocked.Exchange(ref owner,null);if(pool!=null)pool.Release(id);}
    }
    readonly object gate=new object();
    readonly Dictionary<string,State> states=new Dictionary<string,State>(StringComparer.OrdinalIgnoreCase);
    readonly StateStore store;
    long sequence;
    public BondedRoutePool(StateStore store){this.store=store;}
    static long Now(){return (long)(Stopwatch.GetTimestamp()*1000.0/Stopwatch.Frequency);}
    public static string[] ReadIds(object settings) {
      object raw=J.Get(settings,"multiNetworkInterfaces");
      if(raw==null)return new string[0];
      if(!(raw is object[])&&!(raw is System.Collections.ArrayList))throw new InvalidDataException("Invalid multi-network interface list");
      var ids=J.List(raw).Select(x=>x as string).ToArray();
      if(ids.Length>8||ids.Any(x=>String.IsNullOrWhiteSpace(x)||x.Length>256)||ids.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=ids.Length)throw new InvalidDataException("Select at most eight unique network interfaces");
      return ids;
    }
    public string[] Selected {get{return ReadIds(store.Settings);}}
    public static Dictionary<string,object> ValidateLimits(object raw,string[] ids) {
      if(raw!=null&&!(raw is Dictionary<string,object>))throw new InvalidDataException("Invalid per-network speed limits");
      var result=new Dictionary<string,object>(StringComparer.OrdinalIgnoreCase);
      foreach(var entry in J.Map(raw)){
        if(!ids.Contains(entry.Key,StringComparer.OrdinalIgnoreCase))throw new InvalidDataException("Speed limit refers to an unselected network");
        long value;
        if(!Int64.TryParse(Convert.ToString(entry.Value),out value)||value<0||value>1099511627776L)throw new InvalidDataException("Invalid per-network speed limit");
        result[entry.Key]=value;
      }
      return result;
    }
    Task Consume(string id,int bytes,CancellationToken token) {
      RateLimiter limiter;
      lock(gate){var s=Get(id);limiter=s.Limiter;limiter.Set(J.Num(J.Get(store.Settings,"routeSpeedLimits"),id));}
      return limiter.Consume(bytes,token);
    }
    State Get(string id) {
      State s;
      if(!states.TryGetValue(id,out s)){
        var nic=NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n=>String.Equals(n.Id,id,StringComparison.OrdinalIgnoreCase));
        s=new State{Name=nic==null?id:nic.Name};states[id]=s;
      }
      return s;
    }
    public async Task<Lease> Enter(CancellationToken token) {
      string[] ids=Selected;
      if(ids.Length==0)return new Lease(null,"","System route");
      if(J.Str(store.Settings,"vpnInterfaceId").Length>0||J.Str(store.Settings,"proxyMode")!="direct")throw new InvalidDataException("Multi-network mode requires Direct and no exclusive VPN binding");
      while(true) {
        token.ThrowIfCancellationRequested();
        lock(gate) {
          long now=Now();
          var ready=ids.Select(id=>new{Id=id,State=Get(id)}).Where(r=>r.State.RetryAt<=now).OrderBy(r=>r.State.Active).ThenBy(r=>r.State.LastPick).FirstOrDefault();
          if(ready!=null){ready.State.Active++;ready.State.LastPick=++sequence;return new Lease(this,ready.Id,ready.State.Name);}
        }
        await Task.Delay(150,token).ConfigureAwait(false);
      }
    }
    void Failed(string id){lock(gate){var s=Get(id);s.Failures=Math.Min(5,s.Failures+1);s.RetryAt=Now()+Math.Min(8000,250*(1<<s.Failures));}}
    void Succeeded(string id){lock(gate){var s=Get(id);s.Failures=0;s.RetryAt=0;}}
    void Release(string id){lock(gate){var s=Get(id);s.Active=Math.Max(0,s.Active-1);}}
  }
}
