using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Baran;

class BaranCli {
  static async Task<object> Call(object request){
    string testName=Environment.GetEnvironmentVariable("BARAN_AUTOMATION_TEST_PIPE");
    string name=String.IsNullOrEmpty(testName)?AutomationContract.PipeName:testName;
    using(var pipe=new NamedPipeClientStream(".",name,PipeDirection.InOut,PipeOptions.Asynchronous, System.Security.Principal.TokenImpersonationLevel.Identification)){
      pipe.Connect(1800);
      using(var limit=new CancellationTokenSource(17000))
      using(limit.Token.Register(()=>{try{pipe.Dispose();}catch{}})){
        await AutomationContract.Write(pipe,request,limit.Token).ConfigureAwait(false);
        var response=await AutomationContract.Read(pipe,limit.Token).ConfigureAwait(false);
        if(!J.Bool(response,"ok"))throw new InvalidOperationException(J.Str(response,"error","Automation request failed"));
        return J.Get(response,"result");
      }
    }
  }
  static object Request(string[] args){
    if(args.Length==1&&args[0]=="list")return J.Obj("action","list");
    if(args.Length==2&&new[]{"status","pause","resume"}.ContainsValue(args[0]))return J.Obj("action",args[0],"id",args[1]);
    if(args.Length>=2&&args[0]=="add"){
      var request=J.Obj("action","add","url",args[1]);
      for(int i=2;i<args.Length;i+=2){
        if(i+1>=args.Length)throw new ArgumentException("Expected an option value");
        string key=args[i]=="--name"?"fileName":args[i]=="--queue"?"queueId":args[i]=="--sha256"?"expectedSha256":null;
        if(key==null)throw new ArgumentException("Unsupported option");
        request[key]=args[i+1];
      }
      return request;
    }
    throw new ArgumentException("Usage: baran-cli list | status ID | add URL [--name NAME] [--queue ID] [--sha256 HASH] | pause ID | resume ID | mcp");
  }
  static object Schema(object props,string[] required){return J.Obj("type","object","properties",props,"required",required,"additionalProperties",false);}
  static object Str(string description){return J.Obj("type","string","description",description);}
  static object Tool(string name,string description,object schema){return J.Obj("name",name,"description",description,"inputSchema",schema);}
  static object[] Tools(){
    var id=Schema(J.Obj("id",Str("Baran download ID")),new[]{"id"});
    return new[]{
      Tool("list_downloads","List bounded download status metadata; no credentials or paths.",Schema(J.Obj(),new string[0])),
      Tool("download_status","Read one download status.",id),
      Tool("add_download","Queue an HTTP(S) download explicitly requested by the user.",Schema(J.Obj("url",Str("HTTP(S) URL"),"fileName",Str("Optional file name"),"queueId",Str("Optional existing queue ID"),"expectedSha256",Str("Optional expected SHA-256")),new[]{"url"})),
      Tool("pause_download","Pause one download without deleting its data.",id),
      Tool("resume_download","Resume one paused download.",id)
    };
  }
  static object Result(object id,object value){return J.Obj("jsonrpc","2.0","id",id,"result",value);}
  static object Error(object id,int code,string message){return J.Obj("jsonrpc","2.0","id",id,"error",J.Obj("code",code,"message",message));}
  static string Line(){
    var s=new StringBuilder();int ch;
    while((ch=Console.Read())!=-1&&ch!='\n'){
      if(s.Length>=AutomationContract.Limit)throw new InvalidDataException("MCP input limit exceeded");
      if(ch!='\r')s.Append((char)ch);
    }
    return ch==-1&&s.Length==0?null:s.ToString();
  }
  static int Mcp(){
    string line;bool initialized=false;
    while((line=Line())!=null){
      object id=null;object output=null;
      try{
        var request=J.Decode(line);var map=J.Map(request);id=J.Get(request,"id");
        if(J.Str(request,"jsonrpc")!="2.0"){output=Error(id,-32600,"Invalid request");}
        else if(!map.ContainsKey("id")){continue;}
        else {
          string method=J.Str(request,"method");var p=J.Get(request,"params");
          if(method=="initialize"){
            string version=J.Str(p,"protocolVersion");
            initialized=true;output=Result(id,J.Obj("protocolVersion",version=="2025-03-26"||version=="2024-11-05"?version:"2024-11-05","capabilities",J.Obj("tools",J.Obj()),"serverInfo",J.Obj("name","baran-local","version","1.0")));
          }else if(method=="ping")output=Result(id,J.Obj());
          else if(!initialized)output=Error(id,-32002,"Initialize first");
          else if(method=="tools/list")output=Result(id,J.Obj("tools",Tools()));
          else if(method=="tools/call"){
            var names=new Dictionary<string,string>{{"list_downloads","list"},{"download_status","status"},{"add_download","add"},{"pause_download","pause"},{"resume_download","resume"}};
            string action;if(!names.TryGetValue(J.Str(p,"name"),out action)){output=Error(id,-32602,"Unknown tool");}
            else {
              try {
                var arguments=new Dictionary<string,object>(J.Map(J.Get(p,"arguments")));arguments["action"]=action;
                object value=Call(arguments).GetAwaiter().GetResult();
                output=Result(id,J.Obj("content",new[]{J.Obj("type","text","text",J.Encode(value))}));
              }catch(Exception e){output=Result(id,J.Obj("isError",true,"content",new[]{J.Obj("type","text","text",e is TimeoutException?"Enable local automation in running Baran.": "Baran rejected the request or the local service is unavailable.")}));}
            }
          }else output=Error(id,-32601,"Method not found");
        }
      }catch{output=Error(id,-32700,"Invalid JSON-RPC message");}
      if(output!=null){Console.WriteLine(J.Encode(output));Console.Out.Flush();}
    }
    return 0;
  }
  static int Main(string[] args){
    Console.InputEncoding=new UTF8Encoding(false);Console.OutputEncoding=new UTF8Encoding(false);
    try{
      if(args.Length==1&&args[0]=="mcp")return Mcp();
      Console.WriteLine(J.Encode(Call(Request(args)).GetAwaiter().GetResult()));return 0;
    }catch(Exception e){Console.Error.WriteLine(e is TimeoutException?"Start Baran and enable Local CLI/MCP in Settings.":e.Message);return 1;}
  }
}
static class StringArray { public static bool ContainsValue(this string[] items,string value){return Array.IndexOf(items,value)>=0;} }
