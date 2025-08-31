using NetworkInspectorDiag.Domain.ValueObjects;
namespace NetworkInspectorDiag.Domain.Entities {
  public sealed class PortScanResult {
    public int Port { get; init; }
    public PortStatus Status { get; init; }
    public string ServiceName { get; init; } = string.Empty;
    public string? Note { get; init; }           // evidência
    public int TimeoutMsTried { get; init; }
    public override string ToString()=> $"{Port} - {Status} - {ServiceName}";
  }
}