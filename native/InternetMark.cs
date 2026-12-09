using System;
using System.IO;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;

namespace Baran {
  // Do not write a source URL or Referer to the ADS: signed links can carry
  // account credentials. This is Windows provenance, not a malware verdict.
  public static class InternetMark {
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern SafeFileHandle CreateFileW(string path,uint access,uint share,IntPtr security,uint creation,uint flags,IntPtr template);
    static object Policy(RegistryKey root) {
      using(var key=root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Policies\Attachments")) return key==null?null:key.GetValue("SaveZoneInformation");
    }
    public static string Apply(string part) {
      try {
        object setting=Policy(Registry.LocalMachine)??Policy(Registry.CurrentUser);
        if(setting!=null&&Convert.ToString(setting)=="1") return "policy_disabled";
        if((File.GetAttributes(part)&FileAttributes.ReparsePoint)!=0) return "unavailable";
        using(var handle=CreateFileW(Path.GetFullPath(part)+":Zone.Identifier",0x40000000,1,IntPtr.Zero,2,0x80,IntPtr.Zero)) {
          if(handle.IsInvalid)return "unavailable";
          using(var stream=new FileStream(handle,FileAccess.Write)) {
            byte[] data=System.Text.Encoding.ASCII.GetBytes("[ZoneTransfer]\r\nZoneId=3\r\n");stream.Write(data,0,data.Length);stream.Flush(true);
          }
        }
        return "marked";
      } catch(IOException) { return "unavailable"; }
        catch(UnauthorizedAccessException) { return "unavailable"; }
        catch(System.Security.SecurityException) { return "unavailable"; }
        catch(NotSupportedException) { return "unavailable"; }
        catch(ArgumentException) { return "unavailable"; }
    }
  }
}
