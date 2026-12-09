using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Baran {
  // First explicit matching rule. HTTP(S) only; never replace a manual
  // destination unless the caller has opted in for this particular task.
  public sealed class DestinationRule {
    public string Id,Label,Host,Extension,Folder;
    public bool Enabled;
    public object Export(){return J.Obj("id",Id,"label",Label,"host",Host,"extension",Extension,"folder",Folder,"enabled",Enabled);}
    public static DestinationRule Parse(object row){
      string id=J.Str(row,"id"),label=J.Str(row,"label").Trim(),host=J.Str(row,"host").Trim().ToLowerInvariant(),extension=J.Str(row,"extension").Trim().ToLowerInvariant(),folder=J.Str(row,"folder").Trim();
      if(!Regex.IsMatch(id,@"^[A-Za-z0-9_-]{1,48}$")||label.Length==0||label.Length>80||label.Any(char.IsControl)||host.Length>253||(host.Length==0&&extension.Length==0))throw new ArgumentException("Invalid destination rule; choose an exact host or extension");
      if(host.Length>0&&(Uri.CheckHostName(host)==UriHostNameType.Unknown||host.Contains(":")||host.Contains("/")||host.Contains("*")))throw new ArgumentException("Use an exact DNS hostname or IPv4 address");
      if(extension.Length>0&&!Regex.IsMatch(extension,@"^\.[a-z0-9]{1,16}$"))throw new ArgumentException("Use one extension such as .zip");
      if(!Regex.IsMatch(folder,@"^[A-Za-z]:[\\/]")||folder.Length>220||folder.Skip(2).Any(c=>c<32||"<>:\"|?*".Contains(c)))throw new ArgumentException("Choose a local absolute destination folder");
      folder=Path.GetFullPath(folder);
      if(folder.TrimEnd('\\')==Path.GetPathRoot(folder).TrimEnd('\\'))throw new ArgumentException("Choose a folder rather than the drive root");
      return new DestinationRule{Id=id,Label=label,Host=host,Extension=extension,Folder=folder,Enabled=J.Bool(row,"enabled",true)};
    }
    public static DestinationRule[] ParseAll(object raw){
      if(!(raw is object[])&&!(raw is System.Collections.ArrayList))throw new ArgumentException("Expected destination rules");
      var values=J.List(raw);if(values.Length>64)throw new ArgumentException("At most 64 destination rules");
      var rules=values.Select(Parse).ToArray();
      if(rules.Select(r=>r.Id).Distinct().Count()!=rules.Length)throw new ArgumentException("Duplicate destination rule ID");
      return rules;
    }
    public static DestinationRule Match(object settings,string url,string file){
      Uri uri;if(!Uri.TryCreate(url,UriKind.Absolute,out uri)||(uri.Scheme!="http"&&uri.Scheme!="https"))return null;
      string ext=Path.GetExtension(file);
      return ParseAll(J.Get(settings,"destinationRules",new object[0])).FirstOrDefault(r=>r.Enabled&&(r.Host.Length==0||uri.IdnHost.Equals(r.Host,StringComparison.OrdinalIgnoreCase))&&(r.Extension.Length==0||ext.Equals(r.Extension,StringComparison.OrdinalIgnoreCase)));
    }
    public static void CheckFolder(string path){
      for(var d=new DirectoryInfo(path);d!=null;d=d.Parent)
        if(d.Exists&&(d.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("Destination rule cannot traverse a reparse point");
    }
  }
}
