using System; using System.Net.NetworkInformation; using System.Threading; using System.Threading.Tasks;
using NetworkInspectorDiag.Domain.Entities; using NetworkInspectorDiag.Domain.Interfaces;
namespace NetworkInspectorDiag.Infrastructure.Networking {
  public sealed class PingService : IPingService {
    public async Task<PingResult> PingAsync(string host, int timeoutMs, CancellationToken ct) {
      try {
        using var p = new Ping();
        var reply = await p.SendPingAsync(host, timeoutMs);
        if (reply.Status == IPStatus.Success) return new PingResult { Success = true, RoundtripTimeMs = reply.RoundtripTime };
        return new PingResult { Success = false, Message = reply.Status.ToString() };
      } catch (Exception ex) { return new PingResult { Success = false, Message = ex.Message }; }
    }
  }
}