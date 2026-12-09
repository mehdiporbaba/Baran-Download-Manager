using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Baran {
  // Official open-source device flow. No account password or application
  // secret is embedded. Device codes live only in this process.
  public sealed class RealDebridDevice {
    public const string PublicClientId="X245A4XAIBGVM";
    const string grant="http://oauth.net/grant_type/device/1.0";
    readonly NativeNetwork network;
    readonly UserSecrets token,refresh;
    readonly string endpoint;
    readonly Func<long> now;
    readonly SemaphoreSlim gate=new SemaphoreSlim(1,1);
    object pending;long refreshAfter;
    public RealDebridDevice(string root,NativeNetwork network,UserSecrets token,string endpoint="https://api.real-debrid.com/oauth/v2/",Func<long> clock=null){
      this.network=network;this.token=token;this.endpoint=endpoint;now=clock??new Func<long>(J.Now);refresh=new UserSecrets(root,"real-debrid-oauth");
    }
    static string Value(object data,string key,int maximum=512){
      string value=J.Str(data,key);
      if(value.Length==0||value.Length>maximum||System.Linq.Enumerable.Any(value,c=>Char.IsWhiteSpace(c)||Char.IsControl(c)))throw new InvalidDataException("Invalid OAuth response");
      return value;
    }
    static string Hash(string value){using(var sha=SHA256.Create())return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(value)));}
    object Saved(){string value=refresh.Read();return value.Length==0?null:J.Decode(Encoding.UTF8.GetString(Convert.FromBase64String(value)));}
    static string Form(string client,string secret,string code){return "client_id="+Uri.EscapeDataString(client)+"&client_secret="+Uri.EscapeDataString(secret)+"&code="+Uri.EscapeDataString(code)+"&grant_type="+Uri.EscapeDataString(grant);}
    async Task<object> Get(string path){
      using(var limit=new CancellationTokenSource(30000))
      using(var response=await network.Open(endpoint+path,null,limit.Token,redirects:false).ConfigureAwait(false))
      using(limit.Token.Register(response.Close)){
        string raw=Encoding.UTF8.GetString(await NativeNetwork.Read(response.GetResponseStream(),65536,limit.Token).ConfigureAwait(false));
        object body=String.IsNullOrWhiteSpace(raw)?J.Obj():J.Decode(raw);
        return J.Obj("status",(int)response.StatusCode,"data",body);
      }
    }
    void Store(object result,string client,string secret){
      string access=Value(result,"access_token"),renewal=Value(result,"refresh_token");
      long seconds=J.Num(result,"expires_in");
      if(!J.Str(result,"token_type").Equals("Bearer",StringComparison.OrdinalIgnoreCase)||seconds<60||seconds>31536000)throw new InvalidDataException("Unexpected OAuth token lifetime or type");
      var doc=J.Obj("version",1,"clientId",client,"clientSecret",secret,"refreshToken",renewal,"expiresAt",now()+seconds*1000,"tokenHash",Hash(access));
      // Both vaults are DPAPI CurrentUser; no token reaches ordinary state.
      token.Write(access);refresh.Write(Convert.ToBase64String(Encoding.UTF8.GetBytes(J.Encode(doc))));refreshAfter=0;
    }
    object Visible(){
      if(pending==null)return J.Obj("state",refresh.Exists&&token.Exists?"connected":"idle");
      if(J.Num(pending,"expiresAt")<=now()){pending=null;return J.Obj("state","expired");}
      return J.Obj("state","waiting","userCode",J.Str(pending,"userCode"),"verificationUrl",J.Str(pending,"verificationUrl"),"expiresAt",J.Num(pending,"expiresAt"),"nextPollAt",J.Num(pending,"nextPollAt"));
    }
    public void Forget(){gate.Wait();try{pending=null;refreshAfter=0;refresh.Write("");}finally{gate.Release();}}
    public async Task<object> Command(string action){
      await gate.WaitAsync().ConfigureAwait(false);
      try{
        if(action=="status")return Visible();
        if(action=="cancel"){pending=null;return Visible();}
        if(action=="begin"){
          if(pending!=null&&J.Num(pending,"expiresAt")>now())return Visible();
          var reply=await Get("device/code?client_id="+PublicClientId+"&new_credentials=yes").ConfigureAwait(false);
          if(J.Num(reply,"status")!=200)throw new InvalidOperationException("Real-Debrid authorization could not start; try again later");
          var data=J.Get(reply,"data");string device=Value(data,"device_code"),code=Value(data,"user_code",64),url=J.Str(data,"verification_url");
          if(url!="https://real-debrid.com/device"&&url!="https://real-debrid.com/device/")throw new InvalidDataException("Unexpected authorization destination");
          long seconds=J.Num(data,"expires_in"),interval=Math.Max(5,Math.Min(60,J.Num(data,"interval",5)));
          if(seconds<30||seconds>3600)throw new InvalidDataException("Invalid device authorization lifetime");
          pending=J.Obj("deviceCode",device,"userCode",code,"verificationUrl",url,"expiresAt",now()+seconds*1000,"interval",interval,"nextPollAt",now()+interval*1000);
          return Visible();
        }
        if(action!="poll")throw new ArgumentException("Unknown authorization operation");
        if(pending==null||J.Num(pending,"expiresAt")<=now()){pending=null;return J.Obj("state","expired");}
        if(now()<J.Num(pending,"nextPollAt"))return Visible();
        var state=J.Map(pending);state["nextPollAt"]=now()+J.Num(state,"interval",5)*1000;
        var credentials=await Get("device/credentials?client_id="+PublicClientId+"&code="+Uri.EscapeDataString(J.Str(state,"deviceCode"))).ConfigureAwait(false);
        long status=J.Num(credentials,"status");var payload=J.Get(credentials,"data");
        if(status==429){state["interval"]=Math.Min(60,J.Num(state,"interval",5)+5);state["nextPollAt"]=now()+J.Num(state,"interval")*1000;return Visible();}
        if(status==400||status==403)return Visible(); // Await the user's grant until the device-code expiry.
        if(status!=200)throw new InvalidOperationException("Authorization check failed; try again after the displayed interval");
        if(J.Get(payload,"error")!=null)return Visible();
        string client=Value(payload,"client_id",128),secret=Value(payload,"client_secret");
        var result=J.Decode(await network.Api(endpoint+"token",J.Obj(),Form(client,secret,J.Str(state,"deviceCode"))).ConfigureAwait(false));
        Store(result,client,secret);pending=null;return J.Obj("state","connected");
      }finally{gate.Release();}
    }
    public async Task EnsureFresh(){
      await gate.WaitAsync().ConfigureAwait(false);
      try{
        if(!refresh.Exists)return;
        var saved=Saved();
        if(saved==null||J.Num(saved,"version")!=1||J.Str(saved,"tokenHash")!=Hash(token.Read())){refresh.Write("");return;}
        if(J.Num(saved,"expiresAt")>now()+60000)return;
        if(refreshAfter>now())throw new InvalidOperationException("Real-Debrid authorization refresh is waiting; retry shortly");
        refreshAfter=now()+30000;
        string client=Value(saved,"clientId",128),secret=Value(saved,"clientSecret"),code=Value(saved,"refreshToken");
        var result=J.Decode(await network.Api(endpoint+"token",J.Obj(),Form(client,secret,code)).ConfigureAwait(false));
        Store(result,client,secret);
      }finally{gate.Release();}
    }
  }
}
