// Windows probe for the exact compiled backend. No connection is established;
// the selected source and IP_UNICAST_IF are inspected from real Winsock sockets.
// Runtime policy is supplied with BARAN_ARIA2_ROUTES_FILE, exactly as production.
#include <winsock2.h>
#include <ws2tcpip.h>
#include <ares.h>
#include "BaranRoute.h"
#include <iostream>
#include <stdexcept>
#include <vector>

using namespace aria2;
struct Socket {
  SOCKET value;
  explicit Socket(int type) : value(socket(AF_INET, type, 0))
  { if (value == INVALID_SOCKET) throw std::runtime_error("Probe socket creation failed"); }
  ~Socket() { baran::forget(value); closesocket(value); }
};
static std::pair<uint32_t, uint32_t> inspect(SOCKET socket)
{
  sockaddr_in local = {};
  int length = sizeof(local);
  if (getsockname(socket, reinterpret_cast<sockaddr*>(&local), &length) || local.sin_family != AF_INET)
    throw std::runtime_error("Probe cannot inspect IPv4 source");
  DWORD index = 0;
  length = sizeof(index);
  if (getsockopt(socket, IPPROTO_IP, IP_UNICAST_IF, reinterpret_cast<char*>(&index), &length))
    throw std::runtime_error("Probe cannot inspect IP_UNICAST_IF");
  return std::make_pair(ntohl(local.sin_addr.s_addr), index);
}
int main()
{
  WSADATA data;
  if (WSAStartup(MAKEWORD(2, 2), &data)) return 2;
  if (ares_library_init(ARES_LIB_INIT_ALL) != ARES_SUCCESS) return 3;
  int status = 0;
  try {
    baran::initialize();
    if (!baran::enabled() || !baran::count()) throw std::runtime_error("Probe requires an active route policy");
    std::vector<std::pair<uint32_t, uint32_t>> expected;
    // Two full rotations validate both real socket options and the scheduler's
    // per-connection route choice without downloading duplicate files.
    for (size_t i = 0; i < baran::count() * 2; ++i) {
      Socket tcp(SOCK_STREAM);
      baran::outgoing(tcp.value, AF_INET, false);
      baran::guard(tcp.value);
      auto identity = inspect(tcp.value);
      if (!identity.first || !identity.second) throw std::runtime_error("Unbound TCP identity");
      if (i < baran::count()) expected.push_back(identity);
      else if (identity != expected[i % expected.size()]) throw std::runtime_error("TCP rotation differs");
    }
    Socket udp(SOCK_DGRAM);
    baran::outgoing(udp.value, AF_INET, true);
    baran::guard(udp.value);
    if (inspect(udp.value) != expected[0]) throw std::runtime_error("UDP did not use primary route");
    Socket peer(SOCK_STREAM);
    sockaddr_in local = {};
    local.sin_family = AF_INET;
    local.sin_addr.s_addr = htonl(expected[0].first);
    baran::listener(peer.value, &local, sizeof(local), false);
    if (bind(peer.value, reinterpret_cast<sockaddr*>(&local), sizeof(local)))
      throw std::runtime_error("Peer listener bind failed");
    baran::guard(peer.value);
    if (inspect(peer.value) != expected[0]) throw std::runtime_error("Peer listener identity differs");
    Socket rpc(SOCK_STREAM);
    local.sin_addr.s_addr = htonl(0x7f000001);
    baran::listener(rpc.value, &local, sizeof(local), true);
    if (bind(rpc.value, reinterpret_cast<sockaddr*>(&local), sizeof(local)))
      throw std::runtime_error("RPC listener bind failed");
    baran::guard(rpc.value);
    if (inspect(rpc.value).first != 0x7f000001) throw std::runtime_error("RPC is not loopback");
    // An ordinary peer listener cannot obtain the RPC exemption by presenting
    // the same loopback address. This deliberately trips permanent fail-closed.
    Socket bad(SOCK_STREAM);
    bool denied = false;
    try { baran::listener(bad.value, &local, sizeof(local), false); }
    catch (...) { denied = true; }
    if (!denied) throw std::runtime_error("Peer loopback bypass was accepted");
    bool stopped = false;
    try { baran::guard(udp.value); } catch (...) { stopped = true; }
    if (!stopped) throw std::runtime_error("Existing transport remained active after policy failure");
    baran::guard(rpc.value); // management remains available to report the failure
    std::cout << "{\"protocol\":\"" << baran::protocol() << "\",\"routes\":" << baran::count()
              << ",\"socketInspection\":true,\"rpcIsolation\":true,\"failClosed\":true}\n";
  }
  catch (const std::exception& e) { std::cerr << e.what() << '\n'; status = 1; }
  ares_library_cleanup();
  WSACleanup();
  return status;
}
