using System.Text.Json;
using System.Text.RegularExpressions;

namespace CSweet.Agent.TechnicalDirector.VideoGame;

// Preserve bounded executable evidence for the independent decision. QA prose and receipts
// can summarize a positive case while omitting a failing negative case in the source.
internal sealed class BrowserInteractionReviewEvidence
{
    private readonly List<object> excerpts = [];
    private readonly HashSet<string> seen = new(StringComparer.Ordinal);
    private int characters;

    internal void Observe(JsonElement request)
    {
        if (characters >= 14_000 || !request.TryGetProperty("page", out var page) ||
            !request.TryGetProperty("scope", out var scope) || !scope.TryGetProperty("verifications", out var checks) ||
            checks.ValueKind != JsonValueKind.Array || !checks.EnumerateArray().Any(c =>
                c.TryGetProperty("kind", out var kind) && kind.GetString() == "browser-interaction")) return;
        ObserveSource(page.GetProperty("file").GetString() ?? "", page.GetProperty("text").GetString()!, page.GetProperty("offset").GetInt32());
    }

    internal void ObserveSource(string file, string text, int offset)
    {
        if (!Regex.IsMatch(file, @"\.(?:[cm]?[jt]sx?)$")) return;
        var lines = text.Split('\n');
        for (int i = 0; i < lines.Length && characters < 14_000; i++)
        {
            var line = lines[i];
            if (!line.StartsWith('+') || line.StartsWith("+++", StringComparison.Ordinal)) continue;
            bool listener = Regex.IsMatch(line, @"addEventListener\s*\(\s*['""](key|pointer|mouse|click)|\b(?:handle|on)(?:Key|Pointer|Mouse)\w*\s*=");
            bool assertion = Regex.IsMatch(line, @"\bif\s*\([^\n]{0,240}(?:AtEntry|[Cc]aptures?\.length|[Cc]ount|[Vv]elocity|[Ss]peed)\b");
            // The listener may delegate acceptance to a separate function. Include the gate and its inputs.
            bool gate = Regex.IsMatch(line, @"\b(?:const|let|var)\s+(?:accepted|allowed|shouldHandle|shouldDispatch|canLaunch)\b");
            if (!listener && !assertion && !gate) continue;
            int start = Math.Max(0, i - (gate ? 14 : 2)), end = Math.Min(lines.Length, i + (listener ? 12 : 5));
            var sample = string.Join("\n", lines[start..end].Select(s => s[..Math.Min(s.Length, 200)]));
            if (!seen.Add(file + "\n" + line.Trim()) || characters + sample.Length > 14_000) continue;
            excerpts.Add(new { file, sectionOffset = offset, text = sample });
            characters += sample.Length;
            i = end - 1;
        }
    }

    internal string? ForDecision() => excerpts.Count == 0 ? null : JsonSerializer.Serialize(excerpts);
}
