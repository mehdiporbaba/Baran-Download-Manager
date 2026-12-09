using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Baran {
  public sealed class QueueRule {
    public string Id,Name;
    public bool Enabled;
    public int MaxConcurrent,Days,StartMinute,EndMinute;
    public object Export(){return J.Obj("id",Id,"name",Name,"enabled",Enabled,"maxConcurrent",MaxConcurrent,"days",Days,"startMinute",StartMinute,"endMinute",EndMinute);}
    public bool Allows(DateTime local) {
      if(!Enabled)return false;
      int minute=local.Hour*60+local.Minute,day=(int)local.DayOfWeek;
      if(StartMinute==EndMinute)return (Days&(1<<day))!=0;
      if(StartMinute<EndMinute)return minute>=StartMinute&&minute<EndMinute&&(Days&(1<<day))!=0;
      if(minute>=StartMinute)return (Days&(1<<day))!=0;
      return minute<EndMinute&&(Days&(1<<((day+6)%7)))!=0;
    }
    public long NextOpening(long after,TimeZoneInfo zone){
      if(!Enabled)return 0;
      try{
        var instant=DateTimeOffset.FromUnixTimeMilliseconds(after);
        if(Allows(TimeZoneInfo.ConvertTime(instant,zone).DateTime))return after;
        long minute=after/60000*60000+60000;
        for(int i=0;i<8*24*60;i++,minute+=60000)
          if(Allows(TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds(minute),zone).DateTime))return minute;
      }catch(ArgumentOutOfRangeException){}
      return 0;
    }
    public static QueueRule Main(int maximum){return new QueueRule{Id="main",Name="Main",Enabled=true,MaxConcurrent=maximum,Days=127,StartMinute=0,EndMinute=0};}
    public static QueueRule Parse(object row) {
      string id=J.Str(row,"id"),name=J.Str(row,"name").Trim();
      long cap=J.Num(row,"maxConcurrent",-1),days=J.Num(row,"days",-1),start=J.Num(row,"startMinute",-1),end=J.Num(row,"endMinute",-1);
      if(id=="main"||!Regex.IsMatch(id,@"^[A-Za-z0-9_-]{1,48}$")||name.Length==0||name.Length>64||cap<1||cap>10||days<1||days>127||start<0||start>1439||end<0||end>1439)throw new ArgumentException("Invalid download queue");
      return new QueueRule{Id=id,Name=name,Enabled=J.Bool(row,"enabled",true),MaxConcurrent=(int)cap,Days=(int)days,StartMinute=(int)start,EndMinute=(int)end};
    }
    public static QueueRule[] ParseAll(object raw){
      if(!(raw is object[])&&!(raw is System.Collections.ArrayList))throw new ArgumentException("Expected queue list");
      var values=J.List(raw);if(values.Length>32)throw new ArgumentException("At most 32 named queues");
      var rows=values.Select(Parse).ToArray();
      if(rows.Select(r=>r.Id).Distinct(StringComparer.Ordinal).Count()!=rows.Length)throw new ArgumentException("Duplicate queue IDs");
      return rows;
    }
    public static Dictionary<string,QueueRule> Book(object settings) {
      var rows=ParseAll(J.Get(settings,"queueRules",new object[0])).ToDictionary(q=>q.Id);
      rows.Add("main",Main((int)J.Num(settings,"maxConcurrent",3)));return rows;
    }
    public static string IdOf(object task){return J.Str(task,"queueId","main");}
    public static QueueRule For(Dictionary<string,QueueRule> book,object task){
      QueueRule q;return book.TryGetValue(IdOf(task),out q)?q:book["main"];
    }
  }
}
