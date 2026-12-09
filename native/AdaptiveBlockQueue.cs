using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Baran {
  // A range owner alone may change its unfinished frontier. Idle workers
  // request work, never write into or split another worker's current response.
  internal sealed class AdaptiveBlockQueue {
    const long Minimum=2L*1024*1024;
    readonly object gate;
    readonly Dictionary<string,object> meta;
    readonly Queue<Dictionary<string,object>> pending=new Queue<Dictionary<string,object>>();
    readonly HashSet<Dictionary<string,object>> active=new HashSet<Dictionary<string,object>>();
    readonly bool enabled;
    int waiters;
    public AdaptiveBlockQueue(object gate,Dictionary<string,object> meta,bool enabled){
      this.gate=gate;this.meta=meta;this.enabled=enabled;
      foreach(var value in J.List(J.Get(meta,"segments"))){
        var row=J.Map(value);
        if(J.Num(meta,"size")==0||J.Num(row,"position")<J.Num(row,"end"))pending.Enqueue(row);
      }
    }
    public async Task<Dictionary<string,object>> Take(CancellationToken token){
      bool waiting=false;
      try{
        while(true){
          token.ThrowIfCancellationRequested();
          lock(gate){
            if(pending.Count>0){var row=pending.Dequeue();active.Add(row);return row;}
            if(active.Count==0||!enabled)return null;
            if(!waiting){waiting=true;waiters++;}
          }
          await Task.Delay(25,token).ConfigureAwait(false);
        }
      }finally{if(waiting)lock(gate)waiters--;}
    }
    public void Done(Dictionary<string,object> segment){lock(gate)active.Remove(segment);}
    public bool CanSplit(Dictionary<string,object> segment){lock(gate){
      return enabled&&waiters>0&&pending.Count==0&&active.Contains(segment)&&
        J.Num(segment,"end")-J.Num(segment,"position")>=Minimum*2&&
        J.List(J.Get(meta,"segments")).Length<BlockPlan.MaxBlocks&&J.Num(meta,"tailSplits")<32;
    }}
    public bool Split(Dictionary<string,object> segment,Action persist){lock(gate){
      if(!CanSplit(segment))return false;
      long oldEnd=J.Num(segment,"end"),position=J.Num(segment,"position"),cut=position+(oldEnd-position)/2;
      if(cut<=position||cut>=oldEnd)return false;
      var tail=J.Obj("start",cut,"position",cut,"end",oldEnd);
      segment["end"]=cut;
      meta["segments"]=J.List(J.Get(meta,"segments")).Concat(new object[]{tail}).OrderBy(row=>J.Num(row,"start")).ToArray();
      meta["blockPlan"]=1;meta["tailSplits"]=J.Num(meta,"tailSplits")+1;
      // The former response must already be closed. Persist disjoint layout
      // before making the new range visible to another writer.
      persist();pending.Enqueue(tail);return true;
    }}
  }
}
