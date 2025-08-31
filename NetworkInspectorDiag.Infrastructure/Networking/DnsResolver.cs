using System.Linq; using System.Net; using System.Threading; using System.Threading.Tasks;
using NetworkInspectorDiag.Domain.Interfaces;
namespace NetworkInspectorDiag.Infrastructure.Networking {
  public sealed class DnsResolver : IDnsResolver {
    public async Task<(string? ipv4, string? ipv6)> ResolveAsync(string host, CancellationToken ct) {
      try {
        var addrs = await Dns.GetHostAddressesAsync(host);
        string? v4 = addrs.FirstOrDefault(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)?.ToString();
        string? v6 = addrs.FirstOrDefault(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)?.ToString();
        return (v4, v6);
      } catch { return (null, null); }
    }
    public async Task<string?> ReverseAsync(string hostOrIp, CancellationToken ct) {
      try { return (await Dns.GetHostEntryAsync(hostOrIp)).HostName; } catch { return null; }
    }
  }
}