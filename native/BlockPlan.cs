using System;
using System.Collections.Generic;

namespace Baran {
  // A bounded queue of independently owned, nonoverlapping blocks. Every
  // worker takes the next unfinished block; a fast worker naturally takes more.
  // Legacy files retain their original segment layout and offsets.
  public static class BlockPlan {
    public const int MaxBlocks=1024;
    public const long BlockBytes=4L*1024*1024;
    public static object[] Create(long size,int connections,bool resumable,bool adaptive) {
      if(size<0)throw new ArgumentOutOfRangeException("size");
      int workers=resumable&&size>=2L*1024*1024?Math.Max(1,Math.Min(32,connections)):1;
      int count=workers;
      if(adaptive&&workers>1&&size>=8L*1024*1024) {
        long blocks=size/BlockBytes+(size%BlockBytes==0?0:1);
        count=(int)Math.Min(MaxBlocks,Math.Max(workers,blocks));
      }
      var result=new List<object>(count);
      long unit=size/count,remainder=size%count,start=0;
      for(int i=0;i<count;i++){
        long end=start+unit+(i<remainder?1:0);
        result.Add(J.Obj("start",start,"position",start,"end",end));start=end;
      }
      return result.ToArray();
    }
  }
}
