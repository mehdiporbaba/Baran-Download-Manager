using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Baran {
  public static class MediaOutput {
    static readonly object publishGate=new object();
    static readonly string[] media={".mp4",".mkv",".webm",".mp3",".m4a",".opus",".wav",".flac",".aac",".ogg",".mov",".avi",".ts",".m4v"};
    static readonly string[] sidecars={".srt",".vtt",".ass",".lrc",".ttml",".srv1",".srv2",".srv3",".json3",".xml",".jpg",".jpeg",".png",".webp"};
    public static string Prepare(object task){
      string id=J.Str(task,"id"),directory=Path.GetFullPath(J.Str(task,"dir"));
      if(!System.Text.RegularExpressions.Regex.IsMatch(id,"^[a-f0-9]{32}$"))throw new InvalidDataException("Invalid media task identity");
      DestinationRule.CheckFolder(directory);
      string stage=Path.Combine(directory,".baran-media-"+id),marker=Path.Combine(stage,"owner.json");
      if(Directory.Exists(stage)){
        DestinationRule.CheckFolder(stage);
        if(!File.Exists(marker)||(File.GetAttributes(marker)&FileAttributes.ReparsePoint)!=0||J.Str(J.Decode(File.ReadAllText(marker)),"id")!=id)throw new IOException("Media staging folder is not owned by this task");
      }else{
        Directory.CreateDirectory(stage);DestinationRule.CheckFolder(stage);J.Atomic(marker,J.Obj("version",1,"id",id));
      }
      return stage;
    }
    public static string Publish(string stage,string resultPath,string directory){
      stage=Path.GetFullPath(stage);directory=Path.GetFullPath(directory);resultPath=Path.GetFullPath(resultPath);
      DestinationRule.CheckFolder(stage);DestinationRule.CheckFolder(directory);
      if(!Path.GetDirectoryName(resultPath).Equals(stage,StringComparison.OrdinalIgnoreCase)||!File.Exists(resultPath)||(File.GetAttributes(resultPath)&FileAttributes.ReparsePoint)!=0||new FileInfo(resultPath).Length<=0)throw new InvalidDataException("The media helper did not produce a valid task-owned file");
      string extension=Path.GetExtension(resultPath).ToLowerInvariant(),stem=Path.GetFileNameWithoutExtension(resultPath);
      if(!media.Contains(extension))throw new InvalidDataException("The media helper returned an unsupported output type");
      var outputs=Directory.GetFiles(stage).Where(file=>!file.Equals(resultPath,StringComparison.OrdinalIgnoreCase)&&Path.GetFileName(file).StartsWith(stem+".",StringComparison.OrdinalIgnoreCase)&&sidecars.Contains(Path.GetExtension(file).ToLowerInvariant())).ToList();
      if(outputs.Count>100)throw new InvalidDataException("Media sidecar limit exceeded");
      outputs.Add(resultPath); // The main file is visible only after its sidecars.
      foreach(string file in outputs)if((File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("Media outputs cannot be reparse points");
      lock(publishGate){
        for(int suffix=0;suffix<10000;suffix++){
          string name=stem+(suffix==0?"":" ("+suffix+")");
          var targets=outputs.Select(file=>Path.Combine(directory,name+Path.GetFileName(file).Substring(stem.Length))).ToArray();
          if(targets.Any(path=>File.Exists(path)||Directory.Exists(path)))continue;
          var moved=new List<int>();
          try{
            for(int i=0;i<outputs.Count;i++){InternetMark.Apply(outputs[i]);File.Move(outputs[i],targets[i]);moved.Add(i);}
            // Only our marker is removed; unknown helper files are preserved.
            try{if(Directory.GetFiles(stage).Length==1&&File.Exists(Path.Combine(stage,"owner.json"))&&Directory.GetDirectories(stage).Length==0){File.Delete(Path.Combine(stage,"owner.json"));Directory.Delete(stage);}}catch(IOException){}catch(UnauthorizedAccessException){}
            return targets[targets.Length-1];
          }catch(IOException){
            foreach(int i in moved.AsEnumerable().Reverse())if(!File.Exists(outputs[i]))File.Move(targets[i],outputs[i]);
            if(targets.Any(path=>File.Exists(path)||Directory.Exists(path)))continue;
            throw;
          }
        }
      }
      throw new IOException("Cannot find an unused media output name");
    }
  }
}
