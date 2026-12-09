using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Baran {
  public static class ToolTrust {
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct FileInfo {
      public uint size;
      [MarshalAs(UnmanagedType.LPWStr)]public string path;
      public IntPtr file,knownSubject;
    }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct TrustData {
      public uint size;public IntPtr policy,sip;
      public uint ui,revocation,choice;public IntPtr file;
      public uint action;public IntPtr state,url;
      public uint flags,context;public IntPtr signatureSettings;
    }
    [DllImport("wintrust.dll",ExactSpelling=true,CharSet=CharSet.Unicode)]
    static extern int WinVerifyTrust(IntPtr window,ref Guid action,ref TrustData data);

    // HTTPS release provenance plus SHA-256 is mandatory in ToolInstaller.
    // Authenticode is independently checked here: an invalid signature is
    // never treated as an unsigned file. Some upstreams do not sign builds.
    public static object Inspect(string path,bool required){
      path=Path.GetFullPath(path);
      if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("Tool executable cannot be a reparse point");
      var file=new FileInfo{size=(uint)Marshal.SizeOf(typeof(FileInfo)),path=path};
      IntPtr pointer=Marshal.AllocHGlobal(Marshal.SizeOf(typeof(FileInfo)));
      var action=new Guid("00aac56b-cd44-11d0-8cc2-00c04fc295ee");
      var trust=new TrustData{size=(uint)Marshal.SizeOf(typeof(TrustData)),ui=2,choice=1,file=pointer,action=1,flags=0x1000|0x80|0x2000};
      try{
        Marshal.StructureToPtr(file,pointer,false);
        int result=WinVerifyTrust(new IntPtr(-1),ref action,ref trust);
        if(result==unchecked((int)0x800B0100)){
          if(required)throw new CryptographicException("The official helper is unsigned; the required publisher signature is missing");
          return J.Obj("status","unsigned-sha256","publisher","","certificateSha256","");
        }
        if(result!=0)throw new CryptographicException("Windows could not verify the helper's publisher signature; installation was stopped");
        using(var certificate=new X509Certificate2(X509Certificate.CreateFromSignedFile(path)))
        using(var sha=SHA256.Create())
          return J.Obj("status","trusted-authenticode","publisher",certificate.GetNameInfo(X509NameType.SimpleName,false),"certificateSha256",BitConverter.ToString(sha.ComputeHash(certificate.RawData)).Replace("-","").ToLowerInvariant());
      }finally{
        trust.action=2;try{WinVerifyTrust(new IntPtr(-1),ref action,ref trust);}finally{Marshal.DestroyStructure(pointer,typeof(FileInfo));Marshal.FreeHGlobal(pointer);}
      }
    }
  }
}
