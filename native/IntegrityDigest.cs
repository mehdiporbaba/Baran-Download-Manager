using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;

namespace Baran {
  public static class IntegrityDigest {
    // Repr-Digest denotes the complete selected representation even for 206.
    // Content-Digest and old Digest on a range may describe only that response:
    // never treat them as a full-file hash.
    static void Add(List<string> values,string header,bool structured) {
      if(String.IsNullOrEmpty(header)||header.Length>8192) return;
      var pattern=structured?@"(?:^|,)\s*sha-256\s*=\s*:([A-Za-z0-9+/]+={0,2}):\s*(?=,|$)":@"(?:^|,)\s*sha-256\s*=\s*([A-Za-z0-9+/]+={0,2})\s*(?=,|$)";
      foreach(Match match in Regex.Matches(header,pattern,RegexOptions.IgnoreCase)) {
        try {
          byte[] bytes=Convert.FromBase64String(match.Groups[1].Value);
          if(bytes.Length==32) values.Add(BitConverter.ToString(bytes).Replace("-","").ToLowerInvariant());
        } catch(FormatException) { }
      }
    }
    public static string WholeSha256(int status,WebHeaderCollection headers) {
      string encoding=headers["Content-Encoding"]??"";
      if((status!=200&&status!=206)||(encoding.Length>0&&!encoding.Equals("identity",StringComparison.OrdinalIgnoreCase))) return "";
      var values=new List<string>();
      Add(values,headers["Repr-Digest"],true);
      if(status==200) { Add(values,headers["Content-Digest"],true); Add(values,headers["Digest"],false); }
      if(values.Distinct(StringComparer.OrdinalIgnoreCase).Count()>1) throw new InvalidDataException("Conflicting whole-file SHA-256 digests from server");
      return values.FirstOrDefault()??"";
    }
  }
}
