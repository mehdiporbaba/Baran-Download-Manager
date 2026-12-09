using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Text;
using System.Text.RegularExpressions;

namespace Baran {
  public static class UpdatePackage {
    public static object Metadata(object value,string installed){
      var doc=J.Map(value);Version current,next;
      object schema=J.Get(doc,"schema"),size=J.Get(doc,"size");
      if(!(schema is int)||!(size is int||size is long))throw new InvalidDataException("Manifest schema and size must be integers");
      if(J.Str(doc,"format")!="baran-update"||J.Num(doc,"schema")!=1||doc.Keys.Any(k=>!new[]{"format","schema","version","fileName","sha256","size"}.Contains(k)))throw new InvalidDataException("Invalid signed update manifest");
      if(!Version.TryParse(installed,out current)||!Regex.IsMatch(J.Str(doc,"version"),@"^[0-9]+\.[0-9]+\.[0-9]+$")||!Version.TryParse(J.Str(doc,"version"),out next)||next.CompareTo(current)<=0)throw new InvalidDataException("Update version is not newer than the installed app");
      if(next.ToString(3)!=J.Str(doc,"version"))throw new InvalidDataException("Noncanonical update version");
      string name="Baran-Download-Manager-Native-Setup-"+next+"-x64.exe";
      if(J.Str(doc,"fileName")!=name||!Regex.IsMatch(J.Str(doc,"sha256"),"^[a-f0-9]{64}$")||J.Num(doc,"size")<1||J.Num(doc,"size")>512L*1024*1024)throw new InvalidDataException("Invalid signed installer metadata");
      return doc;
    }
    public static object Manifest(byte[] bytes,string signer,string installed){
      if(bytes==null||bytes.Length<1||bytes.Length>128*1024||!Regex.IsMatch(signer??"","^[a-f0-9]{64}$"))throw new InvalidDataException("Invalid signed manifest size or publisher");
      var cms=new SignedCms();cms.Decode(bytes);
      if(cms.Detached||cms.SignerInfos.Count!=1||cms.ContentInfo.Content.Length>32768)throw new CryptographicException("Expected one attached update manifest signature");
      cms.CheckSignature(true);
      var certificate=cms.SignerInfos[0].Certificate;
      if(certificate==null)throw new CryptographicException("Update signer certificate is missing");
      using(var sha=SHA256.Create())if(BitConverter.ToString(sha.ComputeHash(certificate.RawData)).Replace("-","").ToLowerInvariant()!=signer)throw new CryptographicException("Update manifest publisher differs from the trusted app");
      return Metadata(J.Decode(new UTF8Encoding(false,true).GetString(cms.ContentInfo.Content)),installed);
    }
    public static byte[] ReadManifest(string path){
      OrdinaryPath(path);
      using(var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
        if(input.Length<1||input.Length>128*1024)throw new InvalidDataException("Invalid signed manifest size");
        var bytes=new byte[(int)input.Length];int offset=0;
        while(offset<bytes.Length){int count=input.Read(bytes,offset,bytes.Length-offset);if(count==0)throw new EndOfStreamException("Truncated signed manifest");offset+=count;}
        return bytes;
      }
    }
    public static void CheckContent(Stream input,object metadata){
      if(!input.CanSeek||input.Length!=J.Num(metadata,"size"))throw new InvalidDataException("Installer length differs from its signed manifest");
      input.Position=0;string hash;
      using(var sha=SHA256.Create())hash=BitConverter.ToString(sha.ComputeHash(input)).Replace("-","").ToLowerInvariant();
      if(hash!=J.Str(metadata,"sha256"))throw new CryptographicException("Installer SHA-256 differs from its signed manifest");
      input.Position=0;
    }
    public static void OrdinaryPath(string path){
      path=Path.GetFullPath(path);
      for(string current=path;!String.IsNullOrEmpty(current);current=Path.GetDirectoryName(current)){
        if((File.GetAttributes(current)&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("An update path cannot use a link or reparse point");
        if(current==Path.GetPathRoot(current))break;
      }
    }
    public static object Verify(string installer,byte[] manifest,string trustedApp,string installed){
      OrdinaryPath(installer);OrdinaryPath(trustedApp);
      var app=ToolTrust.Inspect(trustedApp,true);string signer=J.Str(app,"certificateSha256");
      var meta=Manifest(manifest,signer,installed);
      if(Path.GetFileName(installer)!=J.Str(meta,"fileName"))throw new InvalidDataException("Installer filename differs from its signed manifest");
      using(var file=new FileStream(installer,FileMode.Open,FileAccess.Read,FileShare.Read)){
        CheckContent(file,meta);
        var binary=ToolTrust.Inspect(installer,true);
        if(J.Str(binary,"certificateSha256")!=signer)throw new CryptographicException("Installer publisher differs from the trusted app");
      }
      return J.Obj("metadata",meta,"publisher",J.Str(app,"publisher"),"certificateSha256",signer,"signatureVerified",true);
    }
    public static object Prepare(string source,byte[] manifest,string trustedApp,string installed,string profile){
      var verified=Verify(source,manifest,trustedApp,installed);
      string root=Path.Combine(profile,"updates");Directory.CreateDirectory(root);OrdinaryPath(root);
      string folder=Path.Combine(root,Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
      string destination=Path.Combine(folder,Path.GetFileName(source)),manifestPath=Path.Combine(folder,"manifest.p7s");
      try{
        using(var input=new FileStream(source,FileMode.Open,FileAccess.Read,FileShare.Read))
        using(var output=new FileStream(destination,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
          CheckContent(input,J.Get(verified,"metadata"));input.CopyTo(output);output.Flush(true);
        }
        using(var output=new FileStream(manifestPath,FileMode.CreateNew,FileAccess.Write,FileShare.None)){output.Write(manifest,0,manifest.Length);output.Flush(true);}
        Verify(destination,manifest,trustedApp,installed);
        return J.Obj("installer",destination,"manifest",manifestPath,"version",J.Str(J.Get(verified,"metadata"),"version"),"sha256",J.Str(J.Get(verified,"metadata"),"sha256"),"size",J.Num(J.Get(verified,"metadata"),"size"),"publisher",J.Str(verified,"publisher"),"certificateSha256",J.Str(verified,"certificateSha256"),"signatureVerified",true);
      }catch{try{File.Delete(destination);File.Delete(manifestPath);Directory.Delete(folder);}catch(IOException){}catch(UnauthorizedAccessException){}throw;}
    }
  }
}
