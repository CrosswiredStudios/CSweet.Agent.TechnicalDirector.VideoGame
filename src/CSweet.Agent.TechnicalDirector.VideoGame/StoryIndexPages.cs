using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using CSweet.Agent.SDK;

namespace CSweet.Agent.TechnicalDirector.VideoGame;

public sealed partial class SpecialistAgent
{
    internal sealed record IndexPageReference(string Digest, int Count);
    private sealed record IndexPage(byte[] Bytes);
    private const int IndexPageBytes = 48_000;

    private static string PageKey(string key, string digest, int number) =>
        AgentOperatingStateKey.Create("technical-story-index-page", new { key, digest, number });

    // Retain the original inline JSON for existing checkpoints. Only serialized state, never
    // the provider response, determines whether immutable chunks are needed.
    private sealed record PlanningRecord<T>(T Payload);
    private const string PageMarker = "$planningPages";

    private static async Task<PlanningRecord<T>?> ReadProgressiveStateAsync<T>(AgentRuntimeContext context, string key, CancellationToken token)
    {
        var state = await context.Platform.ReadOperatingStateAsync<JsonElement>(key, token);
        if (state is null) return null;
        var payload = state.Payload;
        var result = payload.TryGetProperty(PageMarker, out var marker)
            ? await ReadPagesAsync<T>(key, marker.Deserialize<IndexPageReference>(JsonSerializerOptions.Web)
                ?? throw new InvalidOperationException("Missing planning page reference."), context, token)
            : payload.Deserialize<T>(JsonSerializerOptions.Web);
        return new(result ?? throw new InvalidOperationException("Empty planning checkpoint."));
    }

    private static async Task<PlanningRecord<T>> SaveProgressiveStateAsync<T>(string key, T value, AgentRuntimeContext context, CancellationToken token) where T : class
    {
        var json = JsonSerializer.Serialize(value);
        if (json.Length <= AgentOperatingStateValidation.MaximumPayloadCharacters)
            return new((await SaveImmutableRecordAsync(key, value, context, token)).Payload);

        var marker = await WritePageMarkerAsync(key, json, context, token);
        await SaveImmutableRecordAsync(key, marker, context, token);
        return new(value);
    }

    private static async Task<JsonObject> WritePageMarkerAsync(string key, string json, AgentRuntimeContext context, CancellationToken token)
    {
        var pages = await WritePagesAsync(key, json, context, token);
        return new JsonObject { [PageMarker] = JsonSerializer.SerializeToNode(pages, JsonSerializerOptions.Web) };
    }

    private static async Task<IndexPageReference> WritePagesAsync(string key, string json, AgentRuntimeContext context, CancellationToken token)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(json);
        var digest = Convert.ToHexStringLower(SHA256.HashData(bytes));
        int number = 0;
        foreach (var chunk in bytes.Chunk(IndexPageBytes))
            await SaveImmutableRecordAsync(PageKey(key, digest, number++), new IndexPage(chunk), context, token);
        return new(digest, number);
    }

    internal static async Task SaveStoryIndexAsync(string key, ProgressiveStoryIndex index, AgentRuntimeContext context, CancellationToken token)
    {
        var json = JsonSerializer.Serialize(index);
        if (json.Length > AgentOperatingStateValidation.MaximumPayloadCharacters)
            index = new([], []) { Pages = await WritePagesAsync(key, JsonSerializer.Serialize(index, JsonSerializerOptions.Web), context, token) };
        await SaveImmutableRecordAsync(key, index, context, token);
    }

    internal static async Task<ProgressiveStoryIndex?> ReadStoryIndexAsync(string key, AgentRuntimeContext context, CancellationToken token)
    {
        var root = (await context.Platform.ReadOperatingStateAsync<ProgressiveStoryIndex>(key, token))?.Payload;
        return root?.Pages is { } pages ? await ReadPagesAsync<ProgressiveStoryIndex>(key, pages, context, token) : root;
    }

    private static async Task<T> ReadPagesAsync<T>(string key, IndexPageReference pages, AgentRuntimeContext context, CancellationToken token)
    {
        using var bytes = new MemoryStream();
        for (int i = 0; i < pages.Count; i++)
        {
            var page = await context.Platform.ReadOperatingStateAsync<IndexPage>(PageKey(key, pages.Digest, i), token);
            if (page is null) throw new InvalidOperationException($"The validated planning checkpoint is missing page {i}.");
            bytes.Write(page.Payload.Bytes);
        }
        var data = bytes.ToArray();
        if (Convert.ToHexStringLower(SHA256.HashData(data)) != pages.Digest)
            throw new InvalidOperationException("The validated planning checkpoint pages have changed.");
        return JsonSerializer.Deserialize<T>(data, JsonSerializerOptions.Web)
            ?? throw new InvalidOperationException("The validated planning checkpoint is empty.");
    }
}
