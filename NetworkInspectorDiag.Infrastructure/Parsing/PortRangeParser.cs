using System; using System.Collections.Generic; using System.Linq;
namespace NetworkInspectorDiag.Infrastructure.Parsing {
  public static class PortRangeParser {
    public static IReadOnlyList<int> Parse(string? input) {
      var set = new SortedSet<int>();
      if (string.IsNullOrWhiteSpace(input)) { for (int i=1;i<=1024;i++) set.Add(i); return set.ToList(); }
      foreach (var token in input.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) {
        if (token.Contains('-')) {
          var parts = token.Split('-', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
          if (parts.Length==2 && int.TryParse(parts[0], out var s) && int.TryParse(parts[1], out var e)) {
            if (s>e) { var tmp = s; s = e; e = tmp; }
            for (int p = Math.Max(1, s); p <= Math.Min(65535, e); p++) set.Add(p);
          }
        } else if (int.TryParse(token, out var single)) {
          if (single>=1 && single<=65535) set.Add(single);
        }
      }
      return set.ToList();
    }
  }
}