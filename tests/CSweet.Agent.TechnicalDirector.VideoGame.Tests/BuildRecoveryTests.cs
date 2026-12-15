using System.Text.Json;
using CSweet.Agent.SDK;
using CSweet.Agent.Testing;
using CSweet.WorkManagement.Contracts;

namespace CSweet.Agent.TechnicalDirector.VideoGame.Tests;

[Trait("Category", "AgentHarness")]
public sealed class BuildRecoveryTests
{
    [Theory]
    [InlineData("Check the failed command.")]
    [InlineData("")]
    [InlineData(null)]
    public async Task DirectMessageCommitsOneAnswer(string? text)
    {
        var runtime = new AgentTestRuntime().RegisterCapability<JsonElement, object>(PlatformCapabilities.LlmChatStream,
            (_, _) => text is null ? throw new InvalidOperationException("private provider error") : Task.FromResult<object>(new { text }));
        var host = new AgentTestHost(new SpecialistAgent(), runtime);
        await host.DeliverEventAsync(CommunicationEvents.MessageReceived, new CommunicationMessageReceivedEvent(
            Guid.NewGuid(), Guid.NewGuid().ToString(), Guid.NewGuid().ToString(),
            "Victor, how can we recover the failed builds?", null, Guid.NewGuid(), 1, Guid.Empty));
        var answer = Assert.Single(runtime.Progress.Where(x => x.GetProperty("isFinal").GetBoolean())).GetProperty("delta").GetString();
        Assert.Contains(string.IsNullOrEmpty(text) ? "project ticket" : text, answer);
        Assert.DoesNotContain("private provider error", answer);
    }

    [Theory]
    [InlineData("assignment-lease-expired", 0, "retry")]
    [InlineData("assignment-lease-expired", 1, "review")]
    [InlineData("node-toolchain-failed", 0, "repair")]
    [InlineData("npm-approval-required", 0, "review")]
    public async Task RecommendBoundedRecovery(string code, int retry, string action)
    {
        var host = new AgentTestHost(new SpecialistAgent(), new AgentTestRuntime());
        var reply = await host.ExecuteCapabilityAsync(ProjectPipelineCapabilities.Diagnose,
            new PipelineFailure(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
                new string('a', 40), "web", "12", code, "npm exited 1: npm error Missing script: \"lint\"", retry));
        Assert.True(reply.Succeeded, reply.Error);
        Assert.Equal(action, reply.Value!.Value.GetProperty("action").GetString());
    }
}
