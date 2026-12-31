using System.Net.Http.Json;
using System.Text.Json;

namespace CSweet.Agent.TechnicalDirector.VideoGame.Tests;

public class LocalReviewFactAttribute : FactAttribute
{
    public LocalReviewFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CSWEET_REVIEW_MODEL_URL")) ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CSWEET_REVIEW_MODEL")))
            Skip = "Set CSWEET_REVIEW_MODEL_URL and CSWEET_REVIEW_MODEL to exercise a local inference server.";
    }
}

public class TicketReplayFactAttribute : LocalReviewFactAttribute
{
    public TicketReplayFactAttribute()
    {
        if (!File.Exists(Environment.GetEnvironmentVariable("CSWEET_REVIEW_FIXTURE")))
            Skip = "Supply a captured ticket publication with CSWEET_REVIEW_FIXTURE.";
    }
}

public sealed class FindingReplayFactAttribute : TicketReplayFactAttribute
{
    public FindingReplayFactAttribute()
    {
        if (Skip is null && !JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(Environment.GetEnvironmentVariable("CSWEET_REVIEW_FIXTURE")!))
            .TryGetProperty("expectedFindingOutcome", out _))
            Skip = "Supply a single-finding control with an independently established verdict.";
    }
}

// Test-only adapter. The real agent emits the messages and structured response schema. Only the
// opt-in fixtures use this path. All durable work and Git capabilities stay in memory.
internal sealed class LocalReviewModel(bool usePlatformSchema = false) : IDisposable
{
    private readonly HttpClient http = new() { Timeout = TimeSpan.FromMinutes(15) };
    public int Calls { get; private set; }
    public int InputTokens { get; private set; }
    public int OutputTokens { get; private set; }
    public int EvidenceReads { get; private set; }
    public void ResetUsage() => Calls = InputTokens = OutputTokens = EvidenceReads = 0;

    public async Task<JsonElement> ReplyAsync(JsonElement request, CancellationToken ct)
    {
        var endpoint = Environment.GetEnvironmentVariable("CSWEET_REVIEW_MODEL_URL")!.TrimEnd('/') + "/chat/completions";
        var messages = new List<object>();
        var instructions = new List<string>();
        foreach (var message in request.GetProperty("messages").EnumerateArray())
        {
            if (usePlatformSchema && message.GetProperty("role").GetString() == "system")
            {
                instructions.Add(message.GetProperty("text").GetString()!);
                continue;
            }
            var calls = new List<object>();
            var results = new List<object>();
            foreach (var part in message.GetProperty("contents").EnumerateArray())
            {
                switch (part.GetProperty("kind").GetString())
                {
                    case "function_call":
                        calls.Add(new { id = part.GetProperty("callId"), type = "function",
                            function = new { name = part.GetProperty("name"), arguments = part.GetProperty("arguments").GetRawText() } });
                        break;
                    case "function_result":
                        results.Add(new { role = "tool", tool_call_id = part.GetProperty("callId"),
                            content = part.GetProperty("result").ToString() });
                        break;
                }
            }
            if (calls.Count > 0)
                messages.Add(new { role = "assistant", content = message.GetProperty("text"), tool_calls = calls });
            else if (results.Count == 0)
                messages.Add(new { role = message.GetProperty("role"), content = message.GetProperty("text") });
            messages.AddRange(results);
        }
        // Match PlatformLlmCapabilityHandler on tool-enabled reviews. The schema guides the
        // final reply without forcing intermediate Git tool calls through the verdict schema.
        if (usePlatformSchema && request.TryGetProperty("responseSchema", out var contract) && contract.ValueKind == JsonValueKind.Object)
            instructions.Add($"For the final answer, return only JSON that conforms to this schema:\n{contract.GetRawText()}");
        if (instructions.Count > 0) messages.Insert(0, new { role = "system", content = string.Join("\n\n", instructions) });
        var body = JsonSerializer.SerializeToNode(new { model = Environment.GetEnvironmentVariable("CSWEET_REVIEW_MODEL"), messages, temperature = 0,
            max_tokens = usePlatformSchema ? 32000 : Environment.GetEnvironmentVariable("CSWEET_REVIEW_FIXTURE") is null ? 4096 : 32768 })!.AsObject();
        if (request.TryGetProperty("tools", out var tools) && tools.ValueKind == JsonValueKind.Array && tools.GetArrayLength() > 0)
            body["tools"] = JsonSerializer.SerializeToNode(tools.EnumerateArray().Select(tool => new { type = "function",
                function = new { name = tool.GetProperty("name"), description = tool.GetProperty("description"),
                    parameters = tool.GetProperty("jsonSchema") } }));
        if (!usePlatformSchema && request.TryGetProperty("responseSchema", out var schema) && schema.ValueKind == JsonValueKind.Object)
            body["response_format"] = JsonSerializer.SerializeToNode(new { type = "json_schema", json_schema = new { name = "technical_review", schema } });
        if (request.TryGetProperty("reasoningEffort", out var effort) &&
            effort.Deserialize<Microsoft.Extensions.AI.ReasoningEffort?>() is { } level)
            body["reasoning_effort"] = level.ToString().ToLowerInvariant();
        using var response = await http.PostAsJsonAsync(endpoint, body, ct);
        response.EnsureSuccessStatusCode();
        var reply = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        var choice = reply.GetProperty("choices")[0];
        var usage = reply.GetProperty("usage");
        Calls++;
        InputTokens += usage.GetProperty("prompt_tokens").GetInt32();
        OutputTokens += usage.GetProperty("completion_tokens").GetInt32();
        var answer = choice.GetProperty("message");
        var contents = new List<object>();
        if (answer.TryGetProperty("tool_calls", out var toolCalls) && toolCalls.ValueKind == JsonValueKind.Array)
            foreach (var call in toolCalls.EnumerateArray())
            {
                var function = call.GetProperty("function");
                contents.Add(new { kind = "function_call", callId = call.GetProperty("id"), name = function.GetProperty("name"),
                    arguments = JsonSerializer.Deserialize<JsonElement>(function.GetProperty("arguments").GetString()!) });
            }
        EvidenceReads += contents.Count;
        if (Environment.GetEnvironmentVariable("CSWEET_REVIEW_USAGE_LOG") is { Length: > 0 } path)
        {
            object? capture = null;
            var user = request.GetProperty("messages")[1].GetProperty("text").GetString();
            if (user?.StartsWith('{') == true)
            {
                using var prompt = JsonDocument.Parse(user);
                if (prompt.RootElement.TryGetProperty("captureEvidence", out var receipt))
                {
                    var page = prompt.RootElement.GetProperty("page");
                    capture = receipt.ValueKind == JsonValueKind.Object
                        ? new { excerpt = receipt.Clone(), length = page.GetProperty("text").GetString()!.Length }
                        : new { document = page.GetProperty("file").GetString(), references = receipt.GetArrayLength() };
                }
            }
            await File.AppendAllTextAsync(path, JsonSerializer.Serialize(new { at = DateTimeOffset.UtcNow,
                Calls, InputTokens, OutputTokens, evidenceReads = contents.Count, capture }) + Environment.NewLine, ct);
        }
        return JsonSerializer.SerializeToElement(new { text = answer.TryGetProperty("content", out var content) ? content.GetString() : null,
            contents, role = "assistant", finishReason = choice.GetProperty("finish_reason").GetString() });
    }

    public void Dispose() => http.Dispose();
}
