using System.Collections.Generic; using NetworkInspectorDiag.Domain.Interfaces;
namespace NetworkInspectorDiag.Infrastructure.Mapping {
  public sealed class DefaultServiceMapper : IServiceMapper {
    private static readonly IReadOnlyDictionary<int,string> _map = new Dictionary<int,string> {
      [20]="FTP-DATA",[21]="FTP",[22]="SSH/SFTP",[23]="TELNET",[25]="SMTP",
      [53]="DNS",[67]="DHCP-Server",[68]="DHCP-Client",[69]="TFTP",[80]="HTTP",
      [110]="POP3",[123]="NTP",[135]="RPC",[137]="NetBIOS-NS",[138]="NetBIOS-DGM",
      [139]="NetBIOS-SSN",[143]="IMAP",[161]="SNMP",[389]="LDAP",[443]="HTTPS",
      [445]="SMB",[465]="SMTPS",[500]="ISAKMP",[587]="SMTP-Submission",[636]="LDAPS",
      [989]="FTPS-Data",[990]="FTPS",[993]="IMAPS",[995]="POP3S",[1025]="RPC-EPMAP",
      [1433]="Microsoft SQL Server",[1521]="Oracle Database",[2049]="NFS",[2375]="Docker (TCP)",
      [2376]="Docker TLS",[27017]="MongoDB",[3000]="Dev HTTP",[3306]="MySQL/MariaDB",
      [3389]="RDP",[5000]="Custom/Dev HTTP",[5432]="PostgreSQL",[5601]="Kibana",
      [5672]="RabbitMQ (AMQP)",[5900]="VNC",[5985]="WinRM HTTP",[5986]="WinRM HTTPS",
      [6379]="Redis",[6443]="Kubernetes API",[8000]="Alt HTTP",[8080]="HTTP-Alt/Proxy",
      [8081]="HTTP-Alt",[8443]="HTTPS-Alt",[9000]="SonarQube/MinIO",[9092]="Kafka",
      [9200]="Elasticsearch",[9300]="Elasticsearch Transport"
    };
    public string GetServiceName(int port)=> _map.TryGetValue(port, out var name) ? name : "Desconhecido";
  }
}