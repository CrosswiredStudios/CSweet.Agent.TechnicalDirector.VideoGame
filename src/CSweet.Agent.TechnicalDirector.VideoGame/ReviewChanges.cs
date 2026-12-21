using System.Text.Json;
using CSweet.Agent.SDK;

namespace CSweet.Agent.TechnicalDirector.VideoGame;

// Optional navigation for the final decision and source selection. Never a file receipt.
internal sealed record ReviewChanges(Guid PublicationId, string Source, string Target, string PriorSource,
    string PriorTarget, string[] ChangedPatchEntries, string[] AbsentFromCurrentPatch, int IdenticalPatchEntries)
{
    internal const string Name = "Technical review changes";
    public bool TargetChanged => Target != PriorTarget;

    internal static ReviewChanges? Read(string value, GitMergeReview candidate)
    {
        try
        {
            var changes = JsonSerializer.Deserialize<ReviewChanges>(value, JsonSerializerOptions.Web);
            return changes is { ChangedPatchEntries: not null, AbsentFromCurrentPatch: not null, IdenticalPatchEntries: >= 0,
                    PriorSource.Length: 40 or 64, PriorTarget.Length: 40 or 64 } &&
                changes.PublicationId == candidate.PublicationId && changes.Source == candidate.CandidateCommitSha &&
                changes.Target == candidate.TargetCommitSha ? changes : null;
        }
        catch (JsonException) { return null; }
    }
}
