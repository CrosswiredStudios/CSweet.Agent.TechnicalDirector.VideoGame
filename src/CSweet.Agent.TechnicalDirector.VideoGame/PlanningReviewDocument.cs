using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CSweet.Agent.SDK;
using CSweet.Agent.SDK.VideoGame.Contracts;
using CSweet.WorkManagement.Contracts;

namespace CSweet.Agent.TechnicalDirector.VideoGame;

public sealed partial class SpecialistAgent
{
    // Gabriel shares Story reviews as handoff references; they never enter the approval queue.
    private const string ReviewType = "video-game.story-review.handoff.v1";
    private sealed record StoryReviewDocument(string PlanningFingerprint, Guid BoardId, string StoryKey, string OutlineDigest,
        Guid? PreviousDraft, string? PreviousDigest, string Guidance, IReadOnlyDictionary<string,string>? Corrections);

    private static CollaborationDocumentReference? PlanningStoryReviewPin(JsonElement payload, string phase,
        IReadOnlyList<ArtifactPackageMemberDigest> approvedSources)
    {
        if (payload.TryGetProperty("storyReview", out var review))
            return ReadReviewPin(review);
        // An older Producer replaced the source list with the sole review reference for a Story revision.
        // Approved sources remain ordinary reference documents in every phase.
        if (phase != "Story" || !payload.TryGetProperty("documentReferences", out var references) ||
            references.ValueKind != JsonValueKind.Array || references.GetArrayLength() != 1)
            return null;
        var candidate = ReadReviewPin(references[0]);
        return approvedSources.Any(source => source.ArtifactId == candidate.DocumentId) ? null : candidate;
    }

    private static CollaborationDocumentReference ReadReviewPin(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object || value.Deserialize<CollaborationDocumentReference>(PlanningJson) is not { } pin ||
            pin.DocumentId == Guid.Empty || pin.RevisionId == Guid.Empty || string.IsNullOrWhiteSpace(pin.ContentSha256))
            throw new InvalidOperationException("The review reference is missing its document, revision, or fingerprint.");
        return pin;
    }
    private static T ReadReviewBody<T>(ArtifactDocument document, CollaborationDocumentReference pin, GameProductionPlanningCycleV1 cycle,
        string type)
    {
        var revision = document.Revisions.SingleOrDefault(r => r.Id == pin.RevisionId);
        if (document.Id != pin.DocumentId || document.DocumentType != type || document.WorkstreamId != cycle.WorkstreamId ||
            document.TeamId != cycle.TeamId || revision == null || revision.ContentSha256 != pin.ContentSha256 ||
            !string.Equals(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(revision.Content))), pin.ContentSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The pinned planning review does not match its project, revision and digest.");
        const string fence = "\n\n```json\n";
        // The readable review comes first; the structured copy is always the final block.
        var start = revision.Content.LastIndexOf(fence, StringComparison.Ordinal);
        if (start < 0 || !revision.Content.EndsWith("\n```", StringComparison.Ordinal))
            throw new InvalidOperationException("The pinned review has no structured planning data.");
        return JsonSerializer.Deserialize<T>(revision.Content.AsSpan(start + fence.Length, revision.Content.Length - 4 - start - fence.Length), JsonSerializerOptions.Web)
            ?? throw new JsonException("Missing planning review data.");
    }
}
