using System.Threading; using System.Threading.Tasks;
using NetworkInspectorDiag.Domain.Entities;
namespace NetworkInspectorDiag.Domain.Interfaces {
  public interface IPingService { Task<PingResult> PingAsync(string host, int timeoutMs, CancellationToken ct); }
}