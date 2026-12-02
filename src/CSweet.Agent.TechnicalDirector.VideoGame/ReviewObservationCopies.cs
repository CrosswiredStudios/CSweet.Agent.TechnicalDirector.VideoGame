using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;

namespace CSweet.Agent.TechnicalDirector.VideoGame;

// Scoped to one independent review. Each cached section must also stand alone after a later revision.
internal sealed class ReviewObservationCopies
{
    internal sealed record Section(string File, int Offset, string Text);
    internal sealed record Evidence(string Summary, string[] Questions);
    private sealed record Judgment(int Start, int End, Evidence? Result);
    private sealed class ObservedFile
    {
        public StringBuilder Text { get; } = new();
        public List<Judgment> Judgments { get; } = [];
        public string? CompleteText { get; set; }
    }
    private readonly Dictionary<string, ObservedFile> _files = new(StringComparer.Ordinal);

    internal static Section? Read(ChatMessage[] messages)
    {
        if (messages.Length != 2 || messages[1].Role != ChatRole.User) return null;
        JsonNode? request;
        try { request = JsonNode.Parse(messages[1].Text); }
        catch (JsonException) { return null; }
        if (request is not JsonObject || request["page"] is not JsonObject page ||
            page["file"]?.GetValue<string>() is not { } file || !file.StartsWith("a/docs/qa/", StringComparison.Ordinal) ||
            !file.EndsWith(".md", StringComparison.Ordinal) || !file.Contains(" b/docs/qa/", StringComparison.Ordinal)) return null;
        return new(file, page["offset"]!.GetValue<int>(), page["text"]!.GetValue<string>());
    }

    internal void Remember(Section section, ChatResponse response)
    {
        Evidence? result = null;
        try
        {
            using var reply = JsonDocument.Parse(response.Text);
            var page = reply.RootElement;
            if (page.GetProperty("blockingFindings").GetArrayLength() == 0)
            {
                var observations = page.GetProperty("observations").EnumerateArray().Select(x => x.GetString());
                var facts = string.Join(" ", new[] { page.GetProperty("summary").GetString() }.Concat(observations));
                var questions = page.GetProperty("questions").EnumerateArray().Select(q => q.GetString()!).ToArray();
                if (facts.Length is > 0 and <= 1800 && questions.All(q => q is { Length: <= 1000 }))
                    result = new(facts, questions);
            }
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or KeyNotFoundException) { return; }
        if (!_files.TryGetValue(section.File, out var entry)) _files.Add(section.File, entry = new());
        // Earlier cached SDK receipts may leave gaps. Only contiguous, actually reviewed bytes qualify.
        if (entry.Text.Length != section.Offset) return;
        entry.Text.Append(section.Text);
        entry.Judgments.Add(new(section.Offset, entry.Text.Length, result));
        entry.CompleteText = null;
    }

    internal Evidence? RepeatedEvidence(Section section)
    {
        // A page can begin in the middle of a removed capture or of an added capture.
        // Bind the excerpt to that line's diff side and candidate build before reusing it.
        if (section.Text.Length < 1024 || section.Text.Contains('\n') ||
            !_files.TryGetValue(section.File, out var current) || current.Text.Length != section.Offset)
            return null;
        var header = CaptureHeader(current.CompleteText ??= current.Text.ToString(), section.Offset);
        if (header is null) return null;
        foreach (var (file, entry) in _files)
        {
            if (file == section.File) continue;
            var previous = entry.CompleteText ??= entry.Text.ToString();
            var start = previous.IndexOf(section.Text, StringComparison.Ordinal);
            if (start < 0 || CaptureHeader(previous, start) != header) continue;
            var end = start + section.Text.Length;
            var judgments = entry.Judgments.Where(j => j.End > start && j.Start < end).ToArray();
            if (judgments.Length == 0 || judgments.Any(j => j.Result is null)) continue;
            var notes = string.Join(" ", judgments.Select(j => j.Result!.Summary).Distinct());
            var questions = judgments.SelectMany(j => j.Result!.Questions).Distinct().ToArray();
            if (notes.Length > 3600 || questions.Length > 16) continue;
            return new($"Identical {section.Text.Length}-character QA excerpt in {file} at offset {start}. " +
                $"The encompassing sections recorded these observations: {notes}", questions);
        }
        return null;
    }

    private static string? CaptureHeader(string text, int offset)
    {
        if (offset == 0) return null;
        var start = text.LastIndexOf('\n', offset - 1) + 1;
        var prefix = text.Substring(start, Math.Min(offset - start, 128));
        var match = Regex.Match(prefix, """^[+ -]\{"contract":[0-9]+,"build":"[a-fA-F0-9]{64}",""");
        return match.Success ? match.Value : null;
    }
}
