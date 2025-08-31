using System.Linq; using System.Threading; using System.Threading.Tasks; using System.Collections.Generic;
using NetworkInspectorDiag.Application.Commands; using NetworkInspectorDiag.Application.DTOs;
using NetworkInspectorDiag.Domain.Interfaces;
namespace NetworkInspectorDiag.Application.Services {
  public sealed class NetworkAssessmentService {
    private readonly IDnsResolver _dns; private readonly IPingService _ping; private readonly IPortScanner _scanner; private readonly IServiceMapper _svc;
    public NetworkAssessmentService(IDnsResolver dns, IPingService ping, IPortScanner scanner, IServiceMapper svc) { _dns = dns; _ping = ping; _scanner = scanner; _svc = svc; }
    public async System.Threading.Tasks.Task<NetworkAssessmentDto> RunAsync(RunAssessmentCommand cmd, CancellationToken ct = default) {
      var (ipv4, ipv6) = await _dns.ResolveAsync(cmd.Host, ct);
      var reverse = await _dns.ReverseAsync(ipv4 ?? ipv6 ?? cmd.Host, ct);
      var ping = await _ping.PingAsync(ipv4 ?? ipv6 ?? cmd.Host, cmd.TimeoutMs, ct);
      IEnumerable<int> ports = cmd.Ports ?? Enumerable.Range(1, 1024);
      var results = await _scanner.ScanAsync(ipv4 ?? ipv6 ?? cmd.Host, ports, cmd.TimeoutMs, cmd.MaxConcurrency, ct);
      if (cmd.OpenOnly) results = results.Where(r => r.Status == NetworkInspectorDiag.Domain.ValueObjects.PortStatus.Open).ToList();
      return new NetworkAssessmentDto {
        HostInput = cmd.Host,
        Dns = new DnsInfoDto { Hostname = cmd.Host, IPv4 = ipv4, IPv6 = ipv6, ReverseDns = reverse },
        Ping = new PingDto { Success = ping.Success, RoundtripTimeMs = ping.RoundtripTimeMs, Message = ping.Message },
        Ports = results.Select(r => new PortInfoDto { Port = r.Port, ServiceName = string.IsNullOrWhiteSpace(r.ServiceName) ? _svc.GetServiceName(r.Port) : r.ServiceName, Status = r.Status, Note = r.Note }).OrderBy(p => p.Port).ToList()
      };
    }
  }
}