using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Baran {
  public static class QueuePolicy {
    public static object[] Defaults() {return new object[]{J.Obj("id","main","name","Main","enabled",true,"maxActive",10,"daysMask",127,"startMinute",0,"endMinute",0)};}
    public static object[] Validate(object raw) {
      if(!(raw is object[])&&!(raw is System.Collections.ArrayList))throw new InvalidDataException("Invalid download queue list");
      object[] rows=J.List(raw);
      if(rows.Length<1||rows.Length>32)throw new InvalidDataException("Create between one and 32 queues");
      var ids=new HashSet<string>(StringComparer.Ordinal);var result=new List<object>();
      foreach(var row in rows) {
        string id=J.Str(row,"id"),name=J.Str(row,"name").Trim();
        long max=J.Num(row,"maxActive",-1),days=J.Num(row,"daysMask",-1),start=J.Num(row,"startMinute",-1),end=J.Num(row,"endMinute",-1);
        if(!Regex.IsMatch(id,@"^[a-z0-9-]{1,48}$")||!ids.Add(id)||name.Length==0||name.Length>80||name.Any(Char.IsControl)||max<1||max>10||days<0||days>127||start<0||start>1439||end<0||end>1439||!(J.Get(row,"enabled") is bool))
          throw new InvalidDataException("Invalid queue name, limit or recurring start window");
        result.Add(J.Obj("id",id,"name",name,"enabled",J.Bool(row,"enabled"),"maxActive",max,"daysMask",days,"startMinute",start,"endMinute",end));
      }
      if(!ids.Contains("main"))throw new InvalidDataException("The main queue cannot be deleted");
      return result.ToArray();
    }
    public static object[] Read(object settings){return Validate(J.Get(settings,"downloadQueues",Defaults()));}
    public static string TaskQueue(object task){return J.Str(task,"queueId","main");}
    public static int Priority(object task) {
      long value=J.Num(task,"priority",0);
      if(value<0||value>5)throw new InvalidDataException("Priority must be between zero and five");
      return (int)value;
    }
    public static object Find(object settings,string id){
      var queue=Read(settings).FirstOrDefault(q=>J.Str(q,"id")==id);
      if(queue==null)throw new InvalidDataException("Download queue no longer exists");return queue;
    }
    public static bool Allows(object queue,DateTime local) {
      if(!J.Bool(queue,"enabled"))return false;
      int mask=(int)J.Num(queue,"daysMask"),start=(int)J.Num(queue,"startMinute"),end=(int)J.Num(queue,"endMinute");
      int minute=local.Hour*60+local.Minute,day=(int)local.DayOfWeek;
      if(start==end)return (mask&(1<<day))!=0;
      if(start<end)return minute>=start&&minute<end&&(mask&(1<<day))!=0;
      if(minute>=start)return (mask&(1<<day))!=0;
      if(minute<end)return (mask&(1<<((day+6)%7)))!=0;
      return false;
    }
  }
}
