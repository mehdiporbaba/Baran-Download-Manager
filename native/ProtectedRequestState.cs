using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.IO;

namespace Baran {
  // Scope-bound DPAPI, Windows current user. Keep non-request metadata readable,
  // but never put URLs, cookies, headers or access tokens in new JSON snapshots.
  public static class ProtectedRequestState {
    const string Field = "_baranProtectedV1";
    static readonly string[] TaskFields = {"url","finalUrl","headers","mirrors","thumbnail","youtube","error"};
    static readonly string[] LinkFields = {"url","finalUrl","source","headers","error"};
    static readonly string[] SettingFields = {"githubToken","proxy","cookiesFile","siteRules","feedRules","torrentWatch","destinationRules"};
    static readonly string[] PartFields = {"finalUrl"};
    static readonly object gate = new object();
    static readonly Dictionary<string,Tuple<string,string>> cache = new Dictionary<string,Tuple<string,string>>();
    static byte[] Entropy(string scope) { return Encoding.UTF8.GetBytes("Baran.request-state.v1:"+scope); }
    static Dictionary<string,object> Seal(object input,string scope,string[] keys) {
      var result=new Dictionary<string,object>(J.Map(input));
      if(result.ContainsKey(Field)) throw new InvalidDataException("Unexpected nested protected request state");
      var secret=new Dictionary<string,object>();
      foreach(string key in keys) { object value; if(result.TryGetValue(key,out value)){secret[key]=value;result.Remove(key);} }
      if(secret.Count==0)return result;
      byte[] plain=Encoding.UTF8.GetBytes(J.Encode(secret));
      string fingerprint;using(var sha=SHA256.Create())fingerprint=Convert.ToBase64String(sha.ComputeHash(plain));
      lock(gate) {
        Tuple<string,string> entry;
        if(!cache.TryGetValue(scope,out entry)||entry.Item1!=fingerprint) {
          entry=Tuple.Create(fingerprint,Convert.ToBase64String(ProtectedData.Protect(plain,Entropy(scope),DataProtectionScope.CurrentUser)));
          if(cache.Count>=4096)cache.Clear();
          cache[scope]=entry;
        }
        result[Field]=entry.Item2;
      }
      return result;
    }
    static Dictionary<string,object> Open(object input,string scope,string[] keys) {
      var result=new Dictionary<string,object>(J.Map(input));
      if(!result.ContainsKey(Field))return result; // legacy import
      try {
        var encoded=result[Field] as string;
        if(String.IsNullOrEmpty(encoded))throw new CryptographicException();
        foreach(string key in keys)if(result.ContainsKey(key))throw new CryptographicException();
        byte[] plain=ProtectedData.Unprotect(Convert.FromBase64String(encoded),Entropy(scope),DataProtectionScope.CurrentUser);
        var decoded=J.Decode(Encoding.UTF8.GetString(plain)) as Dictionary<string,object>;
        if(decoded==null||decoded.Keys.Any(key=>!keys.Contains(key)))throw new CryptographicException();
        result.Remove(Field);
        foreach(var pair in decoded)result.Add(pair.Key,pair.Value);
        return result;
      }catch(Exception) {
        throw new CryptographicException("Protected request state cannot be opened in this Windows account. Files were preserved.");
      }
    }
    public static object SaveSettings(object value){return Seal(value,"settings",SettingFields);}
    public static Dictionary<string,object> LoadSettings(object value){return Open(value,"settings",SettingFields);}
    public static Dictionary<string,object> ScrubSession(object value,long now){
      var result=new Dictionary<string,object>(J.Map(value));
      if(result.ContainsKey("headers")){
        var headers=new Dictionary<string,object>(J.Map(result["headers"]));
        BrowserSessionPolicy.ScrubExpired(headers,now);result["headers"]=headers;
      }
      return result;
    }
    // Renderer views need a session expiry indicator, never its credentials.
    public static Dictionary<string,object> PublicTask(object value){
      var result=new Dictionary<string,object>(J.Map(value));
      var headers=J.Map(J.Get(result,"headers"));
      string expiry=headers.Keys.FirstOrDefault(k=>k.Equals(BrowserSessionPolicy.ExpiryKey,StringComparison.OrdinalIgnoreCase));
      if(expiry!=null){long timestamp;Int64.TryParse(Convert.ToString(headers[expiry]),out timestamp);result["sessionExpiresAt"]=timestamp;result["sessionExpired"]=timestamp<=J.Now();}
      result.Remove("headers");return result;
    }
    public static object SaveTask(object value){return Seal(ScrubSession(value,J.Now()),"task:"+J.Str(value,"id"),TaskFields);}
    public static Dictionary<string,object> LoadTask(object value){return ScrubSession(Open(value,"task:"+J.Str(value,"id"),TaskFields),J.Now());}
    public static object SaveLink(object value){return Seal(ScrubSession(value,J.Now()),"link:"+J.Str(value,"id"),LinkFields);}
    public static Dictionary<string,object> LoadLink(object value){return ScrubSession(Open(value,"link:"+J.Str(value,"id"),LinkFields),J.Now());}
    public static object SavePart(object value,string id){return Seal(value,"part:"+id,PartFields);}
    public static Dictionary<string,object> LoadPart(object value,string id){return Open(value,"part:"+id,PartFields);}
    public static object Document(object settings,IEnumerable<object> tasks) {
      return J.Obj("version",1,"requestProtection","DPAPI-current-user-v1","settings",SaveSettings(settings),"tasks",tasks.Select(SaveTask).ToArray());
    }
  }
}
