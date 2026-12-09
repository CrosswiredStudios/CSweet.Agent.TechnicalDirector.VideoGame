using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CSweet.Agent.TechnicalDirector.VideoGame;

internal sealed class ReviewTestSources
{
    private readonly Dictionary<string, SortedDictionary<int, string>> pages = new(StringComparer.Ordinal);

    internal CriterionReportEvidence Reports { get; } = new();

    internal static bool IsTest(string path) => Regex.IsMatch(path,
        @"(?:^|/)(?:tests?|__tests__|specs?)/|(?:^|[/._-])(?:test|spec)[._-]|(?:^|/)scripts/(?:verify|check)(?:[-_.])|[._-]scenarios?\.|(?:Tests?|Specs?)\.[^/]+$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    internal void Observe(JsonElement data)
    {
        if (!data.TryGetProperty("page", out var page)) return;
        var file = page.GetProperty("file").GetString()!;
        Reports.Observe(file, page.GetProperty("text").GetString()!);
        if (!IsTest(file)) return;
        if (!pages.TryGetValue(file, out var sections)) pages[file] = sections = new();
        sections[page.GetProperty("offset").GetInt32()] = page.GetProperty("text").GetString()!;
    }

    internal sealed record TestSource(string File, bool Complete, string Text);

    internal async Task<List<TestSource>> ForDecisionAsync(JsonElement decision, Func<CancellationToken, Task<string>>? readPatch, BrowserInteractionReviewEvidence interactions, CancellationToken ct)
    {
        var names = pages.Keys.ToHashSet(StringComparer.Ordinal);
        var condensed = false;
        foreach (var note in decision.GetProperty("pages").EnumerateArray())
            if (!note.TryGetProperty("file", out var file)) condensed = true;
            else if (IsTest(file.GetString()!)) names.Add(file.GetString()!);
        var result = names.Select(name => pages.TryGetValue(name, out var sections)
            ? Read(name, string.Concat(sections.Values)) : new TestSource(name, false, "")).ToList();
        if (readPatch is not null && (condensed || result.Any(s => !s.Complete)))
        {
            var patch = await readPatch(ct);
            result.Clear();
            var browser = decision.GetProperty("reference").GetProperty("planning").TryGetProperty("verifications", out var checks) &&
                checks.ValueKind == JsonValueKind.Array && checks.EnumerateArray().Any(c => c.GetProperty("kind").GetString() == "browser-interaction");
            var offset = 0;
            foreach (var part in Regex.Split(patch, "(?m)(?=^diff --git )"))
            {
                var start = offset;
                offset += part.Length;
                if (!part.StartsWith("diff --git ", StringComparison.Ordinal)) continue;
                var name = part[11..].Split('\n', 2)[0].TrimEnd('\r');
                Reports.Observe(name, part);
                if (IsTest(name)) result.Add(Read(name, part));
                else if (browser) interactions.ObserveSource(name, part, start);
            }
        }
        return result;
    }

    private static TestSource Read(string name, string patch)
    {
        var text = new StringBuilder();
        var hunk = false;
        var lastAdded = false;
        foreach (var line in patch.Split('\n'))
        {
            if (line.StartsWith("@@ ", StringComparison.Ordinal)) { hunk = true; continue; }
            if (!hunk || line.Length == 0) continue;
            if (line.StartsWith(@"\ No newline", StringComparison.Ordinal))
            {
                if (lastAdded && text.Length > 0) text.Length--;
                continue;
            }
            lastAdded = line[0] is '+' or ' ';
            if (lastAdded) text.Append(line.AsSpan(1)).Append('\n');
        }
        var source = text.ToString();
        var bytes = Encoding.UTF8.GetBytes(source);
        var index = Regex.Match(patch, @"(?m)^index [a-f0-9]+\.\.([a-f0-9]+)");
        var digest = index.Groups[1].Value;
        var content = Encoding.ASCII.GetBytes($"blob {bytes.Length}\0").Concat(bytes).ToArray();
        var complete = digest.Length >= 7 && (Convert.ToHexStringLower(SHA1.HashData(content)).StartsWith(digest, StringComparison.Ordinal) ||
            Convert.ToHexStringLower(SHA256.HashData(content)).StartsWith(digest, StringComparison.Ordinal));
        return new(name, complete, source);
    }
}
