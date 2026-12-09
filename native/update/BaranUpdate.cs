using System;
using System.Diagnostics;
using System.IO;
using Baran;

class BaranUpdate {
  // This helper never accepts installer switches or downloads anything.
  // Both binaries and the attached manifest must share its trusted signer.
  static int Main(string[] args){
    try{
      if(args.Length!=4)return 2;
      int parent;if(!Int32.TryParse(args[0],out parent)||parent<=0)return 2;
      string installer=Path.GetFullPath(args[1]),manifest=Path.GetFullPath(args[2]),app=Path.GetFullPath(args[3]);
      string version=System.Reflection.Assembly.GetExecutingAssembly().GetName().Version.ToString();
      if(Path.GetDirectoryName(installer)!=Path.GetDirectoryName(manifest)||Path.GetFileName(manifest)!="manifest.p7s"||new FileInfo(manifest).Length>128*1024)return 2;
      string own=System.Reflection.Assembly.GetExecutingAssembly().Location;
      if(J.Str(ToolTrust.Inspect(own,true),"certificateSha256")!=J.Str(ToolTrust.Inspect(app,true),"certificateSha256"))return 3;
      try{using(var process=Process.GetProcessById(parent)){
        if(!String.Equals(Path.GetFullPath(process.MainModule.FileName),app,StringComparison.OrdinalIgnoreCase))return 3;
        if(!process.WaitForExit(60000))return 4;
      }}catch(ArgumentException){}
      using(var locked=new FileStream(installer,FileMode.Open,FileAccess.Read,FileShare.Read)){
        UpdatePackage.Verify(installer,UpdatePackage.ReadManifest(manifest),app,version);
        Process.Start(new ProcessStartInfo(installer){UseShellExecute=true,WorkingDirectory=Path.GetDirectoryName(installer)});
      }
      return 0;
    }catch(Exception){return 1;}
  }
}
