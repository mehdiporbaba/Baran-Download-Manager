using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace Baran {
  // Monotonic accounting for direct transfers, not time spent queued,
  // paused, connecting, or verifying. Legacy unmeasured bytes excluded.
  // Caller serializes updates with the Core task lock.
  public sealed class TransferMetrics {
    long last=-1;
    public static long Clock {get{return (long)(Stopwatch.GetTimestamp()*1000.0/Stopwatch.Frequency);}}
    static long BoundedAdd(long value,long delta){
      value=Math.Max(0,value);
      if(delta>0&&value>Int64.MaxValue-delta)return Int64.MaxValue;
      if(delta<0&&delta < -value)return 0;
      return value+delta;
    }
    public void Update(object previous,Dictionary<string,object> next,long now){
      if(J.Str(next,"kind")!="http")return;
      bool was=J.Str(previous,"status")=="downloading",isDownloading=J.Str(next,"status")=="downloading";
      long time=Math.Max(0,J.Num(previous,"activeTransferMs")),bytes=Math.Max(0,J.Num(previous,"activeTransferBytes"));
      if(was&&last>=0){
        time=BoundedAdd(time,Math.Max(0,now-last));
        long oldBytes=Math.Max(0,J.Num(previous,"downloaded")),newBytes=Math.Max(0,J.Num(next,"downloaded"));
        bytes=BoundedAdd(bytes,newBytes-oldBytes);
      }
      last=isDownloading?now:-1;
      if(was||isDownloading||time>0){
        next["activeTransferMs"]=time;next["activeTransferBytes"]=bytes;
        next["averageTransferSpeed"]=time>0?(long)Math.Min((double)Int64.MaxValue-2048,bytes*1000.0/time):0L;
      }
    }
  }
  // Session-only notification coalescer. One latest outcome per task.
  // Bound memory even during long fullscreen/snooze periods.
  public sealed class CompletionBatch {
    readonly Dictionary<string,string> pending=new Dictionary<string,string>(StringComparer.Ordinal);
    long first=-1,snoozeUntil;
    public void Add(string id,string outcome,long now){
      if(String.IsNullOrEmpty(id)||!new[]{"complete","unchecked","error"}.Contains(outcome))return;
      if(pending.Count>=2000&&!pending.ContainsKey(id))return;
      if(first<0)first=now;
      pending[id]=outcome;
    }
    public void Snooze(long now){snoozeUntil=now+30*60*1000L;}
    public void Resume(){snoozeUntil=0;}
    public object Drain(long now,bool quiet,bool enabled){
      if(!enabled){pending.Clear();first=-1;return null;}
      if(first<0||now-first<2000||quiet||now<snoozeUntil)return null;
      var result=J.Obj("complete",pending.Values.Count(x=>x=="complete"),"unchecked",pending.Values.Count(x=>x=="unchecked"),"error",pending.Values.Count(x=>x=="error"));
      pending.Clear();first=-1;return result;
    }
  }
}
