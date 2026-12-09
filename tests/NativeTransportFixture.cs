using System;
using System.IO;
using System.Linq;
using Baran;

class NativeTransportFixture {
  static void Assert(bool value,string message){if(!value)throw new Exception(message);}
  static void Reject(Action action,string message){bool refused=false;try{action();}catch(ArgumentException){refused=true;}catch(InvalidDataException){refused=true;}catch(IOException){refused=true;}Assert(refused,message);}
  static int Main(string[] args){try{Run(args[0]);return 0;}catch(Exception error){Console.Error.WriteLine(error);return 1;}}
  static void Run(string root){
    Directory.CreateDirectory(root);
    string revision=new string('a',40),first="https://huggingface.co/api/models/owner/model/tree/"+revision+"?recursive=true&expand=false";
    string next=first+"&cursor=eyJuZXh0IjoxfQ%3D%3D";
    Assert(RepositoryFiles.NextPage(first,"<"+next+">; rel=\"next\"")==next,"Follow same immutable revision");
    Assert(RepositoryFiles.NextPage(first,null)==null,"Final pagination page");
    foreach(string invalid in new[]{
      "<https://attacker.invalid/steal?recursive=true&expand=false&cursor=x>; rel=\"next\"",
      "<"+next.Replace(revision,new string('b',40))+">; rel=\"next\"",
      "<"+next.Replace("recursive=true","recursive=false")+">; rel=\"next\"",
      "<"+next+"&cursor=again>; rel=\"next\"",
      "<"+next+"#fragment>; rel=\"next\"",
      "<"+next+">; rel=\"next\", <"+next+">; rel=\"next\"",
      "not a link header"})Reject(()=>RepositoryFiles.NextPage(first,invalid),"Reject unsafe cursor: "+invalid);
    var folder=new Uri("https://example.com/folder/");
    Assert(FolderFiles.Relative(folder,new Uri("https://example.com/folder/sub/a%20b.bin"))=="sub/a b.bin","Relative escaped folder path");
    Reject(()=>FolderFiles.Relative(folder,new Uri("https://example.com/folder-neighbor/a.bin")),"Folder boundary");
    foreach(string invalid in new[]{"a%5cb.bin","a%5Cb.bin","a%2fb.bin","a%2Fb.bin","a\\b.bin"})
      Reject(()=>FolderFiles.Relative(folder,new Uri("https://example.com/folder/"+invalid)),"Encoded or normalized path separator");
    Assert(FolderFiles.Relative(folder,new Uri("https://example.com/folder/a%255cb.bin"))=="a%5cb.bin","Literal percent spelling is decoded only once");
    Reject(()=>FolderFiles.Relative(folder,new Uri("https://example.com/folder/CON.txt")),"Reserved Windows name");
    Assert(Torrents.FileIndices(new object[]{2,0,2}).SequenceEqual(new[]{0,2}),"Distinct zero-based file indices");
    foreach(object invalid in new object[]{new object[]{-1},new object[]{1.5},new object[]{"2x"},"1,2"})Reject(()=>Torrents.FileIndices(invalid),"Invalid file selection");
    Assert(Torrents.SeedMinutes(J.Obj("seedMinutes",60),J.Obj())==60,"Bounded seed minutes");
    Reject(()=>Torrents.SeedMinutes(J.Obj("seedMinutes","invalid"),J.Obj()),"Malformed duration is not coerced to zero");
    Reject(()=>Torrents.SeedRatio(J.Obj("seedRatioPercent",-1),J.Obj()),"Negative ratio");
    Assert(Torrents.Trackers(new object[]{"https://example.com/announce","udp://example.com:1337/announce","https://example.com/announce"}).Length==2,"Explicit tracker list deduplicated");
    foreach(string invalid in new[]{"file:///secret","https://user:pass@example.com/announce","https://example.com/a,b","https://example.com/a\r\nX: y","udp://example.com/announce"})Reject(()=>Torrents.Trackers(new object[]{invalid}),"Invalid tracker");
    var metadata=J.Obj("files",new object[]{J.Obj("index",1,"path",Path.Combine(root,"first.bin")),J.Obj("index",2,"path",Path.Combine(root,"nested","second.bin"))});
    Torrents.ValidateFiles(metadata,root,new[]{1});
    Reject(()=>Torrents.ValidateFiles(metadata,root,new[]{2}),"Out-of-range selection rejected before data starts");
    Reject(()=>Torrents.ValidateFiles(J.Obj("files",new object[]{J.Obj("index",1,"path",Path.GetFullPath(Path.Combine(root,"..","escape.bin")))}),root,new int[0]),"Torrent path escaped destination");
    Reject(()=>Torrents.ValidateFiles(J.Obj("files",new object[]{J.Obj("index",1,"path",Path.Combine(root,"same.bin")),J.Obj("index",2,"path",Path.Combine(root,"SAME.bin"))}),root,new int[0]),"Case collision");
    string ownerPath=Path.Combine(root,"owner.bin");File.WriteAllText(ownerPath,"Do not overwrite");
    var existing=J.Obj("infoHash",revision,"files",new object[]{J.Obj("index",1,"path",ownerPath)});
    Reject(()=>Torrents.ValidateExistingFiles(existing,J.Obj()),"Pre-existing files are not torrent resume data");
    Assert(File.ReadAllText(ownerPath)=="Do not overwrite","Owner file preserved");
    Torrents.ValidateExistingFiles(existing,J.Obj("infoHash",revision,"files",new object[]{J.Obj("path",ownerPath,"selected",true)}));
    Reject(()=>Torrents.ValidateExistingFiles(existing,J.Obj("infoHash",new string('b',40),"files",new object[]{J.Obj("path",ownerPath,"selected",true)})),"Resume ownership is bound to the same torrent");
    Reject(()=>Torrents.ValidateExistingFiles(existing,J.Obj("infoHash",revision,"files",new object[]{J.Obj("path",ownerPath,"selected",false,"downloaded",0)})),"Unselected uncreated files are not owned");
    Console.WriteLine("PASS native transport: immutable pagination boundaries, folder path parsing, exact torrent file selection and explicit tracker/seed controls");
  }
}
