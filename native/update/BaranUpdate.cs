using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Baran;

class BaranUpdate {
  [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int MessageBox(IntPtr owner,string text,string title,uint flags);
  static bool Running(string app){
    foreach(var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(app)))using(process){
      try{if(String.Equals(Path.GetFullPath(process.MainModule.FileName),app,StringComparison.OrdinalIgnoreCase))return true;}
      catch(System.ComponentModel.Win32Exception){return true;}catch(InvalidOperationException){}
    }
    return false;
  }
  static void RestoreRegisteredVersion(string app,string version){
    using(var key=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\BaranDownloadManagerNative",true)){
      if(key==null)return;string location=Convert.ToString(key.GetValue("InstallLocation",""));
      if(!String.IsNullOrEmpty(location)&&String.Equals(Path.GetFullPath(location).TrimEnd(Path.DirectorySeparatorChar),Path.GetDirectoryName(app).TrimEnd(Path.DirectorySeparatorChar),StringComparison.OrdinalIgnoreCase))key.SetValue("DisplayVersion",new Version(version).ToString(3),Microsoft.Win32.RegistryValueKind.String);
    }
  }
  // This helper never accepts installer switches or downloads anything.
  // Both binaries and the attached manifest must share its trusted signer.
  static int Main(string[] args){
    try{
      if(args.Length!=4)return 2;
      int parent;if(!Int32.TryParse(args[0],out parent)||parent<=0)return 2;
      string installer=Path.GetFullPath(args[1]),manifest=Path.GetFullPath(args[2]),app=Path.GetFullPath(args[3]);
      string version=System.Reflection.AssemblyName.GetAssemblyName(app).Version.ToString();
      if(Path.GetDirectoryName(installer)!=Path.GetDirectoryName(manifest)||Path.GetFileName(manifest)!="manifest.p7s"||new FileInfo(manifest).Length>128*1024)return 2;
      string own=System.Reflection.Assembly.GetExecutingAssembly().Location;
      if(J.Str(ToolTrust.Inspect(own,true),"certificateSha256")!=J.Str(ToolTrust.Inspect(app,true),"certificateSha256"))return 3;
      try{using(var process=Process.GetProcessById(parent)){
        if(!String.Equals(Path.GetFullPath(process.MainModule.FileName),app,StringComparison.OrdinalIgnoreCase))return 3;
        if(!process.WaitForExit(60000))return 4;
      }}catch(ArgumentException){}
      using(var locked=new FileStream(installer,FileMode.Open,FileAccess.Read,FileShare.Read)){
        object verified,snapshot;
        using(var appLock=new FileStream(app,FileMode.Open,FileAccess.Read,FileShare.Read)){
          version=System.Reflection.AssemblyName.GetAssemblyName(app).Version.ToString();
          verified=UpdatePackage.Verify(installer,UpdatePackage.ReadManifest(manifest),app,version);
          if(Running(app))throw new InvalidOperationException("Close Baran before installing the update.");
          snapshot=UpdateRollback.Prepare(Path.GetDirectoryName(app),Path.Combine(Path.GetDirectoryName(installer),"rollback"));
        }
        try{
          // NSIS requires /D to be the last argument, without quoting the
          // directory even when it contains spaces. The update page keeps
          // this verified installation target fixed.
          using(var setup=Process.Start(new ProcessStartInfo(installer,"/BARANUPDATE /D="+Path.GetDirectoryName(app)){UseShellExecute=true,WorkingDirectory=Path.GetDirectoryName(installer)})){
            if(setup==null)throw new IOException("Setup could not be started.");setup.WaitForExit();
            if(setup.ExitCode!=0)throw new IOException("Setup did not complete successfully.");
          }
          if(J.Str(ToolTrust.Inspect(app,true),"certificateSha256")!=J.Str(verified,"certificateSha256")||System.Reflection.AssemblyName.GetAssemblyName(app).Version.ToString(3)!=J.Str(J.Get(verified,"metadata"),"version"))throw new InvalidDataException("The installed application does not match the verified release.");
        }catch(Exception error){
          if(Running(app))throw new InvalidOperationException("The update could not be verified and Baran is running. Close it before recovering the preserved backup at "+J.Str(snapshot,"backupRoot")+". "+error.Message);
          try{UpdateRollback.Restore(snapshot);RestoreRegisteredVersion(app,version);}
          catch(Exception restoreError){throw new IOException("The update failed; its backup is preserved at "+J.Str(snapshot,"backupRoot")+". Recovery could not finish: "+restoreError.Message);}
          throw new IOException("The update did not finish. Previous application files were restored and your profile was preserved. "+error.Message);
        }
      }
      return 0;
    }catch(Exception error){MessageBox(IntPtr.Zero,error.Message,"Baran update",0x10);return 1;}
  }
}
