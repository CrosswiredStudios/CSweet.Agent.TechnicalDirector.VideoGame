using System.Security.Cryptography;
using System.Text.Json;
using CSweet.Agent.SDK;

namespace CSweet.Agent.TechnicalDirector.VideoGame;

public sealed partial class SpecialistAgent
{
    internal sealed record IndexPageReference(string Digest, int Count);
    private sealed record IndexPage(byte[] Bytes);
    private const int IndexPageBytes = 48_000;

    private static string PageKey(string key, string digest, int number) =>
        AgentOperatingStateKey.Create("technical-story-index-page", new { key, digest, number });

    internal static async Task SaveStoryIndexAsync(string key, ProgressiveStoryIndex index, AgentRuntimeContext context, CancellationToken token)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(index, JsonSerializerOptions.Web);
        if (bytes.Length > AgentOperatingStateValidation.MaximumPayloadCharacters)
        {
            // Pages are immutable. Publishing the root last also makes a retry after a partial write safe.
            string digest = Convert.ToHexStringLower(SHA256.HashData(bytes));
            int number = 0;
            foreach (var chunk in bytes.Chunk(IndexPageBytes))
                await SaveProgressiveStateAsync(PageKey(key, digest, number++), new IndexPage(chunk), context, token);
            index = new([], []) { Pages = new(digest, number) };
        }
        await SaveProgressiveStateAsync(key, index, context, token);
    }

    internal static async Task<ProgressiveStoryIndex?> ReadStoryIndexAsync(string key, AgentRuntimeContext context, CancellationToken token)
    {
        var root = (await context.Platform.ReadOperatingStateAsync<ProgressiveStoryIndex>(key, token))?.Payload;
        if (root?.Pages is not { } pages) return root;
        using var bytes = new MemoryStream();
        for (int i = 0; i < pages.Count; i++)
        {
            var page = await context.Platform.ReadOperatingStateAsync<IndexPage>(PageKey(key, pages.Digest, i), token);
            if (page is null) throw new InvalidOperationException($"The validated Story index is missing page {i}.");
            bytes.Write(page.Payload.Bytes);
        }
        var data = bytes.ToArray();
        if (Convert.ToHexStringLower(SHA256.HashData(data)) != pages.Digest)
            throw new InvalidOperationException("The validated Story index pages have changed.");
        return JsonSerializer.Deserialize<ProgressiveStoryIndex>(data, JsonSerializerOptions.Web)
            ?? throw new InvalidOperationException("The validated Story index is empty.");
    }
}
