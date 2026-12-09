using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;

namespace CSweet.Agent.TechnicalDirector.VideoGame;

// A published passing measurement with two explicit "not measured" operands is independently
// observable. Require the same named criterion check in current blob-verified source as well.
internal sealed class CriterionReportEvidence
{
    private readonly HashSet<string> reported = new(StringComparer.Ordinal);
    internal sealed record Error(string Path, string Problem, string Evidence, string Correction);

    internal void Observe(string file, string patch)
    {
        if (!file.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) return;
        foreach (var line in patch.Split('\n'))
        {
            if (!line.StartsWith("+|", StringComparison.Ordinal) && !line.StartsWith(" |", StringComparison.Ordinal)) continue;
            var cells = line[2..].Split('|', StringSplitOptions.TrimEntries);
            if (cells.Length != 8 || cells[2] != "equals" || cells[6] != "pass" || cells[3] != cells[4] ||
                cells[3] != "not-measured-in-this-run" || cells[0].Length is 0 or > 300 ||
                !cells[0].Contains(" is measured ", StringComparison.Ordinal)) continue;
            reported.Add(cells[0]);
        }
    }

    internal List<Error> Confirm(IEnumerable<ReviewTestSources.TestSource> tests)
    {
        var errors = new List<Error>();
        foreach (var test in tests.Where(t => t.Complete))
        {
            var matches = new List<string>();
            foreach (Match check in Regex.Matches(test.Text,
                """(?m)^\s*name:\s*['"](?<name>[^'"\r\n]+)['"],\s*expected:\s*(?<marker>[A-Z_]+),\s*observed:\s*\k<marker>,\s*comparison:\s*['"]equals['"],\s*evidence:\s*\[[^\]\r\n]*\],\s*criterion:\s*[A-Za-z_]"""))
            {
                var name = check.Groups["name"].Value;
                if (reported.Contains(name) && Regex.IsMatch(test.Text,
                    """\bconst\s+""" + Regex.Escape(check.Groups["marker"].Value) + """\s*=\s*['"]not-measured-in-this-run['"]"""))
                    matches.Add(name);
            }
            if (matches.Count == 0) continue;
            var header = test.File.LastIndexOf(" b/", StringComparison.Ordinal);
            var path = header >= 0 ? test.File[(header + 3)..] : test.File;
            errors.Add(new(path, "Criterion evidence marks an unmeasured check as passed.",
                "The report marks the following current criterion checks as pass when expected and observed both equal not-measured-in-this-run: " +
                string.Join(", ", matches.Distinct().Take(6)), "Record an unmeasured clause as skipped or omit the passing criterion assertion."));
        }
        return errors;
    }

    internal static void Preserve(ChatResponse response, IReadOnlyList<Error> errors, JsonElement decision)
    {
        if (errors.Count == 0) return;
        JsonObject? answer;
        try { answer = JsonNode.Parse(response.Text) as JsonObject; }
        catch (JsonException) { return; } // The SDK owns malformed reply recovery.
        if (answer?["additionalFindings"] is not JsonArray extra || answer["resolutions"] is not JsonArray resolutions ||
            !decision.TryGetProperty("findings", out var findings) || resolutions.Count != findings.GetArrayLength()) return;
        var changed = false;
        foreach (var error in errors)
        {
            bool Same(JsonNode? issue)
            {
                if (issue is not JsonObject obj || obj["path"]?.ToString()?.TrimStart('/') is not { } path ||
                    !(path == error.Path || path == "b/" + error.Path)) return false;
                var text = obj.ToJsonString().Replace('_', '-');
                return text.Contains("not-measured", StringComparison.OrdinalIgnoreCase) ||
                    text.Contains("unmeasured", StringComparison.OrdinalIgnoreCase);
            }
            if (extra.Any(Same) || Enumerable.Range(0, resolutions.Count).Any(i =>
                resolutions[i]?["disposition"]?.ToString() == "unresolved" &&
                Same(JsonNode.Parse(findings[i].GetProperty("finding").GetRawText())))) continue;
            extra.Add(JsonSerializer.SerializeToNode(error, JsonSerializerOptions.Web));
            changed = true;
        }
        if (changed)
        {
            answer["summary"] = (answer["summary"]?.ToString()?.TrimEnd('.') + ". Correct the passing criterion record for an unmeasured check.").TrimStart('.', ' ');
            response.Messages.Last().Contents = [new TextContent(answer.ToJsonString())];
        }
    }
}
