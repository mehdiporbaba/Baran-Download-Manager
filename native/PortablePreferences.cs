using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;

namespace Baran {
  // A deliberately narrow portable preferences format, not a profile backup.
  // Never deserialize a full state document or replay jobs from this format.
  public static class PortablePreferences {
    static readonly string[] Flags={"adaptiveBlocks","adaptiveTailSplit","hedgedPrefix","minimizeToTray","sidebarAlwaysOpen","showProgressWindow","notifyOnComplete","quietNotifications","archiveTestEnabled"};
    static readonly Dictionary<string,long[]> Ranges=new Dictionary<string,long[]> {
      {"maxConcurrent",new long[]{1,10}},{"connections",new long[]{1,32}},{"hostMaxConnections",new long[]{1,64}},
      {"bodyIdleSeconds",new long[]{2,180}},{"archiveTestMaxMiB",new long[]{1,65536}},
      {"globalSpeedLimit",new long[]{0,1099511627776L}},{"torrentDownloadLimit",new long[]{0,1099511627776L}},
      {"torrentUploadLimit",new long[]{0,1099511627776L}},{"slowModeLimit",new long[]{1024,1099511627776L}}
    };
    public static object Export(object settings){
      var values=J.Obj();
      foreach(string k in Flags)values[k]=J.Bool(settings,k);
      foreach(var pair in Ranges)values[pair.Key]=J.Num(settings,pair.Key);
      values["language"]=J.Str(settings,"language");values["theme"]=J.Str(settings,"theme");
      return J.Obj("format","baran-preferences","version",1,"settings",values);
    }
    public static Dictionary<string,object> Parse(object raw){
      var doc=J.Map(raw);
      if(J.Str(doc,"format")!="baran-preferences"||J.Num(doc,"version")!=1||doc.Keys.Any(k=>!new[]{"format","version","settings"}.Contains(k))||!(J.Get(doc,"settings") is Dictionary<string,object>))throw new InvalidDataException("Expected Baran preferences version 1");
      var result=J.Obj();
      foreach(var p in J.Map(J.Get(doc,"settings"))){
        long[] range;
        if(Flags.Contains(p.Key)){
          if(!(p.Value is bool))throw new InvalidDataException("Invalid preference value: "+p.Key);result[p.Key]=p.Value;
        }else if(Ranges.TryGetValue(p.Key,out range)){
          if(!(p.Value is int)&&!(p.Value is long)&&!(p.Value is decimal))throw new InvalidDataException("Invalid numeric preference");
          decimal n=Convert.ToDecimal(p.Value);if(n!=Decimal.Truncate(n)||n<range[0]||n>range[1])throw new InvalidDataException("Preference outside allowed range: "+p.Key);result[p.Key]=(long)n;
        }else if(p.Key=="language"||p.Key=="theme"){
          string value=p.Value as string;
          if(!(p.Key=="language"?new[]{"en","fa","ja","ru"}:new[]{"dark","light"}).Contains(value))throw new InvalidDataException("Invalid language or theme");
          result[p.Key]=value;
        }else throw new InvalidDataException("Nonportable or unknown preference: "+p.Key);
      }
      if(result.Count==0)throw new InvalidDataException("No portable preferences selected");
      return result;
    }
  }
}
