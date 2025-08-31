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

namespace NetworkInspectorDiag.ConsoleWizard
{
    internal static class Program
    {
        private static async System.Threading.Tasks.Task<int> Main()
        {
            PrintHeader();

            // 1) Host
            Explain("Host", "O alvo que será testado (nome DNS ou endereço IP).");
            var host = Ask("Informe o host/IP (ex.: 192.168.0.10 ou exemplo.com): ", s => !string.IsNullOrWhiteSpace(s));

            // 2) Portas
            Explain("Portas", "Você pode escolher uma faixa padrão, todas as portas, um conjunto comum de serviços ou informar manualmente uma lista.");
            System.Console.WriteLine("Escolha as portas a testar:");
            System.Console.WriteLine("  1) Padrão 1-1024 (recomendado para início)");
            System.Console.WriteLine("  2) Todas 1-65535 (mais demorado)");
            System.Console.WriteLine("  3) Comuns (22,80,443,3389,5432,3306,6379,27017,8080,8443)");
            System.Console.WriteLine("  4) Personalizado (ex.: 1-1024,22,80,443)");
            var portChoice = Ask("Opção [1-4]: ", s => new[]{ "1","2","3","4"}.Contains(s));
            string portsArg = portChoice switch
            {
                "1" => "1-1024",
                "2" => "1-65535",
                "3" => "22,80,443,3389,5432,3306,6379,27017,8080,8443",
                _   => Ask("Informe as portas (ex.: 1-1024,22,80,443): ", s => !string.IsNullOrWhiteSpace(s))
            };
            var ports = PortRangeParser.Parse(portsArg);

            // 3) Timeout
            Explain("Timeout (ms)", "Tempo máximo esperando uma conexão por porta. Se muito baixo, tende a marcar como 'Filtered' (timeout); se muito alto, o scan fica lento.");
            int timeout = AskInt("Timeout em ms [padrão 800]: ", 800, min:100, max:10000);

            // 4) Concorrência
            Explain("Concorrência", "Número de conexões simultâneas. Aumenta a velocidade, mas pode sobrecarregar sua máquina/rede.");
            int maxConc = AskInt("Concorrência [padrão 200]: ", 200, min:1, max:2000);

            // 5) Retries
            Explain("Retries", "Tentativas extras por porta (0 a 5). Ajuda a confirmar 'Filtered' (timeout) e reduzir falsos positivos.");
            int retries = AskInt("Retries [padrão 0]: ", 0, min:0, max:5);

            // 6) Apenas abertas
            Explain("Open-only", "Se marcado, mostrará/salvará apenas portas abertas (Open), ocultando Closed/Filtered.");
            bool openOnly = AskYesNo("Mostrar apenas portas abertas? [s/N]: ", defaultYes:false);

            // 7) Traceroute
            Explain("Traceroute", "Faz um caminho ICMP até o destino (TTL crescente) para localizar onde a rota pode estar bloqueando.");
            bool traceroute = AskYesNo("Executar traceroute antes do scan? [s/N]: ", defaultYes:false);

            // 8) Progresso
            Explain("Progresso", "Exibe portas à medida que são testadas (OPEN/CLOSED/FILTERED) e contadores de progresso.");
            bool progress = AskYesNo("Mostrar progresso em tempo real? [S/n]: ", defaultYes:true);

            // 9) Relatório
            Explain("Relatório", "Você pode salvar o resultado em arquivo JSON, TXT ou ambos.");
            bool saveReport = AskYesNo("Salvar relatório em arquivo? [S/n]: ", defaultYes:true);
            string? outBase = null;
            string format = "json";
            if (saveReport)
            {
                outBase = Ask("Caminho base (sem extensão) ou pasta destino (enter para nome automático): ", s => true);
                format = Ask("Formato [json/txt/both] (padrão json): ", s => string.IsNullOrWhiteSpace(s) || new[]{"json","txt","both"}.Contains(s.ToLowerInvariant()));
                if (string.IsNullOrWhiteSpace(format)) format = "json";
            }

            // 10) Pausa
            bool pause = AskYesNo("Pausar no final para ler a saída? [S/n]: ", defaultYes:true);

            // -------- Execução --------
            System.Console.WriteLine();
            System.Console.WriteLine($"[INÍCIO] {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            System.Console.WriteLine($"Destino: {host} | Portas: {portsArg} | Timeout: {timeout} ms | Concorrência: {maxConc} | Retries: {retries}");
            System.Console.WriteLine();

            IDnsResolver dns = new DnsResolver();
            IPingService ping = new PingService();
            IServiceMapper svcMap = new DefaultServiceMapper();
            IPortScanner scanner = new TcpPortScanner(svcMap);

            System.Console.Write("[1/3] Resolvendo DNS... ");
            var (ipv4, ipv6) = await dns.ResolveAsync(host, CancellationToken.None);
            var reverse = await dns.ReverseAsync(ipv4 ?? ipv6 ?? host, CancellationToken.None);
            System.Console.WriteLine($"OK  (IPv4={ipv4 ?? "-"}, IPv6={ipv6 ?? "-"}, Reverse={(reverse ?? "-")})");

            System.Console.Write("[2/3] Ping... ");
            var pingResult = await ping.PingAsync(ipv4 ?? ipv6 ?? host, timeout, CancellationToken.None);
            System.Console.WriteLine(pingResult.Success ? $"{pingResult.RoundtripTimeMs} ms" : $"falhou ({pingResult.Message})");

            if (retries > 0) Environment.SetEnvironmentVariable("NI_RETRIES", retries.ToString());

            if (traceroute)
            {
                System.Console.WriteLine("[extra] Traceroute (até 20 hops)...");
                var hops = await TracerouteService.RunAsync(ipv4 ?? ipv6 ?? host, 20, timeout);
                foreach (var h in hops)
                    System.Console.WriteLine($"  hop {h.Hop,2}: {h.Address ?? "*"}  [{h.Status}]  {h.RttMs ?? "-"} ms");
            }

            System.Console.WriteLine("[3/3] Iniciando varredura TCP...");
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
                        System.Console.WriteLine($"  [+] Porta {item.Port} OPEN ({item.ServiceName})");
                    }
                    else if (item.Status == PortStatus.Filtered && item.Note is not null)
                        System.Console.WriteLine($"  [~] Porta {item.Port} FILTERED ({item.Note})");
                    else if (item.Status == PortStatus.Closed && item.Note is not null)
                        System.Console.WriteLine($"  [-] Porta {item.Port} CLOSED ({item.Note})");

                    if (done % 200 == 0 || done == total)
                        System.Console.WriteLine($"  ... progresso: {done}/{total} portas");
                });
            }

            var scanResults = await ((TcpPortScanner)scanner).ScanAsync(ipv4 ?? ipv6 ?? host, ports, timeout, maxConc, CancellationToken.None, prog);

            var summary = new SummaryDto {
                TotalPorts = scanResults.Count,
                Open = scanResults.Count(r => r.Status == PortStatus.Open),
                Closed = scanResults.Count(r => r.Status == PortStatus.Closed),
                Filtered = scanResults.Count(r => r.Status == PortStatus.Filtered),
                Error = scanResults.Count(r => r.Status == PortStatus.Error)
            };

            var tracerouteData = traceroute ? await TracerouteService.RunAsync(ipv4 ?? ipv6 ?? host, 20, timeout) : Array.Empty<TracerouteHopDto>();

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

            System.Console.WriteLine();
            System.Console.WriteLine($"[FIM] Total={summary.TotalPorts} | Open={summary.Open} | Closed={summary.Closed} | Filtered={summary.Filtered} | Error={summary.Error}");
            System.Console.WriteLine();

            PrintTable(report);

            if (saveReport)
            {
                var saved = SaveReport(report, outBase, format);
                if (saved?.Count > 0)
                {
                    System.Console.WriteLine("Relatório salvo:");
                    foreach (var s in saved) System.Console.WriteLine($"  - {s}");
                }
            }

            if (pause)
            {
                System.Console.WriteLine();
                System.Console.WriteLine("Pressione qualquer tecla para sair...");
                System.Console.ReadKey();
            }

            return 0;
        }

        // ---------- Helpers (UI) ----------
        private static void PrintHeader()
        {
            System.Console.WriteLine("===============================================");
            System.Console.WriteLine("  NetworkInspectorDiag - Assistente Interativo ");
            System.Console.WriteLine("===============================================");
            System.Console.WriteLine();
        }
        private static void Explain(string titulo, string texto)
        {
            System.Console.WriteLine($"[{titulo}]");
            System.Console.WriteLine(texto);
            System.Console.WriteLine();
        }
        private static string Ask(string prompt, Func<string,bool> validate)
        {
            while (true)
            {
                System.Console.Write(prompt);
                var s = System.Console.ReadLine() ?? "";
                if (validate(s)) return s.Trim();
                System.Console.WriteLine("Entrada inválida. Tente novamente.");
            }
        }
        private static int AskInt(string prompt, int def, int min, int max)
        {
            while (true)
            {
                System.Console.Write(prompt);
                var s = System.Console.ReadLine();
                if (string.IsNullOrWhiteSpace(s)) return def;
                if (int.TryParse(s, out var v) && v >= min && v <= max) return v;
                System.Console.WriteLine($"Digite um número entre {min} e {max}. Enter usa padrão {def}.");
            }
        }
        private static bool AskYesNo(string prompt, bool defaultYes)
        {
            while (true)
            {
                System.Console.Write(prompt);
                var s = (System.Console.ReadLine() ?? "").Trim().ToLowerInvariant();
                if (string.IsNullOrEmpty(s)) return defaultYes;
                if (s is "s" or "sim" or "y" or "yes") return true;
                if (s is "n" or "nao" or "não" or "no") return false;
                System.Console.WriteLine("Responda com 's' (sim) ou 'n' (não).");
            }
        }

        // ---------- Helpers (relatório + tabela) ----------
        private static void PrintTable(NetworkInspectorDiag.Application.DTOs.NetworkAssessmentDto report)
        {
            System.Console.WriteLine($"Host: {report.Dns.Hostname}");
            System.Console.WriteLine($"IPv4: {report.Dns.IPv4 ?? "-"} | IPv6: {report.Dns.IPv6 ?? "-"} | Reverse: {report.Dns.ReverseDns ?? "-"}");
            System.Console.WriteLine($"Ping: {(report.Ping.Success ? report.Ping.RoundtripTimeMs + " ms" : "falhou")} {(string.IsNullOrWhiteSpace(report.Ping.Message) ? "" : $"({report.Ping.Message})")}");
            System.Console.WriteLine();
            System.Console.WriteLine($"Resumo: Total={report.Summary.TotalPorts}, Open={report.Summary.Open}, Closed={report.Summary.Closed}, Filtered={report.Summary.Filtered}, Error={report.Summary.Error}");
            System.Console.WriteLine();
            System.Console.WriteLine("PORTA | STATUS    | SERVIÇO           | EVIDÊNCIA");
            System.Console.WriteLine("------+-----------+-------------------+-------------------------");
            foreach (var p in report.Ports)
                System.Console.WriteLine($"{p.Port,5} | {p.Status,-9} | {Trunc(p.ServiceName, 17),-17} | {Trunc(p.Note ?? "", 23)}");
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

        private static string Trunc(string s, int max) => s.Length <= max ? s : s.Substring(0, max-1) + "…";
        private static string Sanitize(string s) => string.Join("_", s.Split(Path.GetInvalidFileNameChars(), StringSplitOptions.RemoveEmptyEntries)).Trim('_');
        private static string EnsureExt(string path, string ext) => Path.ChangeExtension(path, ext);
    }
}
