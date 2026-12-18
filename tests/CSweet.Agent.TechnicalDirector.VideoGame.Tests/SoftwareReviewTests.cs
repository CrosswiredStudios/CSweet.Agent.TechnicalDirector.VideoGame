using System.Text.Json;
using CSweet.Agent.SDK;
using CSweet.Agent.Testing;
using CSweet.WorkManagement.Contracts;

namespace CSweet.Agent.TechnicalDirector.VideoGame.Tests;

public sealed class SoftwareReviewTests
{
    [Fact, Trait("Category", "AgentHarness")]
    public async Task ReplayedSoftwareWakeRechecksAuthorityAndRefersOnceWithoutModel()
    {
        var project = Guid.NewGuid();
        var org = Guid.NewGuid();
        var installation = Guid.NewGuid();
        var id = Guid.NewGuid();
        var decisions = new List<SoftwareDecision>();
        var runtime = new AgentTestRuntime().RegisterCapability<SoftwareRequest, SoftwarePage>(ProjectPipelineCapabilities.Software,
            (request, _) =>
            {
                Assert.Equal(project, request.WorkstreamId);
                Assert.Equal(id, request.ItemId);
                if (request.Decide != null) decisions.Add(request.Decide);
                return Task.FromResult(new SoftwarePage([new(id, new("tool", "tool", "1", "source",
                    new string('a', 64), "compile"), "Pending", decisions.Count + 1, Guid.NewGuid(),
                    decisions.Count == 0 ? installation : null, null, null, DateTimeOffset.UtcNow, null, 1)], null));
            });
        var wake = new GenericResourceEvent(Guid.NewGuid(), DateTimeOffset.UtcNow,
            new(org, project, null, null, null, null, null, project, null, null), "ProjectSoftware", id, 1,
            "pipeline", "pipeline.software", JsonSerializer.SerializeToElement(new { }));
        for (int i = 0; i < 2; i++)
        {
            var host = new AgentTestHost(new SpecialistAgent(), runtime, businessId: org.ToString(), installationId: installation.ToString());
            var result = await host.DeliverEventAsync(ProjectPipelineCapabilities.Changed, wake, wake.EventId);
            Assert.True(result.Succeeded, result.Error);
        }
        var decision = Assert.Single(decisions);
        Assert.Equal("Refer", decision.Action);
        Assert.Equal(new SoftwareChoice(id, 1), Assert.Single(decision.Items));
    }
}
