using System.Collections.Generic; using System.Threading; using System.Threading.Tasks;
using NetworkInspectorDiag.Domain.Entities;
namespace NetworkInspectorDiag.Domain.Interfaces {
  public interface IPortScanner {
    System.Threading.Tasks.Task<IReadOnlyList<PortScanResult>> ScanAsync(string host, IEnumerable<int> ports, int timeoutMs, int maxConcurrency, CancellationToken ct, System.IProgress<PortScanResult>? progress = null);
  }
}