// Portable adversarial parser checks. Compile against the applied source tree,
// not a second copy of the parser: g++ -std=c++11 -I<patched>/src this-file.cc.
#include "BaranRouteConfig.h"
#include <iostream>
#include <stdexcept>
#include <string>
#include <vector>

using namespace aria2::baran;
static unsigned checks = 0;
static void require(bool condition, const char* message)
{
  ++checks;
  if (!condition) throw std::runtime_error(message);
}
static void refuse(const std::string& value)
{
  bool denied = false;
  try { parse(value); } catch (const std::runtime_error&) { denied = true; }
  require(denied, "An invalid route policy was accepted");
}
int main()
{
  try {
    std::string header = std::string(Protocol) + "\n";
    std::string row = "192.168.10.2|15|000600000000000f|192.168.10.1";
    std::string second = "10.20.30.40|16|0006000000000010|10.20.30.1,1.1.1.1";
    auto one = parse(header + row);
    require(one.size() == 1 && one[0].address == 0xc0a80a02 && one[0].index == 15 &&
            one[0].luid == 0x000600000000000fULL && one[0].dns[0] == 0xc0a80a01,
            "Parsed route identity differs from canonical input");
    auto two = parse(header + row + "\n" + second + "\n");
    require(two.size() == 2 && two[1].dns.size() == 2, "Multiple routes or DNS servers lost");
    require(parse(std::string(Protocol) + "\r\n" + row + "\r\n").size() == 1,
            "CRLF policy rejected");
    std::vector<std::string> badRows = {
      "", "192.168.10.2|15|000600000000000f", row + "|extra",
      "127.0.0.1|15|000600000000000f|192.168.10.1",
      "0.0.0.0|15|000600000000000f|192.168.10.1",
      "224.0.0.1|15|000600000000000f|192.168.10.1",
      "255.255.255.255|15|000600000000000f|192.168.10.1",
      "192.168.010.2|15|000600000000000f|192.168.10.1",
      "192.168.10.256|15|000600000000000f|192.168.10.1",
      "::1|15|000600000000000f|192.168.10.1",
      "localhost|15|000600000000000f|192.168.10.1",
      "192.168.10.2|0|000600000000000f|192.168.10.1",
      "192.168.10.2|01|000600000000000f|192.168.10.1",
      "192.168.10.2|-1|000600000000000f|192.168.10.1",
      "192.168.10.2|16777216|000600000000000f|192.168.10.1",
      "192.168.10.2|15|0000000000000000|192.168.10.1",
      "192.168.10.2|15|600000000000f|192.168.10.1",
      "192.168.10.2|15|000600000000000z|192.168.10.1",
      "192.168.10.2|15|000600000000000f|",
      "192.168.10.2|15|000600000000000f|dns.example",
      "192.168.10.2|15|000600000000000f|127.0.0.1",
      "192.168.10.2|15|000600000000000f|224.0.0.1",
      "192.168.10.2|15|000600000000000f|1.1.1.1,1.1.1.1",
      "192.168.10.2|15|000600000000000f|1.1.1.1,8.8.8.8,9.9.9.9,10.0.0.1",
      row + "\rtrailing", row + " ", row + "\t"
    };
    for (const auto& bad : badRows) refuse(header + bad);
    refuse(header + row + "\n" + row);
    refuse(header + row + "\n192.168.10.2|16|0006000000000010|10.0.0.1");
    refuse(header + row + "\n10.0.0.2|15|0006000000000010|10.0.0.1");
    refuse(header + row + "\n10.0.0.2|16|000600000000000f|10.0.0.1");
    refuse(header + row + "\n\n" + second);
    refuse(header + row + "\n\n");
    refuse("WRONG\n" + row);
    refuse(std::string("\xef\xbb\xbf") + header + row);
    refuse(header + row + std::string(1, '\0'));
    refuse(header + row + std::string(1, static_cast<char>(255)));
    refuse(header + std::string(4096, 'a'));
    std::string eight = header;
    for (unsigned n = 1; n <= 8; ++n)
      eight += "10.0.0." + std::to_string(n) + "|" + std::to_string(n) +
               "|000600000000000" + std::to_string(n) + "|10.0.0.254\n";
    require(parse(eight).size() == 8, "Eight-route bound rejected");
    refuse(eight + "10.0.0.9|9|0006000000000009|10.0.0.254\n");
    require(parse(header + "10.0.0.1|16777215|FFFFFFFFFFFFFFFF|1.1.1.1")[0].index == 0xffffff,
            "Maximum valid interface index rejected");
    std::cout << "Baran route parser: " << checks << " checks passed\n";
    return 0;
  }
  catch (const std::exception& e) { std::cerr << e.what() << '\n'; return 1; }
}
