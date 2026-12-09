using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Baran {
  // One shared, FIFO admission budget per HTTP origin. A lease is held until the
  // response body is disposed, not just until headers arrive.
  public sealed class HostBudget {
    sealed class State {
      public int Active, Cap;
      public long BlockedUntil, RecoverAt, Seen;
      public readonly LinkedList<object> Waiting = new LinkedList<object>();
    }
    sealed class Lease : IDisposable {
      HostBudget owner; readonly State state;
      public Lease(HostBudget budget, State value) { owner=budget; state=value; }
      public void Dispose() { var budget=Interlocked.Exchange(ref owner,null); if (budget!=null) lock(budget.gate) { state.Active--; state.Seen=Clock(); } }
    }
    readonly object gate=new object();
    readonly Dictionary<string,State> hosts=new Dictionary<string,State>(StringComparer.OrdinalIgnoreCase);
    readonly Func<string,int> configured;
    public HostBudget(Func<int> maximum) : this(_=>maximum()) {} 
    public HostBudget(Func<string,int> maximum) { configured=maximum; }
    static long Clock() { return (long)(Stopwatch.GetTimestamp()*1000.0/Stopwatch.Frequency); }
    int Maximum(string key) { return Math.Min(64,Math.Max(1,configured(key))); }
    public static string Origin(string url) { return J.Url(url).GetLeftPart(UriPartial.Authority); }
    State Find(string key) {
      State s;
      if (!hosts.TryGetValue(key,out s)) {
        if (hosts.Count>=2048) {
          var stale=hosts.Where(p=>p.Value.Active==0&&p.Value.Waiting.Count==0&&p.Value.BlockedUntil<=Clock()).OrderBy(p=>p.Value.Seen).FirstOrDefault();
          if (stale.Key==null) throw new InvalidDataException("Too many active HTTP origins");
          hosts.Remove(stale.Key);
        }
        s=new State {Cap=Maximum(key),Seen=Clock()}; hosts.Add(key,s);
      }
      return s;
    }
    public async Task<IDisposable> Enter(string url,CancellationToken token) {
      string key=Origin(url); State s; LinkedListNode<object> ticket;
      lock(gate) { s=Find(key); ticket=s.Waiting.AddLast(new object()); }
      try {
        while(true) {
          token.ThrowIfCancellationRequested();
          lock(gate) {
            long now=Clock(); int max=Maximum(key); s.Seen=now;
            if (s.RecoverAt==0) s.Cap=max;
            else if(now>=s.RecoverAt) {
              s.Cap=Math.Min(max,s.Cap+1); s.RecoverAt=s.Cap>=max?0:now+60000;
            }
            if(s.BlockedUntil-now>120000) throw new InvalidDataException("Server requested a long retry delay; retry later. Partial data was kept.");
            if(s.Waiting.First==ticket && now>=s.BlockedUntil && s.Active<Math.Min(max,s.Cap)) {
              s.Waiting.Remove(ticket); s.Active++; return new Lease(this,s);
            }
          }
          await Task.Delay(50,token).ConfigureAwait(false);
        }
      } finally { lock(gate) { if(ticket.List!=null) s.Waiting.Remove(ticket); } }
    }
    public static long RetryMilliseconds(string value) {
      long seconds; DateTimeOffset date;
      if (Int64.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out seconds)) return Math.Min(86400,Math.Max(1,seconds))*1000;
      if(DateTimeOffset.TryParse(value,CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out date))
        return (long)Math.Min(86400000,Math.Max(1000,(date-DateTimeOffset.UtcNow).TotalMilliseconds));
      return 1500;
    }
    public void Refused(string url,string retryAfter) {
      lock(gate) {
        string key=Origin(url);State s=Find(key); long now=Clock();
        s.Cap=Math.Max(1,Math.Min(s.Cap,Maximum(key))/2);
        s.BlockedUntil=Math.Max(s.BlockedUntil,now+RetryMilliseconds(retryAfter));
        s.RecoverAt=Math.Max(s.BlockedUntil,now)+60000; s.Seen=now;
      }
    }
  }
}
