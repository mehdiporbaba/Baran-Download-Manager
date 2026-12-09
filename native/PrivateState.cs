using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Baran {
  // Native persisted credentials are encrypted using Windows CurrentUser DPAPI.
  // Never silently ignore an envelope that cannot be opened.
  public sealed class ProtectedStateException : Exception {
    public ProtectedStateException() : base("Protected Baran data could not be opened by this Windows account. The saved files were kept.") {}
  }
  public static class PrivateState {
    const string Field="_baranPrivate";
    static readonly HashSet<string> allowed=new HashSet<string>(new[]{"headers","githubToken","url","finalUrl","source","thumbnail","mirrorUrls"},StringComparer.Ordinal);
    static byte[] Entropy(string scope){return Encoding.UTF8.GetBytes("Baran native DPAPI state v2:"+scope);}
    static bool SensitiveUrl(object value) {
      string text=value as string;
      if(String.IsNullOrEmpty(text))return false;
      Uri uri;
      return Uri.TryCreate(text,UriKind.Absolute,out uri)&&(!String.IsNullOrEmpty(uri.Query)||!String.IsNullOrEmpty(uri.UserInfo)||!String.IsNullOrEmpty(uri.Fragment));
    }
    public static Dictionary<string,object> Seal(object input,string scope) {
      var result=new Dictionary<string,object>(J.Map(input));result.Remove(Field);
      var secret=new Dictionary<string,object>();
      foreach(string key in allowed) {
        object value;
        if(!result.TryGetValue(key,out value)||value==null)continue;
        bool protect=key=="headers"||key=="mirrorUrls"||key=="githubToken"&&Convert.ToString(value).Length>0||SensitiveUrl(value);
        if(protect){secret[key]=value;result.Remove(key);}
      }
      if(secret.Count>0) {
        byte[] bytes=Encoding.UTF8.GetBytes(J.Encode(secret));
        try {result[Field]=Convert.ToBase64String(ProtectedData.Protect(bytes,Entropy(scope),DataProtectionScope.CurrentUser));}
        finally {Array.Clear(bytes,0,bytes.Length);}
      }
      return result;
    }
    public static Dictionary<string,object> Open(object input,string scope) {
      var result=new Dictionary<string,object>(J.Map(input));object raw;
      if(!result.TryGetValue(Field,out raw))return result;
      result.Remove(Field);
      byte[] clear=null;
      try{
        string blob=raw as string;if(String.IsNullOrEmpty(blob)||blob.Length>8*1024*1024)throw new ProtectedStateException();
        clear=ProtectedData.Unprotect(Convert.FromBase64String(blob),Entropy(scope),DataProtectionScope.CurrentUser);
        var secret=J.Map(J.Decode(Encoding.UTF8.GetString(clear)));
        if(secret.Count==0||secret.Keys.Any(k=>!allowed.Contains(k)||result.ContainsKey(k)))throw new ProtectedStateException();
        foreach(var item in secret)result[item.Key]=item.Value;
        return result;
      }catch(ProtectedStateException){throw;}catch(Exception){throw new ProtectedStateException();}
      finally{if(clear!=null)Array.Clear(clear,0,clear.Length);}
    }
    public static object State(object settings,IEnumerable<Dictionary<string,object>> tasks) {
      return J.Obj("version",2,"settings",Seal(settings,"settings"),"tasks",tasks.Select(t=>Seal(t,"task:"+J.Str(t,"id"))).ToArray());
    }
    public static Dictionary<string,object> ReadMeta(string path){return Open(J.Decode(File.ReadAllText(path)),"partial");}
    public static void WriteMeta(string path,Dictionary<string,object> meta){
      var sealedMeta=Seal(meta,"partial");
      // A protected URL must not be handed to the old unprotected runtime.
      if(sealedMeta.ContainsKey(Field))sealedMeta["version"]=2;
      J.Atomic(path,sealedMeta);
    }
    public static string Redact(string message) {
      if(String.IsNullOrEmpty(message))return message??"";
      return Regex.Replace(message,@"https?://[^\s<>""']+",match=>{
        Uri url;
        if(!Uri.TryCreate(match.Value,UriKind.Absolute,out url))return "[URL]";
        if(String.IsNullOrEmpty(url.Query)&&String.IsNullOrEmpty(url.UserInfo)&&String.IsNullOrEmpty(url.Fragment))return match.Value;
        var safe=new UriBuilder(url){UserName="",Password="",Query="",Fragment=""};
        return safe.Uri.GetLeftPart(UriPartial.Path)+" [redacted]";
      },RegexOptions.IgnoreCase);
    }
  }
}
