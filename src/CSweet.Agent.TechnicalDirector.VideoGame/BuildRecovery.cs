using System.Text.Json;
using CSweet.Agent.SDK;
using CSweet.WorkManagement.Contracts;
using Microsoft.Extensions.AI;

namespace CSweet.Agent.TechnicalDirector.VideoGame;

public sealed partial class SpecialistAgent
{
    private async Task ReplyAsync(AgentEventEnvelope message, AgentRuntimeContext context, CancellationToken token)
    {
        var incoming = message.Data.Deserialize<CommunicationMessageReceivedEvent>(BuildJson);
        if (incoming is null || incoming.TurnId == Guid.Empty ||
            !Guid.TryParse(incoming.ConversationId, out var conversation)) return;

        await using var stream = context.CreateTurnStream(incoming.ConversationId, incoming.TurnId, incoming.Attempt);
        string? answer = null;
        try
        {
            using var client = context.CreateChatClient(new AgentLlmSelection(
                Settings.GetGuid("llmProviderId") ?? incoming.ProviderProfileId, Settings.GetString("llmModel"),
                new AgentLlmInvocationContext(conversation, incoming.TurnId, "technical-director-chat")));
            var response = await client.GetResponseAsync([
                new ChatMessage(ChatRole.System, """
                    You are the technical director. Answer the sender's question briefly with practical technical guidance.
                    You cannot inspect or alter project state in this conversation. Never claim you took action.
                    For build failures, explain that project recovery uses the board and approved team tools.
                    Ask for the relevant diagnostic if needed. Respect independent review and existing approvals.
                    """),
                new ChatMessage(ChatRole.User, incoming.Context?.GetValueOrDefault("currentUserMessage") ?? incoming.Message)
            ], ResponseOptions(), token);
            answer = response.Text;
        }
        catch (Exception) when (!token.IsCancellationRequested)
        {
            // Never echo provider exceptions or retry a potentially accepted final commit.
        }
        token.ThrowIfCancellationRequested();
        await stream.CommitAsync(string.IsNullOrWhiteSpace(answer)
            ? "I couldn't generate an answer. Please mention me on the project ticket with the build diagnostic for technical review."
            : answer, token);
    }

    private static string Diagnose(PipelineFailure? failure) => failure switch
    {
        { Retry: 0, FailureCode: "assignment-lease-expired" or "office-unavailable" or
            "build-final-report-missing" or "runtime-assignment-lease-expired" } => PipelineRecovery.Retry,
        { FailureCode: "pipeline-declaration-missing" or "pipeline-declaration-invalid",
            RecipeKey.Length: > 0 } => PipelineRecovery.Repair,
        { FailureCode: "compilation-failed" or "tests-failed" or "build-command-failed" or "repository-output-failed" } => PipelineRecovery.Repair,
        { FailureCode: "node-toolchain-failed", Diagnostic: { } log }
            when log.Contains("Missing script:", StringComparison.OrdinalIgnoreCase) ||
                 log.Contains("error TS", StringComparison.Ordinal) ||
                 log.StartsWith("npm exited 1:", StringComparison.OrdinalIgnoreCase) => PipelineRecovery.Repair,
        _ => PipelineRecovery.Review
    };
}
