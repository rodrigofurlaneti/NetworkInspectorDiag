using System;
using System.Collections.Generic;
using System.Net.NetworkInformation;
using System.Threading.Tasks;
using NetworkInspectorDiag.Application.DTOs;

namespace NetworkInspectorDiag.Infrastructure.Networking
{
    public static class TracerouteService
    {
        public static async Task<IReadOnlyList<TracerouteHopDto>> RunAsync(string host, int maxHops = 20, int timeoutMs = 800)
        {
            var hops = new List<TracerouteHopDto>();
            for (int ttl = 1; ttl <= maxHops; ttl++)
            {
                try
                {
                    using var p = new Ping();
                    var options = new PingOptions(ttl, true);
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    var reply = await p.SendPingAsync(host, timeoutMs, new byte[32], options);
                    sw.Stop();
                    var hop = new TracerouteHopDto
                    {
                        Hop = ttl,
                        Address = reply?.Address?.ToString(),
                        RttMs = (reply?.Status == IPStatus.Success || reply?.Status == IPStatus.TtlExpired) ? sw.ElapsedMilliseconds.ToString() : null,
                        Status = reply?.Status.ToString()
                    };
                    hops.Add(hop);
                    if (reply?.Status == IPStatus.Success) break;
                }
                catch (Exception ex)
                {
                    hops.Add(new TracerouteHopDto { Hop = ttl, Address = null, RttMs = null, Status = ex.GetType().Name });
                }
            }
            return hops;
        }
    }
}
