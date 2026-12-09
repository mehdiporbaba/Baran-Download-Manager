using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using HtmlAgilityPack;

namespace Baran {
  // Preview-only enumeration. Nothing starts until RepositoryFiles.Queue receives
  // the explicit selection, directory and confirmation. No background crawling.
  public sealed class FolderFiles {
    readonly NativeNetwork network;
    const int MaxFiles=2000,MaxDirectories=100;
    public FolderFiles(NativeNetwork value){network=value;}
    static bool UnsafeEscapedPath(Uri uri){
      // .NET Framework Uri can normalize an encoded backslash into a slash.
      // Inspect the original spelling before trusting its canonical path.
      string raw=uri.OriginalString;int end=raw.IndexOfAny(new[]{'?','#'});if(end>=0)raw=raw.Substring(0,end);
      return raw.IndexOf('\\')>=0||Regex.IsMatch(raw,@"%(?:2f|5c)",RegexOptions.IgnoreCase);
    }
    public static bool Within(Uri root,Uri child){return !UnsafeEscapedPath(root)&&!UnsafeEscapedPath(child)&&child.Scheme==root.Scheme&&child.GetLeftPart(UriPartial.Authority)==root.GetLeftPart(UriPartial.Authority)&&child.UserInfo.Length==0&&child.AbsolutePath.StartsWith(root.AbsolutePath,StringComparison.Ordinal);}
    public static string Relative(Uri root,Uri child){
      if(!Within(root,child))throw new InvalidDataException("Link left the selected directory");
      string path=Uri.UnescapeDataString(child.AbsolutePath.Substring(root.AbsolutePath.Length)).TrimEnd('/');
      if(!RepositoryFiles.SafeRelative(path))throw new InvalidDataException("Unsafe folder entry");return path;
    }
    static Uri Folder(string input,bool ftp){
      Uri uri;if(!Uri.TryCreate(input,UriKind.Absolute,out uri)||uri.UserInfo.Length>0||uri.Query.Length>0||uri.Fragment.Length>0||!uri.AbsolutePath.EndsWith("/")||!(ftp?(uri.Scheme=="ftp"||uri.Scheme=="ftps"):(uri.Scheme=="http"||uri.Scheme=="https")))throw new ArgumentException("Enter a folder URL ending with /, without credentials or query");
      if(input.Length>8192||UnsafeEscapedPath(uri)||Uri.UnescapeDataString(uri.AbsolutePath).Any(c=>c<32||c==127||c=='\\'))throw new ArgumentException("Invalid folder URL");return uri;
    }
    static object Credentials(object input,string folder){
      string user=J.Str(input,"ftpUser"),password=J.Str(input,"ftpPassword");
      if((user.Length>0||password.Length>0)&&!J.Bool(input,"authorized"))throw new ArgumentException("Confirm access with your own FTPS account");
      var raw=J.Obj("ftpUser",user,"ftpPassword",password);FtpTransport.Credentials(folder+"__validation__",raw);return raw;
    }
    static void CheckRows(List<Dictionary<string,object>> rows){
      if(rows.Count>MaxFiles)throw new InvalidDataException("Folder exceeds 2000 files");
      var paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);long total=0;
      foreach(var row in rows){
        string name=J.Str(row,"path");if(!RepositoryFiles.SafeRelative(name)||!paths.Add(name))throw new InvalidDataException("Unsafe or case-colliding folder path");
        long length=J.Num(row,"size");if(length<0||length>100L*1024*1024*1024)throw new InvalidDataException("File exceeds 100 GiB");total=checked(total+length);if(total>500L*1024*1024*1024)throw new InvalidDataException("Folder exceeds 500 GiB");
      }
      foreach(string name in paths){var segments=name.Split('/');for(int i=1;i<segments.Length;i++)if(paths.Contains(String.Join("/",segments.Take(i))))throw new InvalidDataException("File/directory collision");}
      for(int i=0;i<rows.Count;i++)rows[i]["id"]=i;
    }
    static Dictionary<string,object> Row(string path,string url,long size,object headers=null,string hash=""){return J.Obj("id",0,"path",path,"url",url,"size",size,"sha256",hash,"headers",headers);}
    public async Task<Dictionary<string,object>[]> Preview(string provider,string source,object input,CancellationToken cancel){
      List<Dictionary<string,object>> result;
      if(provider=="http")result=await Http(Folder(source,false),cancel).ConfigureAwait(false);
      else if(provider=="ftp")result=await Ftp(Folder(source,true),input,cancel).ConfigureAwait(false);
      else if(provider=="drive")result=await Drive(source,input,cancel).ConfigureAwait(false);
      else throw new ArgumentException("Unsupported folder provider");
      CheckRows(result);return result.ToArray();
    }
    async Task<List<Dictionary<string,object>>> Http(Uri root,CancellationToken cancel){
      var pending=new Queue<Uri>();var seen=new HashSet<string>();var files=new Dictionary<string,Dictionary<string,object>>(StringComparer.Ordinal);
      pending.Enqueue(root);int count=0,totalBytes=0;
      while(pending.Count>0){
        var page=pending.Dequeue();if(!seen.Add(page.AbsoluteUri))continue;
        if(++count>MaxDirectories)throw new InvalidDataException("Folder exceeds 100 directory pages");
        string html=null;Uri current=page;
        for(int hops=0;hops<9;hops++){
          if(!Within(root,current))throw new InvalidDataException("Directory redirect left the selected folder");
          using(var response=await network.Open(current.AbsoluteUri,null,cancel,redirects:false).ConfigureAwait(false))
          using(cancel.Register(response.Close)){
            int status=(int)response.StatusCode;
            if(new[]{301,302,303,307,308}.Contains(status)){
              Uri next;if(!Uri.TryCreate(current,response.Headers["Location"],out next)||!Within(root,next)||next.Query.Length>0||next.Fragment.Length>0)throw new InvalidDataException("Unsafe directory redirect");current=next;continue;
            }
            if(status!=200)throw new InvalidDataException("Directory request failed: HTTP "+status);
            if(!(response.ContentType??"").ToLowerInvariant().Contains("html"))throw new InvalidDataException("HTTP directory does not provide an HTML listing");
            var bytes=await NativeNetwork.Read(response.GetResponseStream(),2*1024*1024,cancel).ConfigureAwait(false);totalBytes=checked(totalBytes+bytes.Length);if(totalBytes>16*1024*1024)throw new InvalidDataException("Directory pages exceed 16 MiB");
            html=Encoding.UTF8.GetString(bytes);break;
          }
        }
        if(html==null)throw new InvalidDataException("Too many directory redirects");
        var document=new HtmlDocument();document.LoadHtml(html);
        foreach(var node in document.DocumentNode.SelectNodes("//a[@href]")??new HtmlNodeCollection(null)){
          Uri link;string href=HtmlEntity.DeEntitize(node.GetAttributeValue("href",""));
          if(!Uri.TryCreate(current,href,out link)||!Within(root,link)||link.Query.Length>0||link.Fragment.Length>0||link.AbsolutePath==root.AbsolutePath)continue;
          string relative=Relative(root,link);
          if(link.AbsolutePath.EndsWith("/")){
            if(relative.Split('/').Length>=12)throw new InvalidDataException("Folder exceeds depth 12");
            if(pending.Count>1000)throw new InvalidDataException("Too many directory links");if(!seen.Contains(link.AbsoluteUri))pending.Enqueue(link);
          }else if(!files.ContainsKey(link.AbsoluteUri)){
            if(files.Count>=MaxFiles)throw new InvalidDataException("Folder exceeds 2000 files");
            files.Add(link.AbsoluteUri,Row(relative,link.AbsoluteUri,0));
          }
        }
      }
      return files.Values.OrderBy(r=>J.Str(r,"path"),StringComparer.Ordinal).ToList();
    }
    FtpWebRequest FtpRequest(Uri source,object input,string method){
      var request=network.CreateFtpRequest(new UriBuilder(source){Scheme="ftp",Port=source.Port<0?21:source.Port}.Uri);
      request.Credentials=FtpTransport.Credentials(new UriBuilder(source){Path=source.AbsolutePath.TrimEnd('/')+"/__validation__"}.Uri.AbsoluteUri,input);
      request.EnableSsl=source.Scheme=="ftps";request.Method=method;request.UseBinary=true;request.UsePassive=true;request.KeepAlive=false;request.Timeout=15000;request.ReadWriteTimeout=15000;return request;
    }
    async Task<List<Dictionary<string,object>>> Ftp(Uri root,object input,CancellationToken cancel){
      var credentials=Credentials(input,root.AbsoluteUri);var pending=new Queue<Uri>();pending.Enqueue(root);
      var seen=new HashSet<string>();var known=new HashSet<string>();var rows=new List<Dictionary<string,object>>();int directories=0,probes=0;
      while(pending.Count>0){
        var directory=pending.Dequeue();if(!seen.Add(directory.AbsoluteUri))continue;
        if(++directories>MaxDirectories)throw new InvalidDataException("FTP folder exceeds 100 directories");
        string listing;var req=FtpRequest(directory,credentials,WebRequestMethods.Ftp.ListDirectory);
        using(cancel.Register(req.Abort))using(var response=(FtpWebResponse)await req.GetResponseAsync().ConfigureAwait(false))using(var stream=response.GetResponseStream())listing=Encoding.UTF8.GetString(await NativeNetwork.Read(stream,2*1024*1024,cancel).ConfigureAwait(false));
        foreach(string raw in listing.Split(new[]{"\r\n","\n"},StringSplitOptions.RemoveEmptyEntries)){
          if(raw=="."||raw=="..")continue;
          string name=raw;
          string decodedDirectory=Uri.UnescapeDataString(directory.AbsolutePath);
          if(name.StartsWith(decodedDirectory,StringComparison.Ordinal))name=name.Substring(decodedDirectory.Length);
          // NLST implementations may return only the basename or a full path.
          if(name.IndexOf('/')>=0||!RepositoryFiles.SafeRelative(name)||name.Contains("\\"))throw new InvalidDataException("Unsafe FTP listing entry");
          Uri child=new Uri(directory,Uri.EscapeDataString(name));string relative=Relative(root,child);
          if(!known.Add(child.AbsoluteUri))continue;
          if(++probes>5000)throw new InvalidDataException("FTP listing exceeds 5000 metadata probes");
          long size=-1;var sizeRequest=FtpRequest(child,credentials,WebRequestMethods.Ftp.GetFileSize);
          try{using(cancel.Register(sizeRequest.Abort))using(var response=(FtpWebResponse)await sizeRequest.GetResponseAsync().ConfigureAwait(false))size=response.ContentLength;}
          catch(WebException error){cancel.ThrowIfCancellationRequested();var response=error.Response as FtpWebResponse;using(response){if(response==null||response.StatusCode!=FtpStatusCode.ActionNotTakenFileUnavailable&&response.StatusCode!=FtpStatusCode.ActionNotTakenFileUnavailableOrBusy)throw;}}
          if(size>=0){if(rows.Count>=MaxFiles)throw new InvalidDataException("FTP folder exceeds 2000 files");rows.Add(Row(relative,child.AbsoluteUri,size,credentials));}
          else{if(relative.Split('/').Length>=12)throw new InvalidDataException("FTP folder exceeds depth 12");pending.Enqueue(new Uri(child.AbsoluteUri+"/"));}
        }
      }
      return rows;
    }
    static string DriveId(string raw){if(!Regex.IsMatch(raw??"",@"^[A-Za-z0-9_-]{1,200}$"))throw new ArgumentException("Enter the Google Drive folder ID");return raw;}
    async Task<object> DriveJson(string url,object headers,CancellationToken cancel){
      using(var response=await network.Open(url,NativeNetwork.Headers(headers),cancel,redirects:false).ConfigureAwait(false))using(cancel.Register(response.Close)){
        if((int)response.StatusCode!=200)throw new InvalidDataException("Google Drive request failed: HTTP "+(int)response.StatusCode);
        return J.Decode(Encoding.UTF8.GetString(await NativeNetwork.Read(response.GetResponseStream(),4*1024*1024,cancel).ConfigureAwait(false)));
      }
    }
    async Task<List<Dictionary<string,object>>> Drive(string folder,object input,CancellationToken cancel){
      folder=DriveId(folder);string token=J.Str(input,"accessToken").Trim();
      if(!J.Bool(input,"authorized")||token.Length==0||token.Length>8192||token.Any(c=>c<33||c>126))throw new ArgumentException("Google Drive needs an explicitly authorized access token");
      var headers=J.Obj("Authorization","Bearer "+token);const string api="https://www.googleapis.com/drive/v3/files";
      var metadata=await DriveJson(api+"/"+folder+"?fields=id,mimeType,trashed&supportsAllDrives=true",headers,cancel).ConfigureAwait(false);
      if(J.Str(metadata,"mimeType")!="application/vnd.google-apps.folder"||J.Bool(metadata,"trashed"))throw new InvalidDataException("Select an accessible Google Drive folder");
      var queue=new Queue<Tuple<string,string,int>>();queue.Enqueue(Tuple.Create(folder,"",0));var seen=new HashSet<string>();var paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);var rows=new List<Dictionary<string,object>>();int calls=0,totalEntries=0;
      while(queue.Count>0){
        var current=queue.Dequeue();if(!seen.Add(current.Item1))throw new InvalidDataException("Google Drive directory cycle");
        string cursor="";var cursors=new HashSet<string>();
        do{
          if(++calls>MaxDirectories||!cursors.Add(cursor))throw new InvalidDataException("Google Drive listing limit or pagination cycle");
          string query="'"+current.Item1+"' in parents and trashed = false";
          string url=api+"?q="+Uri.EscapeDataString(query)+"&fields="+Uri.EscapeDataString("nextPageToken,incompleteSearch,files(id,name,mimeType,size,sha256Checksum,trashed,capabilities(canDownload))")+"&pageSize=1000&supportsAllDrives=true&includeItemsFromAllDrives=true"+(cursor.Length==0?"":"&pageToken="+Uri.EscapeDataString(cursor));
          var value=await DriveJson(url,headers,cancel).ConfigureAwait(false);if(J.Bool(value,"incompleteSearch"))throw new InvalidDataException("Google Drive returned an incomplete search");
          var entries=J.List(J.Get(value,"files"));totalEntries+=entries.Length;if(totalEntries>5000)throw new InvalidDataException("Google Drive folder exceeds 5000 entries");
          foreach(var entry in entries){
            string name=J.Str(entry,"name"),id=DriveId(J.Str(entry,"id")),mime=J.Str(entry,"mimeType"),path=current.Item2+name;
            if(!RepositoryFiles.SafeRelative(name)||name.Contains("/")||!RepositoryFiles.SafeRelative(path)||!paths.Add(path))throw new InvalidDataException("Unsafe or duplicate Google Drive name");
            if(mime=="application/vnd.google-apps.folder"){
              if(current.Item3>=11)throw new InvalidDataException("Google Drive folder exceeds depth 12");queue.Enqueue(Tuple.Create(id,path+"/",current.Item3+1));
            }else{
              if(mime.StartsWith("application/vnd.google-apps.",StringComparison.Ordinal))throw new InvalidDataException("Google documents and shortcuts require export; choose a binary-only folder");
              string hash=J.Str(entry,"sha256Checksum");if(!Regex.IsMatch(hash,@"^[a-fA-F0-9]{64}$")||!J.Bool(J.Get(entry,"capabilities"),"canDownload"))throw new InvalidDataException("Google Drive file lacks download permission or a published SHA-256");
              long size=J.Num(entry,"size",-1);if(size<0||rows.Count>=MaxFiles)throw new InvalidDataException("Google Drive file size or listing limit");
              rows.Add(Row(path,api+"/"+id+"?alt=media&supportsAllDrives=true",size,headers,hash.ToLowerInvariant()));
            }
          }
          cursor=J.Str(value,"nextPageToken");if(cursor.Length>4096)throw new InvalidDataException("Oversized Google Drive page token");
        }while(cursor.Length>0);
      }
      return rows;
    }
  }
}
