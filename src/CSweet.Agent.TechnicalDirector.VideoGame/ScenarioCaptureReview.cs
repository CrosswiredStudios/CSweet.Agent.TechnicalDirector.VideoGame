using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;
using CSweet.Agent.SDK;

namespace CSweet.Agent.TechnicalDirector.VideoGame;

// One instance per authorized candidate. Offsets address the original diff, including its side marker.
internal sealed class ScenarioCaptureReview
{
    private static readonly JsonSerializerOptions PromptJson = new(JsonSerializerDefaults.Web)
        { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private sealed record Judgment(int Start, int End, JsonObject Evidence);
    private sealed record Capture(string Build, string Digest, List<Judgment> Judgments);
    private sealed record Occurrence(int Offset, string Line, Capture Capture, int MeasurementStart, string? DocumentClaims);
    private readonly Dictionary<string, List<Occurrence>> _files = new(StringComparer.Ordinal);
    private readonly HashSet<Capture> _repeated;

    // The scenario runner discovers active records anywhere in the source tree.
    // A Markdown path only makes a file eligible for inspection, never for reuse.
    internal static bool IsRecord(string file) =>
        file.EndsWith(".md", StringComparison.OrdinalIgnoreCase) ||
        file.EndsWith(".md\"", StringComparison.OrdinalIgnoreCase);

    internal ScenarioCaptureReview(string patch)
    {
        var copies = new Dictionary<string, Capture>(StringComparer.Ordinal);
        string? file = null;
        var fileStart = 0;
        int? addedStart = null, removedStart = null;
        for (var pos = 0; pos < patch.Length;)
        {
            var end = patch.IndexOf('\n', pos);
            if (end < 0) end = patch.Length;
            var line = patch.AsSpan(pos, end - pos).TrimEnd('\r');
            if (line.StartsWith("diff --git ", StringComparison.Ordinal))
            {
                file = line[11..].ToString();
                fileStart = pos;
                addedStart = removedStart = null;
            }
            else if (file is not null && IsRecord(file) && line.Length > 1 && line[0] is '+' or '-' or ' ')
            {
                // The runner emits readable tables before the raw capture. A marker alone
                // cannot identify a record. Bind it to a parsed capture on the same diff side.
                if (line[1..] is BrowserScenarios.RecordBegin or BrowserScenarios.RecordEnd)
                {
                    int? start = line[1..] is BrowserScenarios.RecordBegin ? pos - fileStart : null;
                    if (line[0] != '-') addedStart = start;
                    if (line[0] != '+') removedStart = start;
                }
                if (!line[1..].StartsWith("{\"contract\":", StringComparison.Ordinal))
                {
                    pos = end + 1;
                    continue;
                }
                var raw = line.ToString();
                if (!copies.TryGetValue(raw, out var capture))
                {
                    try
                    {
                        using var doc = JsonDocument.Parse(raw[1..]);
                        var root = doc.RootElement;
                        if (root.TryGetProperty("contract", out var contract) && contract.ValueKind == JsonValueKind.Number &&
                            contract.TryGetInt32(out var version) && version == BrowserScenarios.ContractVersion &&
                            root.EnumerateObject().Select(p => p.Name).Distinct(StringComparer.Ordinal).Count() == root.EnumerateObject().Count() &&
                            root.TryGetProperty("build", out var build) && build.ValueKind == JsonValueKind.String &&
                            build.GetString() is { Length: 64 } id && id.All(Uri.IsHexDigit) &&
                            root.TryGetProperty("scenarios", out var scenarios) && scenarios.ValueKind == JsonValueKind.Array &&
                            scenarios.GetArrayLength() > 0 && scenarios.EnumerateArray().All(s => s.ValueKind == JsonValueKind.Object))
                            copies[raw] = capture = new(id, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(raw[1..]))), []);
                    }
                    catch (JsonException) { } // Malformed evidence stays visible in the ordinary review.
                }
                if (capture is not null)
                {
                    if (!_files.TryGetValue(file, out var spans)) _files[file] = spans = [];
                    var begin = line[0] == '-' ? removedStart : addedStart;
                    // Carry a bounded excerpt from the same file to subsequent table sections.
                    // Preserve the diff markers so removed claims remain distinguishable.
                    var claims = begin is int marker
                        ? patch.Substring(fileStart + Math.Max(0, marker - 4096), Math.Min(marker, 4096)) : null;
                    spans.Add(new(pos - fileStart, raw, capture, begin ?? pos - fileStart, claims));
                }
            }
            pos = end + 1;
        }
        _repeated = _files.Values.SelectMany(items => items).GroupBy(item => item.Capture)
            .Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet();
    }

    internal bool ContainsMeasurements(JsonElement page, out string? documentClaims)
    {
        documentClaims = null;
        if (!_files.TryGetValue(page.GetProperty("file").GetString()!, out var spans)) return false;
        var offset = page.GetProperty("offset").GetInt32();
        var end = offset + page.GetProperty("text").GetString()!.Length;
        documentClaims = spans.FirstOrDefault(s => s.MeasurementStart < offset && offset < s.Offset)?.DocumentClaims;
        return spans.Any(s => s.MeasurementStart < end && offset < s.Offset + s.Line.Length);
    }

    internal async Task<ChatResponse?> ReviewAsync(ChatMessage[] messages, ChatOptions options, IChatClient client,
        JsonElement page, CancellationToken ct)
    {
        var file = page.GetProperty("file").GetString()!;
        if (!_files.TryGetValue(file, out var spans)) return null;
        var text = page.GetProperty("text").GetString()!;
        var offset = page.GetProperty("offset").GetInt32();
        var prose = new StringBuilder();
        var consumed = 0;
        var evidence = new List<JsonObject>();
        var containsProse = false;
        foreach (var span in spans)
        {
            if (!_repeated.Contains(span.Capture)) continue;
            var start = Math.Max(offset, span.Offset);
            var end = Math.Min(offset + text.Length, span.Offset + span.Line.Length);
            if (end <= start) continue;
            if (!text.AsSpan(start - offset, end - start).SequenceEqual(span.Line.AsSpan(start - span.Offset, end - start)))
                throw new InvalidOperationException("The indexed capture differs from the assigned review section.");
            var before = text[consumed..(start - offset)];
            prose.Append(before);
            containsProse |= !string.IsNullOrWhiteSpace(before);
            // The host supplies bounded sections; only gaps without an actual model judgment need inference.
            for (var pos = start - span.Offset; pos < end - span.Offset;)
            {
                var prior = span.Capture.Judgments.FirstOrDefault(j => j.Start <= pos && pos < j.End);
                if (prior is null)
                {
                    var stop = span.Capture.Judgments.Where(j => j.Start > pos).Select(j => j.Start)
                        .Append(end - span.Offset).Min();
                    var raw = span.Line[pos..stop];
                    var slice = WithPage(messages, raw, span.Offset + pos, new { build = span.Capture.Build,
                        sha256 = span.Capture.Digest, diffSide = span.Line[0], captureOffset = pos }, shared: true);
                    // This judgment is shared across documents. It must depend only on the
                    // measurement, its diff side and the ticket, never on one copy's Git history.
                    var response = await client.GetResponseAsync(slice, options, ct);
                    var notes = ReadJudgment(response);
                    if (notes is null)
                        return response; // The normal SDK schema-correction loop receives the failed judgment.
                    prior = new(pos, stop, notes);
                    span.Capture.Judgments.Add(prior);
                }
                var clippedEnd = Math.Min(end - span.Offset, prior.End);
                evidence.Add(new JsonObject { ["build"] = span.Capture.Build, ["sha256"] = span.Capture.Digest,
                    ["side"] = span.Line[0].ToString(), ["reviewedFrom"] = prior.Start, ["reviewedTo"] = prior.End,
                    ["judgment"] = prior.Evidence.DeepClone() });
                prose.Append($"[capture evidence {evidence.Count}]");
                pos = clippedEnd;
            }
            consumed = end - offset;
        }
        if (evidence.Count == 0) return null;
        var tail = text[consumed..];
        prose.Append(tail);
        // Different lengths of surrounding prose shift the page boundaries in each copy.
        // Reassemble already judged slices without another model call. If the union exceeds
        // the response contract, use the ordinary synthesis with all findings preserved.
        if (!containsProse && string.IsNullOrWhiteSpace(tail) && Combine(evidence) is { } combined)
            return new(new ChatMessage(ChatRole.Assistant, combined));
        var request = WithPage(messages, prose.ToString(), offset, evidence);
        var review = await client.GetResponseAsync(request, options, ct);
        var blockers = evidence.SelectMany(e => e["judgment"]!["blockingFindings"]!.AsArray()).ToList();
        if (blockers.Count == 0) return review;
        var pageJudgment = ReadJudgment(review);
        if (pageJudgment?["blockingFindings"] is not JsonArray findings) return review;
        foreach (var blocker in blockers)
            if (!findings.Any(f => JsonNode.DeepEquals(f, blocker))) findings.Add(blocker!.DeepClone());
        return new(new ChatMessage(ChatRole.Assistant, pageJudgment.ToJsonString())) { FinishReason = review.FinishReason };
    }

    private static string? Combine(List<JsonObject> evidence)
    {
        var notes = evidence.Select(e => e["judgment"]!.AsObject()).ToArray();
        if (notes.Length == 1) return notes[0].ToJsonString();
        var summary = string.Join("\n", notes.Select(n => n["summary"]!.GetValue<string>()).Distinct(StringComparer.Ordinal));
        if (summary.Length > 16000) return null;
        var merged = new JsonObject { ["summary"] = summary };
        foreach (var key in new[] { "observations", "questions", "blockingFindings" })
        {
            var values = new JsonArray();
            foreach (var value in notes.SelectMany(n => n[key]!.AsArray()))
            {
                if (values.Any(v => JsonNode.DeepEquals(v, value))) continue;
                if (values.Count == 16) return null;
                values.Add(value!.DeepClone());
            }
            merged[key] = values;
        }
        var json = merged.ToJsonString(PromptJson);
        return json.Length <= 128000 ? json : null;
    }

    private static JsonObject? ReadJudgment(ChatResponse response)
    {
        static bool Text(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) &&
            !string.IsNullOrWhiteSpace(s) && s.Length <= 16000;
        try
        {
            if (response.FinishReason == ChatFinishReason.Length || response.Text.Length > 128000 ||
                JsonNode.Parse(response.Text) is not JsonObject value) return null;
            return value.Count == 4 && Text(value["summary"]) &&
                value["observations"] is JsonArray { Count: <= 16 } observations && observations.All(Text) &&
                value["questions"] is JsonArray { Count: <= 16 } questions && questions.All(Text) &&
                value["blockingFindings"] is JsonArray { Count: <= 16 } findings && findings.All(f => f is JsonObject { Count: 4 } &&
                    Text(f["path"]) && f["path"]!.GetValue<string>().Length <= 2048 &&
                    Text(f["problem"]) && Text(f["evidence"]) && Text(f["correction"])) ? value : null;
        }
        catch (Exception e) when (e is JsonException or ArgumentException) { return null; }
    }

    internal string ForSourceRead(string path, string text)
    {
        if (!text.StartsWith("{\"contract\":", StringComparison.Ordinal)) return text;
        foreach (var (file, spans) in _files)
        {
            if (!file.EndsWith(" b/" + path, StringComparison.Ordinal)) continue;
            foreach (var span in spans)
            {
                if (span.Line[0] == '-' || !span.Line.AsSpan(1).SequenceEqual(text)) continue;
                var notes = span.Capture.Judgments;
                if (notes.Sum(j => j.End - j.Start) == span.Line.Length)
                    return JsonSerializer.Serialize(new { build = span.Capture.Build, sha256 = span.Capture.Digest,
                        reviewedCapture = notes.OrderBy(j => j.Start).Select(j => j.Evidence) }, PromptJson);
            }
        }
        return text;
    }

    private static ChatMessage[] WithPage(ChatMessage[] original, string text, int offset, object evidence, bool shared = false)
    {
        var data = JsonNode.Parse(original[1].Text!)!.AsObject();
        if (shared) data.Remove("documentClaims");
        var page = data["page"]!;
        page["text"] = text;
        page["offset"] = offset;
        data["captureEvidence"] = JsonSerializer.SerializeToNode(evidence);
        var messages = (ChatMessage[])original.Clone();
        messages[1] = new(ChatRole.User, data.ToJsonString(PromptJson));
        return messages;
    }
}
