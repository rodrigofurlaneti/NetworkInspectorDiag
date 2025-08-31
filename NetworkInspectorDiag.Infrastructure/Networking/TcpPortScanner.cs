using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using NetworkInspectorDiag.Domain.Entities;
using NetworkInspectorDiag.Domain.Interfaces;
using NetworkInspectorDiag.Domain.ValueObjects;

namespace NetworkInspectorDiag.Infrastructure.Networking
{
    public sealed class TcpPortScanner : IPortScanner
    {
        private readonly IServiceMapper _svc;
        public TcpPortScanner(IServiceMapper svc) => _svc = svc;

        public async Task<IReadOnlyList<PortScanResult>> ScanAsync(
            string host,
            IEnumerable<int> ports,
            int timeoutMs,
            int maxConcurrency,
            CancellationToken ct,
            IProgress<PortScanResult>? progress = null)
        {
            int retries = Math.Max(0, GetRetriesFromEnv());
            var results = new List<PortScanResult>();
            using var sem = new SemaphoreSlim(maxConcurrency);

            var tasks = ports.Select(async port =>
            {
                await sem.WaitAsync(ct);
                try
                {
                    var (status, note) = await ProbeTcpWithRetriesAsync(host, port, timeoutMs, retries, ct);
                    var item = new PortScanResult
                    {
                        Port = port,
                        Status = status,
                        ServiceName = _svc.GetServiceName(port),
                        TimeoutMsTried = timeoutMs,
                        Note = note
                    };
                    progress?.Report(item);
                    lock (results) { results.Add(item); }
                }
                finally { sem.Release(); }
            }).ToList();

            await Task.WhenAll(tasks);
            return results.OrderBy(r => r.Port).ToList();
        }

        private static int GetRetriesFromEnv()
            => int.TryParse(Environment.GetEnvironmentVariable("NI_RETRIES"), out var r) ? r : 0;

        private static async Task<(PortStatus status, string note)> ProbeTcpWithRetriesAsync(
            string host, int port, int timeoutMs, int retries, CancellationToken ct)
        {
            (PortStatus status, string note) last = (PortStatus.Error, "no-attempt");
            for (int attempt = 0; attempt <= retries; attempt++)
            {
                last = await ProbeTcpAsync(host, port, timeoutMs, ct);
                if (last.status == PortStatus.Open || last.status == PortStatus.Closed)
                    return last;
            }
            return last;
        }

        private static async Task<(PortStatus status, string note)> ProbeTcpAsync(
            string host, int port, int timeoutMs, CancellationToken ct)
        {
            using var client = new TcpClient();
            var connectTask = client.ConnectAsync(host, port);
            var delayTask = Task.Delay(timeoutMs, ct);
            var completed = await Task.WhenAny(connectTask, delayTask);

            if (completed == delayTask)
                return (PortStatus.Filtered, "Timeout");

            if (connectTask.IsFaulted)
            {
                var ex = connectTask.Exception?.GetBaseException();
                if (ex is SocketException se)
                {
                    return se.SocketErrorCode switch
                    {
                        SocketError.ConnectionRefused => (PortStatus.Closed, "RST/ConnectionRefused"),
                        SocketError.TimedOut => (PortStatus.Filtered, "TimedOut"),
                        SocketError.NetworkUnreachable => (PortStatus.Filtered, "NetworkUnreachable"),
                        SocketError.HostUnreachable => (PortStatus.Filtered, "HostUnreachable"),
                        SocketError.AccessDenied => (PortStatus.Filtered, "AccessDenied"),
                        _ => (PortStatus.Error, se.SocketErrorCode.ToString())
                    };
                }
                return (PortStatus.Error, ex?.Message ?? "Unknown error");
            }

            if (!client.Connected)
                return (PortStatus.Closed, "NotConnected");

            try { return (PortStatus.Open, "Connected"); }
            catch (Exception ex) { return (PortStatus.Error, ex.Message); }
            finally { try { client.Close(); } catch { } }
        }
    }
}
