using System;
using System.IO;
using Microsoft.Win32;

namespace Baran {
  // Do not write a source URL or Referer to the ADS: signed links can carry
  // account credentials. This is Windows provenance, not a malware verdict.
  public static class InternetMark {
    static object Policy(RegistryKey root) {
      using(var key=root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Policies\Attachments")) return key==null?null:key.GetValue("SaveZoneInformation");
    }
    public static string Apply(string part) {
      try {
        object setting=Policy(Registry.LocalMachine)??Policy(Registry.CurrentUser);
        if(setting!=null&&Convert.ToString(setting)=="1") return "policy_disabled";
        if((File.GetAttributes(part)&FileAttributes.ReparsePoint)!=0) return "unavailable";
        File.WriteAllText(part+":Zone.Identifier","[ZoneTransfer]\r\nZoneId=3\r\n",new System.Text.UTF8Encoding(false));
        return "marked";
      } catch(IOException) { return "unavailable"; }
        catch(UnauthorizedAccessException) { return "unavailable"; }
        catch(System.Security.SecurityException) { return "unavailable"; }
        catch(NotSupportedException) { return "unavailable"; }
        catch(ArgumentException) { return "unavailable"; }
    }
  }
}
