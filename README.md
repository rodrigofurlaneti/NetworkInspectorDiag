# NetworkInspectorDiag (DDD + Diagnostics)

Solução .NET 8 em DDD para análise de rede (DNS, Ping, varredura TCP) com:
- Progresso de scan em tempo real (`--progress`)
- Evidências por porta (RST/ConnectionRefused, Timeout, Unreachable, etc.)
- Retries por porta (`--retries 0..5`)
- Traceroute ICMP opcional (`--traceroute`)
- Relatório em arquivo (`--out` + `--format json|txt|both`)
- Pausa ao fim (`--pause`)

## Build
dotnet build NetworkInspectorDiag.Cli/NetworkInspectorDiag.Cli.csproj -c Release

## Execução (exemplos)
dotnet run --project NetworkInspectorDiag.Cli -- --host 127.0.0.1 --ports 1-1024 --progress --retries 1 --format both --out ./report --pause


## Modo Assistente Interativo (Console)
Abra e rode o projeto **NetworkInspectorDiag.Console** para um fluxo passo a passo:
- Explica cada parâmetro (Host, portas, timeout, concorrência, retries, traceroute, etc.)
- Gera relatório (JSON/TXT) e pode pausar no final.
