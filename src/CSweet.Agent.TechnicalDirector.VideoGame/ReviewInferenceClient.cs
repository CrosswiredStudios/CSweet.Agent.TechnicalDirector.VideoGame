using CSweet.Agent.SDK;
using Microsoft.Extensions.AI;

namespace CSweet.Agent.TechnicalDirector.VideoGame;

// Only the failed inference call is repeated. Git reads, completed section receipts and the
// final candidate identity check stay with the outer technical review.
internal sealed class ReviewInferenceClient(IChatClient inner) : DelegatingChatClient(inner)
{
    public override async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages,
        ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var input = messages.ToArray();
        for (var retry = 0; ; retry++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try { return await base.GetResponseAsync(input, options, cancellationToken); }
            catch (Exception error) when (!cancellationToken.IsCancellationRequested && IsTemporary(error))
            {
                if (retry == 2)
                    throw new InvalidOperationException("The review inference provider remained unavailable after three attempts. The provider operator should restore service and retry this review. Completed file reviews are retained.", error);
                await Task.Delay(TimeSpan.FromSeconds(retry + 1), cancellationToken);
            }
        }
    }

    private static bool IsTemporary(Exception error) => error switch
    {
        HttpRequestException http => http.StatusCode is null || (int)http.StatusCode is 408 or 429 or 500 or 502 or 503 or 504,
        TimeoutException or TaskCanceledException => true,
        PlatformCapabilityException capability => capability.Code == PlatformCapabilityErrorCode.Unavailable &&
            capability.Capability == PlatformCapabilities.LlmChatStream,
        _ => false
    };
}
