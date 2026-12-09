using System;
using System.Threading.Tasks;

namespace Baran {
  // At most one executing action and one latest pending action. Used for
  // window placement: a slow profile disk must not block a window close.
  public sealed class LatestBackgroundWork {
    readonly object gate=new object();
    Action pending;
    Task worker;
    public void Post(Action action){
      if(action==null)throw new ArgumentNullException("action");
      lock(gate){pending=action;if(worker==null||worker.IsCompleted)worker=Task.Run((Action)Run);}
    }
    void Run(){
      while(true){
        Action action;
        lock(gate){action=pending;pending=null;if(action==null){worker=null;return;}}
        action();
      }
    }
    public Task Drain(){lock(gate)return worker??Task.FromResult(0);}
  }
}
