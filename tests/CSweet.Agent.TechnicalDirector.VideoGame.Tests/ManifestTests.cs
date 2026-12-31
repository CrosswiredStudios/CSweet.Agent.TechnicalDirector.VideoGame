using CSweet.WorkManagement.Contracts;
using CSweet.Agent.SDK;
using CrosswiredStudios.VideoGame.AgentKit;
using System.Text.Json;

namespace CSweet.Agent.TechnicalDirector.VideoGame.Tests;

public sealed class ManifestTests
{
    [Fact]
    public async Task Manifest_IsValidAndMatchesAgent()
    {
        var root = RepositoryRoot();
        var path = Path.Combine(root, "csweet-plugin.json");

        using var document = System.Text.Json.JsonDocument.Parse(await File.ReadAllTextAsync(path));
        string? Scope(string name) => Assert.Single(document.RootElement.GetProperty("requires").EnumerateArray(),
            item => item.GetProperty("name").GetString() == name).GetProperty("scope").GetString();
        Assert.Equal("organization", Scope("platform.pipeline.software.v1"));
        Assert.Equal("board", Scope("work.flow-metrics.read.v1"));
        Assert.Equal("workstream", Scope("compute.provision.v1"));
        Assert.Equal("workstream", Scope("compute.execute.v1"));
        var manifest = await AgentManifestLoader.LoadAsync(path, CancellationToken.None);
        Assert.Equal("OnDemand", manifest.Runtime.DefaultActivationMode);
        var agent = new SpecialistAgent();

        Assert.Contains(manifest.Requires, x => x.Name == GitWorkspaceCapabilities.History && x.Scope == "work-item");
        Assert.Contains(manifest.Requires, x => x.Name == GitMergeCapabilities.Review && x.Scope == "work-item");
        Assert.DoesNotContain(manifest.Requires, x => x.Name == GitMergeCapabilities.Authorize);
        Assert.DoesNotContain(manifest.Requires, x => x.Name == GitWorkspaceCapabilities.Publish);
        Assert.Contains(manifest.Requires, x => x.Name == PlatformCapabilities.WorkstreamRead && x.Scope == "workstream");
        Assert.Contains(manifest.Requires, x => x.Name == "work.item.planning.revise.v1" && x.Scope == "board");
        foreach (var capability in new[] { PlatformCapabilities.ToolchainCatalogRead, PlatformCapabilities.BuildRequest,
            PlatformCapabilities.PreviewCreate, WorkItemCapabilities.Comment, WorkManagementCapabilityNames.SprintRead,
            WorkManagementCapabilityNames.OrchestrationRead })
            Assert.Contains(manifest.Requires, x => x.Name == capability);
        foreach (var name in new[] { "work.item.read", "work.item.comment" })
            Assert.Contains(manifest.Requires, x => x.Name == name && x.Scope == "team");
        Assert.Contains(manifest.Provides, x => x.Name == DeliveryComputeTest.ExecutionCapability);
        foreach (var capability in new[] { "compute.provision.v1", "compute.read.v1", "compute.list.v1",
            "compute.execute.v1", "compute.local-test-links.v1", "network.inbound.v1", "network.publish-port.v1", "network.outbound.v1", PlatformCapabilities.OrganizationSnapshotRead,
            CommunicationCapabilities.ChatCreate, CommunicationCapabilities.MessageSend })
            Assert.Contains(manifest.Requires, x => x.Name == capability && !x.ModelVisible);
        foreach (var eventType in new[] { "com.csweet.compute.changed.v1", "com.csweet.compute.available.v1", WorkDeliveryCapabilities.Changed })
            Assert.Contains(eventType, manifest.Events.Subscribes);
        Assert.Equal(agent.AgentId, manifest.Id);
        Assert.Equal(agent.Version, manifest.Version);
        Assert.Equal(agent.Version, typeof(SpecialistAgent).Assembly.GetName().Version?.ToString(3));
        var contextWindow = Assert.Single(manifest.Configuration,
            field => field.Key == "maxContextWindowTokens");
        var outputTokens = Assert.Single(manifest.Configuration,
            field => field.Key == "maxOutputTokens");
        Assert.Equal(256_000, contextWindow.DefaultValue!.Value.GetInt32());
        Assert.Equal(32_000, outputTokens.DefaultValue!.Value.GetInt32());
        Assert.Equal("maxContextWindowTokens", outputTokens.LessThanFieldKey);
        Assert.Contains(agent.PrimaryCapability, manifest.Capabilities);
        Assert.Empty(VideoGameSpecialistConformance.ValidateManifest(
            path, agent.AgentId, agent.DeclaredRoleKey, agent.PrimaryCapability));
        Assert.True(VideoGameSpecialistConformance.StateKeysAreIsolated(
            agent.DeclaredRoleKey, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()));
        Assert.True(File.Exists(Path.Combine(
            root,
            manifest.Runtime.ProjectPath!.Replace('/', Path.DirectorySeparatorChar))));
    }

    [Fact]
    public void Output_budget_uses_configuration_and_stays_below_context_window()
    {
        Assert.Equal(32_000, SpecialistAgent.ResolveOutputTokens(new AgentSettings(
            new Dictionary<string, JsonElement>())));
        Assert.Equal(128_000, SpecialistAgent.ResolveOutputTokens(new AgentSettings(
            new Dictionary<string, JsonElement>
            {
                ["maxOutputTokens"] = JsonSerializer.SerializeToElement(128_000)
            })));
        Assert.Equal(24_999, SpecialistAgent.ResolveOutputTokens(new AgentSettings(
            new Dictionary<string, JsonElement>
            {
                ["maxContextWindowTokens"] = JsonSerializer.SerializeToElement(25_000),
                ["maxOutputTokens"] = JsonSerializer.SerializeToElement(32_000)
            })));
    }

    [Theory]
    [InlineData(128_000, 256_000, 128_000)]
    [InlineData(512, 4096, 512)]
    [InlineData(32_000, 5_000, 4_999)]
    public void Requests_respect_the_configured_output_and_context(int configured, int context, int expected)
    {
        var settings = new AgentSettings(new Dictionary<string, JsonElement>
        {
            ["maxOutputTokens"] = JsonSerializer.SerializeToElement(configured),
            ["maxContextWindowTokens"] = JsonSerializer.SerializeToElement(context)
        });
        Assert.Equal(expected, SpecialistAgent.ResolveOutputTokens(settings));
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null &&
               (!File.Exists(Path.Combine(directory.FullName, "csweet-plugin.json")) ||
                !Directory.Exists(Path.Combine(directory.FullName, "src"))))
            directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("Repository root was not found.");
    }
}
