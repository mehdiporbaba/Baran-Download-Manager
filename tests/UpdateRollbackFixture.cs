using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Collections.Generic;
using Baran;

class UpdateRollbackFixture {
  static void Assert(bool value,string message){if(!value)throw new Exception(message);}
  static void Refuse(Action action,string message){bool refused=false;try{action();}catch(InvalidDataException){refused=true;}catch(IOException){refused=true;}catch(UnauthorizedAccessException){refused=true;}Assert(refused,message);}
  static string App(string root,string name){string app=Path.Combine(root,name);Directory.CreateDirectory(Path.Combine(app,"ui"));File.WriteAllText(Path.Combine(app,"Baran Download Manager.exe"),"original application");File.WriteAllText(Path.Combine(app,"Uninstall.exe"),"original uninstaller");File.WriteAllText(Path.Combine(app,"bridge.js"),"original bridge");File.WriteAllText(Path.Combine(app,"ui","index.html"),"original UI");File.WriteAllText(Path.Combine(app,"owner-not-package.txt"),"personal owner bytes");return app;}
  static string FileAt(string app,string name){return Path.Combine(app,name);}
  static int Main(string[] args){try{Run(Path.GetFullPath(args[0]));return 0;}catch(Exception error){Console.Error.WriteLine(error);return 1;}}
  static void Run(string root){
    Directory.CreateDirectory(root);
    string app=App(root,"app");var snapshot=UpdateRollback.Prepare(app,Path.Combine(root,"backup"));
    Assert(J.Num(snapshot,"fileCount")==4,"Exact known package inventory includes the installed uninstaller");
    File.WriteAllText(FileAt(app,"Baran Download Manager.exe"),"failed new application");File.WriteAllText(FileAt(app,"Uninstall.exe"),"failed new uninstaller");File.WriteAllText(FileAt(app,"bridge.js"),"failed new bridge");File.Delete(Path.Combine(app,"ui","index.html"));
    File.WriteAllText(Path.Combine(app,"ui","new-owner-file.txt"),"new unrelated bytes");
    var restored=UpdateRollback.Restore(snapshot);
    Assert(J.Num(restored,"restored")==4,"Every original file restored");
    Assert(File.ReadAllText(FileAt(app,"Baran Download Manager.exe"))=="original application"&&File.ReadAllText(FileAt(app,"bridge.js"))=="original bridge"&&File.ReadAllText(Path.Combine(app,"ui","index.html"))=="original UI","Original hashes restored");
    Assert(File.ReadAllText(FileAt(app,"Uninstall.exe"))=="original uninstaller","Original NSIS uninstaller restored");
    Assert(File.ReadAllText(FileAt(app,"owner-not-package.txt"))=="personal owner bytes"&&File.ReadAllText(Path.Combine(app,"ui","new-owner-file.txt"))=="new unrelated bytes","Unknown and new-only files preserved");
    Assert(Directory.GetFiles(J.Str(restored,"preservedDirectory")).Select(File.ReadAllText).Contains("failed new application"),"Replaced installer bytes retained");
    Assert(Directory.GetFiles(J.Str(restored,"preservedDirectory")).Select(File.ReadAllText).Contains("failed new uninstaller"),"Replaced uninstaller bytes retained");
    Assert(File.ReadAllLines(J.Str(restored,"journal")).Length==4,"Each replace journaled before mutation");
    UpdateRollback.Restore(snapshot);Assert(File.ReadAllText(FileAt(app,"Baran Download Manager.exe"))=="original application","Restore is repeatable");
    string portable=App(root,"portable");File.Delete(FileAt(portable,"Uninstall.exe"));
    var portableSnapshot=UpdateRollback.Prepare(portable,Path.Combine(root,"portable-backup"));Assert(J.Num(portableSnapshot,"fileCount")==3,"Uninstaller is optional for portable packages");

    string interrupted=App(root,"interrupted");var interruption=UpdateRollback.Prepare(interrupted,Path.Combine(root,"interruption-backup"));
    File.WriteAllText(FileAt(interrupted,"Baran Download Manager.exe"),"new before interruption");File.WriteAllText(FileAt(interrupted,"bridge.js"),"locked new bridge");
    using(var locked=new FileStream(FileAt(interrupted,"bridge.js"),FileMode.Open,FileAccess.Read,FileShare.Read))Refuse(()=>UpdateRollback.Restore(interruption),"Locked target must stop restoration safely");
    Assert(File.ReadAllText(FileAt(interrupted,"Baran Download Manager.exe"))=="original application","Earlier atomic restore survives interruption");
    Assert(File.ReadAllText(FileAt(interrupted,"bridge.js"))=="locked new bridge","Locked current file was not deleted");
    UpdateRollback.Restore(interruption);Assert(File.ReadAllText(FileAt(interrupted,"bridge.js"))=="original bridge","Interrupted restore can retry from immutable checkpoint");

    string collision=App(root,"collision");var colliding=UpdateRollback.Prepare(collision,Path.Combine(root,"collision-backup"));
    File.WriteAllText(FileAt(collision,"Baran Download Manager.exe"),"before refused collision");File.Delete(FileAt(collision,"bridge.js"));Directory.CreateDirectory(FileAt(collision,"bridge.js"));File.WriteAllText(Path.Combine(collision,"bridge.js","owner.txt"),"keep directory owner");
    Refuse(()=>UpdateRollback.Restore(colliding),"Directory/file collision refused before first mutation");
    Assert(File.ReadAllText(FileAt(collision,"Baran Download Manager.exe"))=="before refused collision"&&File.ReadAllText(Path.Combine(collision,"bridge.js","owner.txt"))=="keep directory owner","Collision preserves all destination content");

    string corrupt=App(root,"corrupt");var corruptSnapshot=UpdateRollback.Prepare(corrupt,Path.Combine(root,"corrupt-backup"));
    File.WriteAllText(FileAt(corrupt,"Baran Download Manager.exe"),"not restored on tampering");File.WriteAllText(Path.Combine(J.Str(corruptSnapshot,"backupRoot"),"files","bridge.js"),"corrupt payload");
    Refuse(()=>UpdateRollback.Restore(corruptSnapshot),"Payload hashes validated before any restore");Assert(File.ReadAllText(FileAt(corrupt,"Baran Download Manager.exe"))=="not restored on tampering","Corrupt checkpoint causes no replacement");
    File.AppendAllText(J.Str(corruptSnapshot,"manifest")," ");Refuse(()=>UpdateRollback.Restore(corruptSnapshot),"Immutable manifest digest validated");
    Refuse(()=>UpdateRollback.Prepare(app,Path.Combine(app,"nested-backup")),"Nested checkpoint refused");
    Refuse(()=>UpdateRollback.Prepare(app,J.Str(snapshot,"backupRoot")),"Existing backup not overwritten");

    string oversized=App(root,"oversized");using(var file=new FileStream(FileAt(oversized,"Baran Download Manager.exe"),FileMode.Open,FileAccess.Write))file.SetLength(128L*1024*1024+1);
    Refuse(()=>UpdateRollback.Prepare(oversized,Path.Combine(root,"oversized-backup")),"Full application backup bounded to 128 MiB");
    string linked=App(root,"linked"),outside=Path.Combine(root,"outside");Directory.CreateDirectory(outside);File.WriteAllText(Path.Combine(outside,"private.txt"),"never traverse");
    string junction=Path.Combine(linked,"ui","foreign");
    using(var command=Process.Start(new ProcessStartInfo("cmd.exe","/d /c mklink /J "+J.Quote(junction)+" "+J.Quote(outside)){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true})){
      string output=command.StandardOutput.ReadToEnd()+command.StandardError.ReadToEnd();command.WaitForExit();Assert(command.ExitCode==0,"Junction fixture: "+output);
    }
    Refuse(()=>UpdateRollback.Prepare(linked,Path.Combine(root,"linked-backup")),"Reparse inventory refused before copy");Assert(File.ReadAllText(Path.Combine(outside,"private.txt"))=="never traverse","Outside owner file untouched");
    Directory.Delete(junction);
    Console.WriteLine("PASS update rollback: bounded application-only checkpoint, immutable hashes, atomic replacement, preserved displaced/unknown files, interrupted retry, collisions and reparse refusal");
  }
}
