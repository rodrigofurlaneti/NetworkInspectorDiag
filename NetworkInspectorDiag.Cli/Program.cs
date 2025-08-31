using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using NetworkInspectorDiag.Application.DTOs;
using NetworkInspectorDiag.Application.Commands;
using NetworkInspectorDiag.Application.Services;
using NetworkInspectorDiag.Domain.Interfaces;
using NetworkInspectorDiag.Domain.ValueObjects;
using NetworkInspectorDiag.Infrastructure.Mapping;
using NetworkInspectorDiag.Infrastructure.Networking;
using NetworkInspectorDiag.Infrastructure.Parsing;

namespace NetworkInspectorDiag.Cli
{
    internal static class Program
    {
        private static async System.Threading.Tasks.Task<int> Main(string[] args)
        {
            string? host = null;
            string? portsArg = null;
            int timeoutMs = 800;
            int maxConc = 200;
            int retries = 0;
            bool openOnly = false;
            bool jsonOut = false;
            bool progress = false;
            bool pause = false;
            bool traceroute = false;
            string? outPath = null;
            string outFormat = "json"; // json|txt|both

            for (int i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "--host": case "-h": host = Next(args, ref i); break;
                    case "--ports": case "-p": portsArg = Next(args, ref i); break;
                    case "--timeout": timeoutMs = ParseInt(Next(args, ref i), 800); break;
                    case "--max-concurrency": maxConc = Math.Clamp(ParseInt(Next(args, ref i), 200), 1, 2000); break;
                    case "--retries": retries = Math.Clamp(ParseInt(Next(args, ref i), 0), 0, 5); break;
                    case "--open-only": openOnly = true; break;
                    case "--json": jsonOut = true; break;
                    case "--progress": progress = true; break;
                    case "--out": outPath = Next(args, ref i); break;
                    case "--format": outFormat = (Next(args, ref i) ?? "json").ToLowerInvariant(); break;
                    case "--traceroute": traceroute = true; break;
                    case "--pause": pause = true; break;
                    case "--help": case "-?": PrintHelp(); return 0;
                }
            }
            if (string.IsNullOrWhiteSpace(host))
            {
                Console.Error.WriteLine("ERRO: Informe --host <hostname|ip>. Use --help para ajuda.");
                return 2;
            }

            IReadOnlyList<int> ports = PortRangeParser.Parse(portsArg);

            IDnsResolver dns = new DnsResolver();
            IPingService ping = new PingService();
            IServiceMapper svcMap = new DefaultServiceMapper();
            IPortScanner scanner = new TcpPortScanner(svcMap);
            var app = new NetworkInspectorDiag.Application.Services.NetworkAssessmentService(dns, ping, scanner, svcMap);

            Console.WriteLine($"[INÍCIO] {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            Console.WriteLine($"Host de destino: {host}");
            Console.WriteLine($"Portas: {(portsArg ?? "1-1024")}  | Timeout: {timeoutMs} ms  | Concorrência: {maxConc}  | Retries: {retries}");
            Console.WriteLine();

            Console.Write("[1/3] Resolvendo DNS... ");
            var (ipv4, ipv6) = await dns.ResolveAsync(host, CancellationToken.None);
            var reverse = await dns.ReverseAsync(ipv4 ?? ipv6 ?? host, CancellationToken.None);
            Console.WriteLine($"OK  (IPv4={ipv4 ?? "-"}, IPv6={ipv6 ?? "-"}, Reverse={(reverse ?? "-")})");

            Console.Write("[2/3] Ping... ");
            var pingResult = await ping.PingAsync(ipv4 ?? ipv6 ?? host, timeoutMs, CancellationToken.None);
            Console.WriteLine(pingResult.Success ? $"{pingResult.RoundtripTimeMs} ms" : $"falhou ({pingResult.Message})");

            if (retries > 0) Environment.SetEnvironmentVariable("NI_RETRIES", retries.ToString());

            if (traceroute)
            {
                Console.WriteLine("[extra] Traceroute (até 20 hops)...");
                var hops = await TracerouteService.RunAsync(ipv4 ?? ipv6 ?? host, 20, timeoutMs);
                foreach (var h in hops)
                    Console.WriteLine($"  hop {h.Hop,2}: {h.Address ?? "*"}  [{h.Status}]  {h.RttMs ?? "-"} ms");
            }

            Console.WriteLine("[3/3] Iniciando varredura TCP...");
            int total = ports.Count; int done = 0; int openCount = 0;
            var openList = new List<int>();

            IProgress<NetworkInspectorDiag.Domain.Entities.PortScanResult>? prog = null;
            if (progress)
            {
                prog = new Progress<NetworkInspectorDiag.Domain.Entities.PortScanResult>(item =>
                {
                    Interlocked.Increment(ref done);
                    if (item.Status == PortStatus.Open)
                    {
                        lock(openList) openList.Add(item.Port);
                        Interlocked.Increment(ref openCount);
                        Console.WriteLine($"  [+] Porta {item.Port} OPEN ({item.ServiceName})");
                    }
                    else if (item.Status == PortStatus.Filtered && item.Note is not null)
                        Console.WriteLine($"  [~] Porta {item.Port} FILTERED ({item.Note})");
                    else if (item.Status == PortStatus.Closed && item.Note is not null)
                        Console.WriteLine($"  [-] Porta {item.Port} CLOSED ({item.Note})");

                    if (done % 200 == 0 || done == total)
                        Console.WriteLine($"  ... progresso: {done}/{total} portas");
                });
            }

            var scanResults = await ((TcpPortScanner)scanner).ScanAsync(ipv4 ?? ipv6 ?? host, ports, timeoutMs, maxConc, CancellationToken.None, prog);

            var summary = new SummaryDto {
                TotalPorts = scanResults.Count,
                Open = scanResults.Count(r => r.Status == PortStatus.Open),
                Closed = scanResults.Count(r => r.Status == PortStatus.Closed),
                Filtered = scanResults.Count(r => r.Status == PortStatus.Filtered),
                Error = scanResults.Count(r => r.Status == PortStatus.Error)
            };

            var tracerouteData = traceroute ? await TracerouteService.RunAsync(ipv4 ?? ipv6 ?? host, 20, timeoutMs) : Array.Empty<TracerouteHopDto>();

            var report = new NetworkInspectorDiag.Application.DTOs.NetworkAssessmentDto
            {
                HostInput = host,
                Dns = new DnsInfoDto { Hostname = host, IPv4 = ipv4, IPv6 = ipv6, ReverseDns = reverse },
                Ping = new PingDto { Success = pingResult.Success, RoundtripTimeMs = pingResult.RoundtripTimeMs, Message = pingResult.Message },
                Ports = scanResults
                    .Where(r => !openOnly || r.Status == PortStatus.Open)
                    .OrderBy(r => r.Port)
                    .Select(r => new PortInfoDto { Port = r.Port, ServiceName = r.ServiceName, Status = r.Status, Note = r.Note })
                    .ToList(),
                Summary = summary,
                Traceroute = tracerouteData
            };

            Console.WriteLine();
            Console.WriteLine($"[FIM] Total={summary.TotalPorts} | Open={summary.Open} | Closed={summary.Closed} | Filtered={summary.Filtered} | Error={summary.Error}");
            Console.WriteLine();

            PrintSummaryToConsole(report);

            if (jsonOut)
            {
                var json = JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true });
                Console.WriteLine(json);
            }

            var saved = SaveReport(report, outPath, outFormat);
            if (saved?.Count > 0)
            {
                Console.WriteLine("Relatório salvo:");
                foreach (var s in saved) Console.WriteLine($"  - {s}");
            }

            if (pause)
            {
                Console.WriteLine();
                Console.WriteLine("Pressione qualquer tecla para sair...");
                Console.ReadKey();
            }

            return 0;
        }

        private static void PrintSummaryToConsole(NetworkInspectorDiag.Application.DTOs.NetworkAssessmentDto report)
        {
            Console.WriteLine($"Host: {report.Dns.Hostname}");
            Console.WriteLine($"IPv4: {report.Dns.IPv4 ?? "-"} | IPv6: {report.Dns.IPv6 ?? "-"} | Reverse: {report.Dns.ReverseDns ?? "-"}");
            Console.WriteLine($"Ping: {(report.Ping.Success ? report.Ping.RoundtripTimeMs + " ms" : "falhou")} {(string.IsNullOrWhiteSpace(report.Ping.Message) ? "" : $"({report.Ping.Message})")}");
            Console.WriteLine();
            Console.WriteLine($"Resumo: Total={report.Summary.TotalPorts}, Open={report.Summary.Open}, Closed={report.Summary.Closed}, Filtered={report.Summary.Filtered}, Error={report.Summary.Error}");
            Console.WriteLine();
            Console.WriteLine("PORTA | STATUS    | SERVIÇO           | EVIDÊNCIA");
            Console.WriteLine("------+-----------+-------------------+-------------------------");
            foreach (var p in report.Ports)
                Console.WriteLine($"{p.Port,5} | {p.Status,-9} | {Trunc(p.ServiceName, 17),-17} | {Trunc(p.Note ?? "", 23)}");
        }

        private static List<string>? SaveReport(NetworkInspectorDiag.Application.DTOs.NetworkAssessmentDto report, string? outPath, string format)
        {
            var list = new List<string>();
            var ts = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
            var baseName = string.IsNullOrWhiteSpace(outPath)
                ? $"NetworkInspectorDiag_{Sanitize(report.HostInput)}_{ts}"
                : System.IO.Path.Combine(System.IO.Path.GetDirectoryName(outPath) ?? ".", System.IO.Path.GetFileNameWithoutExtension(outPath));

            if (format is "json" or "both")
            {
                var json = JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true });
                var path = string.IsNullOrWhiteSpace(outPath) ? $"{baseName}.json" : EnsureExt(outPath, ".json");
                File.WriteAllText(path, json, new UTF8Encoding(false));
                list.Add(path);
            }

            if (format is "txt" or "both")
            {
                var sb = new StringBuilder();
                sb.AppendLine($"Host: {report.Dns.Hostname}");
                sb.AppendLine($"IPv4: {report.Dns.IPv4 ?? "-"} | IPv6: {report.Dns.IPv6 ?? "-"} | Reverse: {report.Dns.ReverseDns ?? "-"}");
                sb.AppendLine($"Ping: {(report.Ping.Success ? report.Ping.RoundtripTimeMs + " ms" : "falhou")} {(string.IsNullOrWhiteSpace(report.Ping.Message) ? "" : $"({report.Ping.Message})")}");
                sb.AppendLine();
                sb.AppendLine($"Resumo: Total={report.Summary.TotalPorts}, Open={report.Summary.Open}, Closed={report.Summary.Closed}, Filtered={report.Summary.Filtered}, Error={report.Summary.Error}");
                sb.AppendLine();
                sb.AppendLine("PORTA | STATUS    | SERVIÇO           | EVIDÊNCIA");
                sb.AppendLine("------+-----------+-------------------+-------------------------");
                foreach (var p in report.Ports)
                    sb.AppendLine($"{p.Port,5} | {p.Status,-9} | {Trunc(p.ServiceName, 17),-17} | {Trunc(p.Note ?? "", 23)}");
                if (report.Traceroute?.Count > 0)
                {
                    sb.AppendLine();
                    sb.AppendLine("Traceroute:");
                    foreach (var h in report.Traceroute)
                        sb.AppendLine($"  hop {h.Hop,2}: {(h.Address ?? "*"),-40} [{h.Status}]  {(h.RttMs ?? "-")} ms");
                }
                var path = string.IsNullOrWhiteSpace(outPath) ? $"{baseName}.txt" : EnsureExt(outPath, ".txt");
                File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
                list.Add(path);
            }

            return list;
        }

        private static string? Next(string[] args, ref int i) => (i + 1 < args.Length) ? args[++i] : null;
        private static int ParseInt(string? s, int def) => int.TryParse(s, out var v) ? v : def;
        private static string Trunc(string s, int max) => s.Length <= max ? s : s.Substring(0, max-1) + "…";
        private static string Sanitize(string s) => string.Join("_", s.Split(Path.GetInvalidFileNameChars(), StringSplitOptions.RemoveEmptyEntries)).Trim('_');
        private static string EnsureExt(string path, string ext) => Path.ChangeExtension(path, ext);

        private static void PrintHelp()
        {
            Console.WriteLine("NetworkInspectorDiag - CLI\n");
            Console.WriteLine("Uso:");
            Console.WriteLine("  --host|-h <hostname|ip>    (obrigatório)");
            Console.WriteLine("  --ports|-p <lista>         ex.: '1-65535,22,80,443' (padrão 1-1024)");
            Console.WriteLine("  --timeout <ms>             padrão 800");
            Console.WriteLine("  --max-concurrency <n>      padrão 200 (máx 2000)");
            Console.WriteLine("  --retries <n>              tentativas extras por porta (0-5, padrão 0)");
            Console.WriteLine("  --open-only                mostrar apenas portas abertas");
            Console.WriteLine("  --json                     imprime JSON no console");
            Console.WriteLine("  --progress                 mostra progresso durante o scan");
            Console.WriteLine("  --out <arquivo>            salva relatório (sem extensão) ou caminho do arquivo");
            Console.WriteLine("  --format <json|txt|both>   formato do relatório (padrão json)");
            Console.WriteLine("  --traceroute               executa um traceroute ICMP antes do scan");
            Console.WriteLine("  --pause                    aguarda tecla ao final (útil no VS)");
        }
    }
}