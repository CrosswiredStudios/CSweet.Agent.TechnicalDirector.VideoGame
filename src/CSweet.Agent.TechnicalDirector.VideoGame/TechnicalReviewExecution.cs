using System.Text.Json;
using CSweet.Agent.SDK;
using CSweet.WorkManagement.Contracts;
using CrosswiredStudios.VideoGame.AgentKit;

namespace CSweet.Agent.TechnicalDirector.VideoGame;

public sealed partial class SpecialistAgent
{
    protected override async Task<AgentWorkResult> ExecuteCapabilityCoreAsync(
        AgentCapabilityRequest request, AgentRuntimeContext context, CancellationToken token)
    {
        if (request.Capability == ProjectPipelineCapabilities.Diagnose)
            return AgentWorkResult.Success(new PipelineRecovery(Diagnose(DeserializePayload<PipelineFailure>(request.Arguments))));
        if (request.Capability != WorkManagementCapabilityNames.ExecutionRun)
            return await base.ExecuteCapabilityCoreAsync(request, context, token);
        var assignment = DeserializePayload<WorkExecutionAssignment>(request.Arguments);
        if (ProjectDeliveryReview.Supports(assignment) && assignment!.StageKey == "quality")
            return await ProjectDeliveryReview.ExecuteAsync(assignment, context,
                context.CreateChatClient(new AgentLlmSelection(Settings.GetGuid("llmProviderId") ??
                    throw new InvalidOperationException("Configure a review provider."), Settings.GetString("llmModel"))), false, token);
        if (assignment?.StageKey == "merge-decision")
            return AgentWorkResult.Failure("Task integration is owned by the platform; standalone merge-decision execution is unsupported.",
                "execution.unsupported_stage");
        if (assignment?.StageKey != "technical-review")
            return await base.ExecuteCapabilityCoreAsync(request, context, token);
        try
        {
            _ = SpecialistAssignmentValidator.Validate(assignment, RoleKey);
            // Dispatch carries raw deliverySpecificationJson. The shared reviewer reads the
            // current typed item and checks its independent assignment before reading a candidate.
            GitMergeReview? source = null;
            async Task<string> ReadReviewPatch(CancellationToken ct)
            {
                source ??= await context.Platform.SourceControl.ReviewMergeAsync(new(assignment.TaskItemId, assignment.AssignmentRevision,
                    $"task-review:{assignment.StageExecutionId:N}:{assignment.AttemptId:N}") { IncludePatch = true }, ct);
                var digest = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(source.DiffSummary)));
                if (source.WorkItemId != assignment.TaskItemId || digest != source.PatchDigest)
                    throw new InvalidOperationException("The full test input does not match the assigned publication.");
                return source.DiffSummary;
            }
            async Task<ReviewChanges?> Changes(CancellationToken ct)
            {
                var hints = assignment.Evidence.Where(e => e.Kind == ReviewVerification.HistoryKind &&
                    e.Name == ReviewChanges.Name).ToArray();
                if (hints is not [var hint]) return null;
                await ReadReviewPatch(ct);
                return ReviewChanges.Read(hint.Value, source!);
            }
            var result = await DeliveryTaskTechnicalReview.ExecuteAsync(assignment, context,
                new MechanicalReviewChatClient(new ReviewInferenceClient(context.CreateChatClient(new AgentLlmSelection(Settings.GetGuid("llmProviderId") ??
                    throw new InvalidOperationException("Configure an approved review provider."), Settings.GetString("llmModel")))), ReadReviewPatch, Changes), token);
            if (source is not null && result.Value?.Deserialize<WorkExecutionOutcomeV1>(JsonSerializerOptions.Web) is { } verdict &&
                (verdict.Output.GetProperty("sourceCommitSha").GetString() != source.CandidateCommitSha ||
                 verdict.Output.GetProperty("targetCommitSha").GetString() != source.TargetCommitSha))
                throw new InvalidOperationException("The reviewed publication changed while reading test source.");
            return result;
        }
        catch (OperationCanceledException) { throw; }
        catch (PlatformCapabilityException error) when (error.Capability == GitMergeCapabilities.Review &&
            error.Code == PlatformCapabilityErrorCode.Conflict && IsTaskBranchChanged(error.Message))
        {
            const string direction = "The published commit no longer matches this task branch. Validate and publish its current tip, then send that commit for technical review.";
            var publication = assignment.PriorOutcomes?.LastOrDefault(x => x.Disposition == WorkExecutionDispositions.Completed &&
                x.OutcomeCode == "code-published");
            var commits = publication?.Evidence?.Where(x => x.Kind == "commit").Select(x => x.Value).Distinct().ToArray();
            if (commits is not [var sha] || sha is not { Length: 40 or 64 } || !sha.All(Uri.IsHexDigit))
                return AgentWorkResult.Success(ReviewBlockedOutcome(assignment, direction));
            // The platform refused the submission before code review. Return it to its author;
            // only a subsequent independent review can accept the new publication.
            return AgentWorkResult.Success(new WorkExecutionOutcomeV1(assignment.StageExecutionId, assignment.AttemptId,
                WorkExecutionDispositions.Completed, "rejected", direction,
                JsonSerializer.SerializeToElement(new { sourceCommitSha = sha, reviewPerformed = false, findings = new[] { direction } }),
                [new("commit", "Stale submitted source", sha)], [direction]));
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            var reason = error switch
            {
                InvalidOperationException or ArgumentException or UnauthorizedAccessException => error.Message,
                PlatformCapabilityException capability => $"Technical review could not invoke {capability.Capability} ({capability.Code}): {capability.Message}",
                _ => $"Technical review could not complete ({error.GetType().Name}); no review decision was accepted."
            };
            return AgentWorkResult.Success(ReviewBlockedOutcome(assignment, reason,
                error is AgentModelJsonException { Attempts: > 0 }));
        }
    }
    private static bool IsTaskBranchChanged(string message)
    {
        const string conflict = "The task branch changed; publish and review its current commit.";
        if (message == conflict) return true;
        try
        {
            using var details = JsonDocument.Parse(message);
            return details.RootElement.ValueKind == JsonValueKind.Object &&
                details.RootElement.TryGetProperty("error", out var error) &&
                error.ValueKind == JsonValueKind.String && error.GetString() == conflict;
        }
        catch (JsonException) { return false; }
    }

    internal static WorkExecutionOutcomeV1 ReviewBlockedOutcome(WorkExecutionAssignment assignment, string reason,
        bool invalidResponse = false)
    {
        const string suffix = "… [Full review-processing error is retained in output.reviewProcessingError and diagnostics.]";
        var summary = reason.Length <= 4096 ? reason : reason[..(4096 - suffix.Length)] + suffix;
        return new(assignment.StageExecutionId, assignment.AttemptId,
            WorkExecutionDispositions.Blocked, "blocked", summary,
            invalidResponse
                ? JsonSerializer.SerializeToElement(new { reviewProcessingError = reason, reviewProcessingFailure = "invalid-review-response" })
                : JsonSerializer.SerializeToElement(new { reviewProcessingError = reason }), [], [reason]);
    }
}
