using System;
using System.Linq;
using System.Collections.Generic;

namespace Baran {
  public sealed class SiteRule {
    public string Origin,UserAgent,Accept,Language,Referer,Proxy;
    public int Connections;
    static string Header(object input,string key,int max){
      string value=J.Str(input,key).Trim();
      if(value.Length>max||value.Any(c=>c<32||c>126))throw new ArgumentException("Invalid site header: "+key);
      return value;
    }
    public static SiteRule Parse(object input){
      var url=J.Url(J.Str(input,"origin"));
      if(url.AbsolutePath!="/"||url.Query.Length>0)throw new ArgumentException("Site rule requires an exact HTTP(S) origin, without a path or query");
      long count=J.Num(input,"maxConnections",0);
      if(count<0||count>64)throw new ArgumentException("Invalid site connection limit");
      string proxy=J.Str(input,"proxy").Trim();
      if(proxy.Length>0){
        Uri p;if(!Uri.TryCreate(proxy,UriKind.Absolute,out p)||!new[]{"http","https","socks5","socks5h"}.Contains(p.Scheme)||p.UserInfo.Length>0||p.Query.Length>0||p.Fragment.Length>0||(p.AbsolutePath!="/"&&p.AbsolutePath!=""))throw new ArgumentException("Use a supported proxy URL without embedded credentials or path");
        proxy=p.AbsoluteUri;
      }
      string referer=Header(input,"referer",2048);if(referer.Length>0)referer=J.Url(referer).AbsoluteUri;
      return new SiteRule{Origin=url.GetLeftPart(UriPartial.Authority),Connections=(int)count,UserAgent=Header(input,"userAgent",512),Accept=Header(input,"accept",512),Language=Header(input,"acceptLanguage",256),Referer=referer,Proxy=proxy};
    }
    public object Export(){return J.Obj("origin",Origin,"maxConnections",Connections,"userAgent",UserAgent,"accept",Accept,"acceptLanguage",Language,"referer",Referer,"proxy",Proxy);}
    public static SiteRule[] ParseAll(object raw){
      if(!(raw is object[])&&!(raw is System.Collections.ArrayList))throw new ArgumentException("Expected site rules");
      var list=J.List(raw);if(list.Length>100)throw new ArgumentException("At most 100 exact-origin rules");
      var rows=list.Select(Parse).ToArray();
      if(rows.Select(r=>r.Origin).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=rows.Length)throw new ArgumentException("Duplicate site origin");
      return rows;
    }
    public static SiteRule For(object settings,string url){string origin=HostBudget.Origin(url);return ParseAll(J.Get(settings,"siteRules",new object[0])).FirstOrDefault(r=>r.Origin.Equals(origin,StringComparison.OrdinalIgnoreCase));}
    public static int Cap(object settings,string url){int global=(int)J.Num(settings,"hostMaxConnections",16);var rule=For(settings,url);return rule==null||rule.Connections==0?global:Math.Min(global,rule.Connections);}
    public IDictionary<string,string> Headers(IDictionary<string,string> explicitHeaders){
      var result=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
      if(UserAgent.Length>0)result["User-Agent"]=UserAgent;
      if(Accept.Length>0)result["Accept"]=Accept;
      if(Language.Length>0)result["Accept-Language"]=Language;
      if(Referer.Length>0)result["Referer"]=Referer;
      if(explicitHeaders!=null)foreach(var e in explicitHeaders)result[e.Key]=e.Value;
      return result;
    }
  }
}
