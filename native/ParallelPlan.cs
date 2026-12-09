using System;
using System.Collections.Generic;
using System.Linq;

namespace Baran {
  // A bounded work list, independent from the number of active workers. Each
  // block has exactly one owner; a worker claims another only after finishing
  // its current block. No speculative overlapping writes.
  public static class ParallelPlan {
    public const int MaxBlocks=1024;
    const long TargetBlock=8L*1024*1024;
    static long Boundary(long size,int count,int index) { return (size/count)*index+(size%count)*index/count; }
    public static object[] Create(long size,int workers,bool ranged) {
      if(size<0)throw new ArgumentOutOfRangeException("size");
      workers=Math.Max(1,Math.Min(32,workers));
      int count=1;
      if(ranged&&size>=2L*1024*1024&&workers>1) {
        long wanted=Math.Max(workers,1+(size-1)/TargetBlock);
        count=(int)Math.Min(MaxBlocks,Math.Min(wanted,size));
      }
      var result=new List<object>();
      for(int i=0;i<count;i++) {
        long start=Boundary(size,count,i),end=Boundary(size,count,i+1);
        result.Add(J.Obj("start",start,"position",start,"end",end));
      }
      return result.ToArray();
    }
    public static bool Valid(long size,object[] blocks,int maximum) {
      if(size<0||blocks.Length==0||blocks.Length>maximum)return false;
      long expected=0;
      foreach(var block in blocks) {
        long start=J.Num(block,"start",-1),end=J.Num(block,"end",-1),position=J.Num(block,"position",-1);
        if(start!=expected||position<start||position>end||end>size||size>0&&end<=start)return false;
        expected=end;
      }
      return expected==size;
    }
  }
}
