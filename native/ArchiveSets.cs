using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Baran {
  // Scope by exact origin, destination, format and stem. Only completed,
  // task-owned contiguous sets are eligible; unknown siblings are not trusted.
  public sealed class ArchiveVolume {
    public string Family, Stem;
    public int Index;
    public bool Numbered;
    public static ArchiveVolume Parse(string name) {
      name=Path.GetFileName(name);
      var m=Regex.Match(name,@"^(.+)\.part([0-9]{1,5})\.rar$",RegexOptions.IgnoreCase);
      int n;
      if(m.Success&&Int32.TryParse(m.Groups[2].Value,out n)&&n>=1&&n<=10000)
        return new ArchiveVolume {Family="part-rar",Stem=m.Groups[1].Value,Index=n,Numbered=true};
      m=Regex.Match(name,@"^(.+)\.(zip|7z)\.([0-9]{3,5})$",RegexOptions.IgnoreCase);
      if(m.Success&&Int32.TryParse(m.Groups[3].Value,out n)&&n>=1&&n<=10000)
        return new ArchiveVolume {Family="split-"+m.Groups[2].Value.ToLowerInvariant(),Stem=m.Groups[1].Value,Index=n,Numbered=true};
      m=Regex.Match(name,@"^(.+)\.r([0-9]{2,3})$",RegexOptions.IgnoreCase);
      if(m.Success&&Int32.TryParse(m.Groups[2].Value,out n))
        return new ArchiveVolume {Family="old-rar",Stem=m.Groups[1].Value,Index=n+2,Numbered=true};
      m=Regex.Match(name,@"^(.+)\.z([0-9]{2,3})$",RegexOptions.IgnoreCase);
      if(m.Success&&Int32.TryParse(m.Groups[2].Value,out n)&&n>=1)
        return new ArchiveVolume {Family="span-zip",Stem=m.Groups[1].Value,Index=n,Numbered=true};
      string ext=Path.GetExtension(name).ToLowerInvariant();
      if(ext==".rar") return new ArchiveVolume {Family="old-rar",Stem=Path.GetFileNameWithoutExtension(name),Index=1};
      if(ext==".zip") return new ArchiveVolume {Family="span-zip",Stem=Path.GetFileNameWithoutExtension(name),Index=Int32.MaxValue};
      return null;
    }
    public string Key {get{return Family+"\u001f"+Stem;}}
  }
  public sealed class ArchiveSet {
    public DownloadRecord[] Rows;
    public string[] Files;
    public string First, Stamp;
    public long Size;
    sealed class Member {
      public DownloadRecord Row; public string File, Folder, Group; public ArchiveVolume Volume;
    }
    static Member ToMember(DownloadRecord row) {
      try {
        var d=row.Data;
        if(J.Str(d,"kind")!="http") return null;
        string file=J.Str(d,"filePath");
        if(file.Length==0)file=Path.Combine(J.Str(d,"dir"),J.Str(d,"fileName"));
        if(!Path.IsPathRooted(file))return null;
        file=Path.GetFullPath(file); string folder=Path.GetDirectoryName(file);
        if(!String.Equals(folder,Path.GetFullPath(J.Str(d,"dir")).TrimEnd(Path.DirectorySeparatorChar),StringComparison.OrdinalIgnoreCase)&&!String.Equals(folder,Path.GetFullPath(J.Str(d,"dir")),StringComparison.OrdinalIgnoreCase))return null;
        var volume=ArchiveVolume.Parse(file); if(volume==null)return null;
        return new Member {Row=row,File=file,Folder=folder,Volume=volume,Group=HostBudget.Origin(J.Str(d,"url"))+"\u001f"+folder+"\u001f"+volume.Key};
      }catch(Exception){return null;}
    }
    static string StampFor(string[] files,object settings) {
      var text=new StringBuilder();
      foreach(string file in files) {
        var info=new FileInfo(file);
        if(!info.Exists||(info.Attributes&FileAttributes.ReparsePoint)!=0)return "";
        text.Append(file).Append('\n').Append(info.Length).Append('\n').Append(info.LastWriteTimeUtc.Ticks).Append('\n');
      }
      string tool=ArchiveIntegrity.Tool(settings);
      text.Append(J.Bool(settings,"archiveTestEnabled",true)).Append('\n').Append(J.Num(settings,"archiveTestMaxMiB",4096)).Append('\n').Append(tool);
      if(tool.Length>0)text.Append('\n').Append(File.GetLastWriteTimeUtc(tool).Ticks);
      using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text.ToString()))).Replace("-","");
    }
    public bool Unchanged(object settings) {
      try{return StampFor(Files,settings)==Stamp;}catch{return false;}
    }
    public static ArchiveSet Next(IEnumerable<DownloadRecord> rows,object settings) {
      if(!J.Bool(settings,"archiveTestEnabled",true))return null;
      var members=rows.Select(ToMember).Where(x=>x!=null).ToArray();
      foreach(var group in members.GroupBy(x=>x.Group,StringComparer.OrdinalIgnoreCase)) {
        try {
          var ordered=group.OrderBy(x=>x.Volume.Index).ToArray();
          if(ordered.Length<2||!ordered.Any(x=>x.Volume.Numbered)||ordered.Length>10000||ordered.Any(x=>J.Str(x.Row.Data,"status")!="completed"))continue;
          if(ordered.Select(x=>x.Volume.Index).Distinct().Count()!=ordered.Length)continue;
          bool zip=ordered[0].Volume.Family=="span-zip"; int numbered=zip?ordered.Length-1:ordered.Length;
          if(zip&&ordered[ordered.Length-1].Volume.Index!=Int32.MaxValue)continue;
          if(Enumerable.Range(0,numbered).Any(i=>ordered[i].Volume.Index!=i+1))continue;
          string[] files=ordered.Select(x=>x.File).ToArray();
          var owned=new HashSet<string>(files,StringComparer.OrdinalIgnoreCase);
          if(owned.Count!=files.Length)continue;
          int inspected=0; bool conflict=false;
          foreach(string file in Directory.EnumerateFiles(ordered[0].Folder)) {
            if(++inspected>20000){conflict=true;break;}
            var vol=ArchiveVolume.Parse(file);
            if(vol!=null&&String.Equals(vol.Key,ordered[0].Volume.Key,StringComparison.OrdinalIgnoreCase)&&!owned.Contains(Path.GetFullPath(file))){conflict=true;break;}
          }
          if(conflict)continue;
          if(ordered.Any(x=>!File.Exists(x.File)||new FileInfo(x.File).Length!=J.Num(x.Row.Data,"size")))continue;
          long size=files.Sum(f=>new FileInfo(f).Length);
          string stamp=StampFor(files,settings);
          if(stamp.Length==0||ordered.All(x=>J.Str(x.Row.Data,"archiveGroupStamp")==stamp))continue;
          return new ArchiveSet {Rows=ordered.Select(x=>x.Row).ToArray(),Files=files,First=zip?files[files.Length-1]:files[0],Stamp=stamp,Size=size};
        }catch(IOException){}catch(UnauthorizedAccessException){}catch(ArgumentException){}catch(OverflowException){}
      }
      return null;
    }
  }
}
