using System;
using System.IO;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;

namespace Baran {
  public sealed class DataBudgetReached : Exception {
    public DataBudgetReached():base("HTTP data budget reached; saved partial data was kept."){}
  }
  // Body bytes read by direct HTTP tasks, including repeated/failed attempts.
  // Reserve before reading so concurrent workers share the same remaining quota.
  // Socket overhead, probes, and traffic of external engines are not included.
  public sealed class DataBudget {
    readonly StateStore store;
    readonly string file;
    readonly object gate=new object();
    readonly string[] setting={"quotaDailyBytes","quotaWeeklyBytes","quotaMonthlyBytes"};
    readonly string[] period=new string[3];
    readonly long[] used=new long[3];
    long pending,lastSave;
    bool dirty,invalid;
    public DataBudget(StateStore state){
      store=state;file=Path.Combine(state.Root,"http-data-budget.json");
      if(File.Exists(file)){
        try{
          var data=J.Decode(File.ReadAllText(file));
          var keys=J.List(J.Get(data,"periods"));var amounts=J.List(J.Get(data,"used"));
          if(J.Num(data,"version")!=1||keys.Length!=3||amounts.Length!=3)throw new InvalidDataException();
          for(int i=0;i<3;i++){DateTime check;period[i]=Convert.ToString(keys[i]);used[i]=Convert.ToInt64(amounts[i]);if(used[i]<0||!DateTime.TryParseExact(period[i],"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out check))throw new InvalidDataException();}
        }catch(Exception){invalid=true;}
      }
      Roll(DateTime.Now);
    }
    void Roll(DateTime now){
      var date=now.Date;int weekday=((int)date.DayOfWeek+6)%7;
      var dates=new[]{date,date.AddDays(-weekday),new DateTime(date.Year,date.Month,1)};
      for(int i=0;i<3;i++){
        string key=dates[i].ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
        // A backwards clock adjustment cannot reset a spent budget.
        if(period[i]==null||String.CompareOrdinal(key,period[i])>0){period[i]=key;used[i]=0;dirty=true;}
      }
    }
    long Remaining(){
      long left=Int64.MaxValue;
      for(int i=0;i<3;i++){long cap=J.Num(store.Settings,setting[i]);if(cap>0)left=Math.Min(left,Math.Max(0,cap-used[i]));}
      return left;
    }
    public bool Exhausted {get{lock(gate){Roll(DateTime.Now);return invalid&&Remaining()!=Int64.MaxValue||Remaining()==0;}}}
    public sealed class Lease:IDisposable{
      DataBudget budget;public readonly int Length;
      internal Lease(DataBudget owner,int count){budget=owner;Length=count;}
      public void Commit(int count){if(count<0||count>Length)throw new ArgumentOutOfRangeException("count");var b=Interlocked.Exchange(ref budget,null);if(b!=null)b.Finish(Length,count);}
      public void Dispose(){Commit(0);}
    }
    public async Task<Lease> Reserve(int maximum,CancellationToken token){
      if(maximum<=0)throw new ArgumentOutOfRangeException("maximum");
      while(true){
        token.ThrowIfCancellationRequested();
        lock(gate){
          Roll(DateTime.Now);long remaining=Remaining();
          if(invalid&&remaining!=Int64.MaxValue)throw new InvalidDataException("HTTP budget history is unreadable. Disable the limits or restore the budget file.");
          if(remaining==0)throw new DataBudgetReached();
          long available=remaining==Int64.MaxValue?maximum:Math.Max(0,remaining-pending);
          if(available>0){int amount=(int)Math.Min(maximum,available);pending+=amount;return new Lease(this,amount);}
        }
        await Task.Delay(25,token).ConfigureAwait(false);
      }
    }
    void Finish(int reserved,int actual){
      lock(gate){
        pending-=reserved;Roll(DateTime.Now);
        if(actual>0){for(int i=0;i<3;i++)used[i]=used[i]>Int64.MaxValue-actual?Int64.MaxValue:used[i]+actual;dirty=true;}
        if(J.Now()-lastSave>=2000)Flush();
      }
    }
    public void Flush(){lock(gate){
      if(invalid||!dirty)return;
      J.Atomic(file,J.Obj("version",1,"periods",(string[])period.Clone(),"used",(long[])used.Clone()));lastSave=J.Now();dirty=false;
    }}
    public object Snapshot(){lock(gate){Roll(DateTime.Now);return J.Obj("periods",(string[])period.Clone(),"used",(long[])used.Clone(),"limits",new[]{J.Num(store.Settings,setting[0]),J.Num(store.Settings,setting[1]),J.Num(store.Settings,setting[2])},"exhausted",Exhausted,"invalid",invalid,"scope","direct-http-body");}}
  }
}
