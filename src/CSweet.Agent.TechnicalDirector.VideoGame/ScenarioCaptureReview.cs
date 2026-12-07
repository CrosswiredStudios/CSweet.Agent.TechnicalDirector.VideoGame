using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;

namespace CSweet.Agent.TechnicalDirector.VideoGame;

// One instance per authorized candidate. Offsets address the original diff, including its side marker.
internal sealed class ScenarioCaptureReview
{
    private static readonly JsonSerializerOptions PromptJson = new(JsonSerializerDefaults.Web)
        { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private sealed record Judgment(int Start, int End, JsonObject Evidence);
    private sealed record Capture(string Build, string Digest, List<Judgment> Judgments);
    private sealed record Occurrence(int Offset, string Line, Capture Capture);
    private readonly Dictionary<string, List<Occurrence>> _files = new(StringComparer.Ordinal);

    internal static bool IsRecord(string file) =>
        (file.StartsWith("a/docs/scenario-records/", StringComparison.Ordinal) && file.Contains(".md b/docs/scenario-records/", StringComparison.Ordinal)
        || file.StartsWith("a/docs/qa/", StringComparison.Ordinal) && file.Contains(".md b/docs/qa/", StringComparison.Ordinal))
        && file.EndsWith(".md", StringComparison.Ordinal);

    internal ScenarioCaptureReview(string patch)
    {
        var copies = new Dictionary<string, Capture>(StringComparer.Ordinal);
        string? file = null;
        var fileStart = 0;
        for (var pos = 0; pos < patch.Length;)
        {
            var end = patch.IndexOf('\n', pos);
            if (end < 0) end = patch.Length;
            var line = patch.AsSpan(pos, end - pos).TrimEnd('\r');
            if (line.StartsWith("diff --git ", StringComparison.Ordinal))
            {
                file = line[11..].ToString();
                fileStart = pos;
            }
            else if (file is not null && IsRecord(file) && line.Length > 1 && line[0] is '+' or '-' or ' '
                && line[1..].StartsWith("{\"contract\":", StringComparison.Ordinal))
            {
                var raw = line.ToString();
                if (!copies.TryGetValue(raw, out var capture))
                {
                    try
                    {
                        using var doc = JsonDocument.Parse(raw[1..]);
                        var root = doc.RootElement;
                        if (root.TryGetProperty("build", out var build) && build.ValueKind == JsonValueKind.String &&
                            build.GetString() is { Length: 64 } id && id.All(Uri.IsHexDigit) &&
                            root.TryGetProperty("scenarios", out var scenarios) && scenarios.ValueKind == JsonValueKind.Array)
                            copies[raw] = capture = new(id, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(raw[1..]))), []);
                    }
                    catch (JsonException) { } // Malformed evidence stays visible in the ordinary review.
                }
                if (capture is not null)
                {
                    if (!_files.TryGetValue(file, out var spans)) _files[file] = spans = [];
                    spans.Add(new(pos - fileStart, raw, capture));
                }
            }
            pos = end + 1;
        }
        var repeated = _files.Values.SelectMany(items => items).GroupBy(item => item.Capture)
            .Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet();
        foreach (var spans in _files.Values) spans.RemoveAll(span => !repeated.Contains(span.Capture));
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
                        sha256 = span.Capture.Digest, diffSide = span.Line[0], captureOffset = pos });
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
        if (!containsProse && string.IsNullOrWhiteSpace(tail) && evidence.Count == 1)
            return new(new ChatMessage(ChatRole.Assistant, evidence[0]["judgment"]!.ToJsonString()));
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

    private static JsonObject? ReadJudgment(ChatResponse response)
    {
        static bool Text(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s);
        try
        {
            if (response.FinishReason == ChatFinishReason.Length || JsonNode.Parse(response.Text) is not JsonObject value) return null;
            return value.Count == 4 && Text(value["summary"]) &&
                value["observations"] is JsonArray observations && observations.All(Text) &&
                value["questions"] is JsonArray questions && questions.All(Text) &&
                value["blockingFindings"] is JsonArray findings && findings.All(f => f is JsonObject { Count: 4 } &&
                    Text(f["path"]) && Text(f["problem"]) && Text(f["evidence"]) && Text(f["correction"])) ? value : null;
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

    private static ChatMessage[] WithPage(ChatMessage[] original, string text, int offset, object evidence)
    {
        var data = JsonNode.Parse(original[1].Text!)!.AsObject();
        var page = data["page"]!;
        page["text"] = text;
        page["offset"] = offset;
        data["captureEvidence"] = JsonSerializer.SerializeToNode(evidence);
        var messages = (ChatMessage[])original.Clone();
        messages[1] = new(ChatRole.User, data.ToJsonString(PromptJson));
        return messages;
    }
}
