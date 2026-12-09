using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Baran {
  // A local, hash-checked checkpoint of application files. The updater verifies
  // publisher trust separately. User profiles and unknown root files are never
  // inventoried, removed or inferred to belong to an installer.
  public static class UpdateRollback {
    const long MaxBytes=128L*1024*1024;
    const int MaxFiles=4096,MaxManifest=2*1024*1024;
    static readonly string[] RootFiles={"Baran Download Manager.exe","baran-cli.exe","baran-update.exe","Uninstall.exe","HtmlAgilityPack.dll","Microsoft.Web.WebView2.Core.dll","Microsoft.Web.WebView2.WinForms.dll","WebView2Loader.dll","icon.ico","bridge.js","mobile.html","runtime-components.json"};
    static readonly string[] Folders={"ui","bin","native-host","extensions","licenses"};
    static string Root(string value){
      if(String.IsNullOrWhiteSpace(value)||!Path.IsPathRooted(value))throw new InvalidDataException("An absolute rollback root is required");
      string path=Path.GetFullPath(value).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);
      if(path.Length==0||path==Path.GetPathRoot(path).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar))throw new InvalidDataException("A drive root is not an application directory");return path;
    }
    static void Ordinary(string path){
      for(string current=Path.GetFullPath(path);!String.IsNullOrEmpty(current);current=Path.GetDirectoryName(current)){
        try{if((File.GetAttributes(current)&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("Rollback cannot traverse a link or reparse point");}
        catch(FileNotFoundException){}catch(DirectoryNotFoundException){}
        if(current==Path.GetPathRoot(current))break;
      }
    }
    static void Roots(string app,string backup){
      if(app.Equals(backup,StringComparison.OrdinalIgnoreCase)||app.StartsWith(backup+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)||backup.StartsWith(app+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Rollback backup must be outside the application directory");
      Ordinary(app);Ordinary(backup);
    }
    static bool Relative(string path){
      if(String.IsNullOrEmpty(path)||path.Length>240||path.IndexOf('\\')>=0||path.Any(c=>c<32||c==127||c==0x202e||c==0x202d))return false;
      var parts=path.Split('/');
      return parts.Length<=16&&parts.All(p=>p.Length>0&&p!="."&&p!=".."&&p==J.SafeName(p)&&!Regex.IsMatch(p,@"^(CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³]|CONIN\$|CONOUT\$)($|\.)",RegexOptions.IgnoreCase))&&(parts.Length==1?RootFiles.Contains(path,StringComparer.OrdinalIgnoreCase):Folders.Contains(parts[0],StringComparer.OrdinalIgnoreCase));
    }
    static string Under(string root,string relative){
      if(!Relative(relative))throw new InvalidDataException("Unexpected rollback inventory path");
      string path=Path.GetFullPath(Path.Combine(root,relative.Replace('/',Path.DirectorySeparatorChar)));
      if(!path.StartsWith(root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Rollback path escaped its root");Ordinary(path);return path;
    }
    static string Hash(Stream stream){using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","").ToLowerInvariant();}
    static string HashFile(string path){Ordinary(path);using(var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))return Hash(input);}
    static void Folder(string path){Ordinary(path);Directory.CreateDirectory(path);Ordinary(path);}
    static void InspectDestination(string path){
      Ordinary(path);if(Directory.Exists(path))throw new IOException("A directory occupies an application file path");
      for(string parent=Path.GetDirectoryName(path);!String.IsNullOrEmpty(parent);parent=Path.GetDirectoryName(parent))if(File.Exists(parent))throw new IOException("A file occupies an application directory");
    }
    static void Copy(string source,string destination,long length,string hash){
      Ordinary(source);Ordinary(destination);Folder(Path.GetDirectoryName(destination));
      using(var input=new FileStream(source,FileMode.Open,FileAccess.Read,FileShare.Read)){
        if(input.Length!=length)throw new InvalidDataException("Rollback source length changed");
        using(var output=new FileStream(destination,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
          var buffer=new byte[65536];long copied=0;int n;
          while((n=input.Read(buffer,0,buffer.Length))>0){copied+=n;if(copied>length)throw new InvalidDataException("Rollback source grew");output.Write(buffer,0,n);}if(copied!=length)throw new EndOfStreamException();output.Flush(true);
        }
      }
      if(HashFile(destination)!=hash)throw new InvalidDataException("Rollback copy SHA-256 mismatch");
    }
    static List<string> Inventory(string app){
      var files=new List<string>();var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);int visited=0;
      Action<string> add=relative=>{if(!Relative(relative)||!names.Add(relative)||files.Count>=MaxFiles)throw new InvalidDataException("Invalid or oversized rollback inventory");string path=Under(app,relative);if(Directory.Exists(path))throw new InvalidDataException("Application file is a directory");files.Add(relative);};
      foreach(string name in RootFiles){string path=Path.Combine(app,name);Ordinary(path);if(Directory.Exists(path))throw new InvalidDataException("Application file is a directory");if(File.Exists(path))add(name);}
      var queue=new Queue<string>();foreach(string folder in Folders){string path=Path.Combine(app,folder);Ordinary(path);if(File.Exists(path))throw new InvalidDataException("Application directory is a file");if(Directory.Exists(path))queue.Enqueue(folder);}
      while(queue.Count>0){
        string directory=queue.Dequeue();
        foreach(string entry in Directory.EnumerateFileSystemEntries(Path.Combine(app,directory.Replace('/',Path.DirectorySeparatorChar)))){
          if(++visited>8192)throw new InvalidDataException("Rollback inventory exceeds its entry limit");Ordinary(entry);
          string relative=directory+"/"+Path.GetFileName(entry);if(!Relative(relative))throw new InvalidDataException("Unsafe application inventory path");
          if(Directory.Exists(entry))queue.Enqueue(relative);else add(relative);
        }
      }
      if(!files.Contains("Baran Download Manager.exe",StringComparer.OrdinalIgnoreCase))throw new InvalidDataException("Installed application is missing");return files.OrderBy(x=>x,StringComparer.OrdinalIgnoreCase).ToList();
    }
    public static object Prepare(string appRoot,string backupRoot){
      string app=Root(appRoot),backup=Root(backupRoot);Roots(app,backup);
      if(!Directory.Exists(app)||Directory.Exists(backup)||File.Exists(backup))throw new InvalidDataException("Use an existing application and a fresh rollback backup directory");
      var paths=Inventory(app);var rows=new List<object>();long total=0;
      foreach(string relative in paths){string path=Under(app,relative);long length;string hash;using(var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){length=input.Length;total=checked(total+length);if(length<0||total>MaxBytes)throw new InvalidDataException("Application backup exceeds 128 MiB");hash=Hash(input);}rows.Add(J.Obj("path",relative,"size",length,"sha256",hash));}
      Folder(backup);string payload=Path.Combine(backup,"files");Folder(payload);
      foreach(var row in rows)Copy(Under(app,J.Str(row,"path")),Under(payload,J.Str(row,"path")),J.Num(row,"size"),J.Str(row,"sha256"));
      string manifest=Path.Combine(backup,"manifest.json");
      byte[] content=new UTF8Encoding(false).GetBytes(J.Encode(J.Obj("format","baran-local-rollback","schema",1,"appRoot",app,"backupRoot",backup,"totalBytes",total,"files",rows.ToArray())));
      if(content.Length>MaxManifest)throw new InvalidDataException("Rollback manifest exceeds 2 MiB");
      using(var output=new FileStream(manifest,FileMode.CreateNew,FileAccess.Write,FileShare.None)){output.Write(content,0,content.Length);output.Flush(true);}
      return J.Obj("appRoot",app,"backupRoot",backup,"manifest",manifest,"manifestSha256",HashFile(manifest),"fileCount",rows.Count,"totalBytes",total);
    }
    public static object Snapshot(string appRoot,string ownedBackupRoot){return Prepare(appRoot,ownedBackupRoot);}
    static object[] Read(object snapshot,string app,string backup){
      string path=Path.Combine(backup,"manifest.json");
      if(J.Str(snapshot,"manifest")!=path||!Regex.IsMatch(J.Str(snapshot,"manifestSha256"),"^[a-f0-9]{64}$"))throw new InvalidDataException("Invalid local rollback checkpoint");Ordinary(path);
      object manifest;using(var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
        if(input.Length<1||input.Length>MaxManifest||Hash(input)!=J.Str(snapshot,"manifestSha256"))throw new InvalidDataException("Rollback manifest changed");input.Position=0;using(var text=new StreamReader(input,new UTF8Encoding(false,true)))manifest=J.Decode(text.ReadToEnd());
      }
      if(J.Str(manifest,"format")!="baran-local-rollback"||J.Num(manifest,"schema")!=1||J.Str(manifest,"appRoot")!=app||J.Str(manifest,"backupRoot")!=backup)throw new InvalidDataException("Rollback manifest belongs to another application");
      var rows=J.List(J.Get(manifest,"files"));if(rows.Length==0||rows.Length>MaxFiles||rows.Length!=J.Num(snapshot,"fileCount"))throw new InvalidDataException("Invalid rollback file count");
      var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);long total=0;
      foreach(var row in rows){string relative=J.Str(row,"path"),hash=J.Str(row,"sha256");long size=J.Num(row,"size",-1);if(!Relative(relative)||!names.Add(relative)||size<0||size>MaxBytes||!Regex.IsMatch(hash,"^[a-f0-9]{64}$"))throw new InvalidDataException("Invalid rollback file entry");total=checked(total+size);if(total>MaxBytes)throw new InvalidDataException("Rollback exceeds 128 MiB");}
      if(total!=J.Num(manifest,"totalBytes")||total!=J.Num(snapshot,"totalBytes")||!names.Contains("Baran Download Manager.exe"))throw new InvalidDataException("Rollback totals differ");
      foreach(string name in names){var parts=name.Split('/');for(int i=1;i<parts.Length;i++)if(names.Contains(String.Join("/",parts.Take(i))))throw new InvalidDataException("Rollback file/directory collision");}
      return rows;
    }
    static void Fallback(string staged,string target,string displaced){
      File.Move(target,displaced);
      try{File.Move(staged,target);}
      catch{if(!File.Exists(target)&&!Directory.Exists(target)&&File.Exists(displaced))File.Move(displaced,target);throw;}
    }
    static void Publish(string staged,string target,string displaced){
      if(File.Exists(displaced)||Directory.Exists(displaced))throw new IOException("Rollback preservation path is occupied");
      if(!File.Exists(target)){File.Move(staged,target);return;}
      try{File.Replace(staged,target,displaced);}
      catch(PlatformNotSupportedException){Fallback(staged,target,displaced);}
      catch(IOException error){int code=Marshal.GetHRForException(error)&65535;if(code!=1&&code!=50)throw;Fallback(staged,target,displaced);}
    }
    public static object Restore(object snapshot){
      string app=Root(J.Str(snapshot,"appRoot")),backup=Root(J.Str(snapshot,"backupRoot"));Roots(app,backup);
      var rows=Read(snapshot,app,backup);string payload=Path.Combine(backup,"files");
      // Check every payload and every destination before the first replacement.
      foreach(var row in rows){string saved=Under(payload,J.Str(row,"path"));using(var input=new FileStream(saved,FileMode.Open,FileAccess.Read,FileShare.Read)){if(input.Length!=J.Num(row,"size")||Hash(input)!=J.Str(row,"sha256"))throw new InvalidDataException("Rollback payload changed");}InspectDestination(Under(app,J.Str(row,"path")));}
      string id=Guid.NewGuid().ToString("N"),preserved=Path.Combine(app,".baran-rollback-preserved-"+id),journal=Path.Combine(backup,"restore-"+id+".jsonl");
      if(Directory.Exists(preserved)||File.Exists(preserved))throw new IOException("Rollback preservation directory already exists");Folder(preserved);int restored=0;
      using(var log=new FileStream(journal,FileMode.CreateNew,FileAccess.Write,FileShare.Read)){
        foreach(var row in rows){
          string relative=J.Str(row,"path"),target=Under(app,relative),saved=Under(payload,relative),temporary=target+".baran-restore-"+id,displaced=Path.Combine(preserved,restored.ToString()+".previous");
          InspectDestination(target);Copy(saved,temporary,J.Num(row,"size"),J.Str(row,"sha256"));
          byte[] line=Encoding.UTF8.GetBytes(J.Encode(J.Obj("path",relative,"previous",displaced,"staged",temporary))+"\n");log.Write(line,0,line.Length);log.Flush(true);
          try{Ordinary(target);Ordinary(temporary);Ordinary(displaced);Publish(temporary,target,displaced);restored++;}
          finally{if(File.Exists(temporary)){Ordinary(temporary);File.Delete(temporary);}}
        }
      }
      foreach(var row in rows)if(HashFile(Under(app,J.Str(row,"path")))!=J.Str(row,"sha256"))throw new InvalidDataException("Restored application verification failed");
      return J.Obj("restored",restored,"preservedDirectory",preserved,"journal",journal,"manifest",J.Str(snapshot,"manifest"));
    }
  }
}
