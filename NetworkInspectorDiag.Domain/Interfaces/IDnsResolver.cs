using System.Threading; using System.Threading.Tasks;
namespace NetworkInspectorDiag.Domain.Interfaces {
  public interface IDnsResolver { Task<(string? ipv4, string? ipv6)> ResolveAsync(string host, CancellationToken ct); Task<string?> ReverseAsync(string hostOrIp, CancellationToken ct); }
}