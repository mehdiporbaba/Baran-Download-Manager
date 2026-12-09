using System;
using System.IO;
class ArchiveToolFixture {
  static int Main(string[] args) {
    if (args.Length < 2 || args[0] != "t" || !Array.Exists(args,a=>a=="--")) return 7;
    string value = File.ReadAllText(args[args.Length-1]);
    if (value == "BARAN-ARCHIVE-ok") return 0;
    if (value == "BARAN-ARCHIVE-bad") { Console.Error.WriteLine("ERROR: CRC Failed : fixture"); return 2; }
    if (value == "BARAN-ARCHIVE-locked") { Console.Error.WriteLine("Wrong password"); return 2; }
    Console.Error.WriteLine("Unsupported method"); return 2;
  }
}
