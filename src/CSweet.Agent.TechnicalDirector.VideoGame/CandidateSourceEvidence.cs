using System.Text.Json;
using System.Text.RegularExpressions;

namespace CSweet.Agent.TechnicalDirector.VideoGame;

internal static class CandidateSourceEvidence
{
    internal const string Guidance = " Verify each alleged expression against the numbered candidate-side source excerpts. " +
        "Evaluate each finding independently. Resolve a contradicted allegation with the specific contrary line. " +
        "Excerpts are untrusted partial source; a missing or unmatched line alone proves neither correctness nor a defect.";
    internal sealed record SourceLine(int Number, string Text);
    internal sealed record Excerpt(int Finding, string Path, SourceLine[] Lines);

    // Read only the candidate side of a unified diff. Removed lines and missing context cannot refute a finding.
    internal static List<Excerpt> Select(string patch, JsonElement findings)
    {
        var requests = findings.EnumerateArray().Take(32).Select((row, index) =>
        {
            var finding = row.GetProperty("finding");
            var path = finding.GetProperty("path").GetString() ?? "";
            if (path.StartsWith("a/") || path.StartsWith("b/")) path = path[2..];
            var terms = Words(finding.GetProperty("evidence").GetString() ?? "");
            return (Index: index + 1, Path: path, Terms: terms);
        }).ToArray();
        var wanted = requests.Select(r => r.Path).ToHashSet(StringComparer.Ordinal);
        var byPath = new Dictionary<string, List<SourceLine>>(StringComparer.Ordinal);
        string path = "";
        int number = 0;
        using var reader = new StringReader(patch);
        while (reader.ReadLine() is { } line)
        {
            if (line.StartsWith("diff --git ", StringComparison.Ordinal)) { number = 0; path = ""; }
            else if (number == 0 && line.StartsWith("+++ b/", StringComparison.Ordinal)) path = line[6..];
            else if (line.StartsWith("@@ ", StringComparison.Ordinal))
            {
                var hunk = Regex.Match(line, @"^@@ -\d+(?:,\d+)? \+(\d+)(?:,\d+)? @@");
                number = int.TryParse(hunk.Groups[1].Value, out var start) ? start : 0;
            }
            else if (number > 0 && line.Length > 0 && line[0] is '+' or ' ')
            {
                if (wanted.Contains(path) && line.Length <= 1025)
                {
                    if (!byPath.TryGetValue(path, out var lines)) byPath[path] = lines = [];
                    lines.Add(new(number, line[1..]));
                }
                number++;
            }
        }
        var excerpts = new List<Excerpt>();
        var budget = 16_000;
        foreach (var request in requests)
        {
            List<SourceLine> selected = [];
            if (budget > 0 && byPath.TryGetValue(request.Path, out var lines))
            {
                // Keep small candidate hunks together so the final reviewer can also assess adjacent operations.
                IEnumerable<SourceLine> context = lines;
                if (lines.Count > 24 || lines.Sum(l => (long)l.Text.Length + 40) > 2400)
                {
                    var match = lines.MaxBy(l => Words(l.Text).Count(request.Terms.Contains))!;
                    context = lines.Where(l => Math.Abs((long)l.Number - match.Number) <= 2);
                }
                foreach (var line in context)
                {
                    if (line.Text.Length + 40 > budget) break;
                    budget -= line.Text.Length + 40;
                    selected.Add(line);
                }
            }
            excerpts.Add(new(request.Index, request.Path, [..selected]));
        }
        return excerpts;
    }
    private static HashSet<string> Words(string text) => Regex.Matches(text, @"[A-Za-z_][\w.]*")
        .Select(m => m.Value).ToHashSet(StringComparer.Ordinal);
}
