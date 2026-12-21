using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CSweet.Agent.SDK;
using CSweet.Agent.Testing;
using CSweet.WorkManagement.Contracts;

namespace CSweet.Agent.TechnicalDirector.VideoGame.Tests;

public sealed class LargeReleaseReviewTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Theory, Trait("Category", "AgentHarness")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Large_release_reviews_every_observation_and_resumes_from_verified_batches(bool shared)
    {
        const string criterion = "The initial level has bricks.";
        var reviewer = Guid.NewGuid();
        var repository = JsonSerializer.Deserialize<WorkDeliveryRepositoryCandidate>("{}")! with
            { RepositoryId = Guid.NewGuid(), CandidateCommitSha = new string('c', 40) };
        var document = "Independent launch check";
        var documentHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(document)));
        var artifact = Guid.NewGuid();
        var revision = Guid.NewGuid();
        var candidate = new WorkDeliveryCandidate(new string('a', 64), 2, [repository],
            [new(Guid.NewGuid(), artifact, revision, documentHash)]);
        var stage = JsonSerializer.Deserialize<WorkStageExecutionResponse>("{}")! with
            { Id = Guid.NewGuid(), StageKey = "technical-review", Status = "Running", AgentInstallationId = reviewer };
        var execution = JsonSerializer.Deserialize<WorkDeliveryExecutionResponse>("{}")! with
            { Id = Guid.NewGuid(), Scope = "Release", Candidate = candidate, CurrentStageKey = stage.StageKey, Stages = [stage] };
        var scope = new WorkDeliveryScopeSnapshot("Release", null, Guid.NewGuid(), 1, [], new(["Check launch"], [criterion]), []);
        var plan = JsonSerializer.Deserialize<WorkDeliveryPlanResponse>("{}")! with
            { Id = Guid.NewGuid(), Status = "Active", ScopeRevision = 2, Scopes = [scope], Executions = [execution] };
        var assignment = JsonSerializer.Deserialize<WorkExecutionAssignment>("{}")! with
        {
            Scope = "Release", StageKey = stage.StageKey, Handler = "source-review", ExecutionId = execution.Id,
            StageExecutionId = stage.Id, AttemptId = Guid.NewGuid(), DeliveryPlanId = plan.Id, ScopeRevision = 2,
            AgentInstallationId = reviewer, Candidate = candidate, PriorOutcomes = [], Evidence = [],
            Input = JsonSerializer.SerializeToElement(new { }), Item = JsonSerializer.SerializeToElement(scope, Json)
        };

        using var bytes = new MemoryStream();
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create, true))
        {
            for (var i = 0; i < 13; i++)
            {
                using var writer = new StreamWriter(zip.CreateEntry($"docs/observation-{i:D2}.md").Open());
                writer.Write(shared
                    ? $"claim-{i:D2} " + BrowserScenarios.RecordBegin + new string('x', 224040) + BrowserScenarios.RecordEnd + $" end-{i:D2}"
                    : new string('a', 47999) + "🎮" + new string('x', 202000) + $" end-{i:D2}");
            }
            using (var writer = new StreamWriter(zip.CreateEntry("src/game.js").Open())) writer.Write("loadBricks();");
            using var binary = zip.CreateEntry("asset.bin").Open();
            binary.Write(Enumerable.Repeat((byte)65, 64000).ToArray());
            binary.WriteByte(0);
        }
        var archive = bytes.ToArray();
        var runtime = new AgentTestRuntime();
        _ = new OperatingStateFixture(runtime);
        var inspected = new HashSet<string>();
        var endings = new HashSet<string>();
        var claims = new HashSet<string>();
        var references = 0;
        var observedCharacters = 0;
        var sawCode = false;
        var sawDocument = false;
        var sawBinary = false;
        var verdicts = 0;
        runtime.RegisterCapability<ReadWorkDeliveryPlansRequest, IReadOnlyList<WorkDeliveryPlanResponse>>(
            WorkDeliveryCapabilities.Read, (_, _) => Task.FromResult<IReadOnlyList<WorkDeliveryPlanResponse>>([plan]));
        runtime.RegisterCapability<ReadWorkDeliveryEvidenceRequest, WorkDeliveryEvidenceResponse>(
            WorkDeliveryCapabilities.Evidence, (r, _) => Task.FromResult(new WorkDeliveryEvidenceResponse(
                candidate, [new(artifact, revision, documentHash, document)])
            {
                Archive = r.RepositoryId.HasValue ? archive : null,
                ArchiveSha256 = r.RepositoryId.HasValue ? Convert.ToHexStringLower(SHA256.HashData(archive)) : null,
                CommitSha = r.RepositoryId.HasValue ? repository.CandidateCommitSha : null
            }));
        runtime.RegisterCapability<JsonElement, JsonElement>(PlatformCapabilities.LlmChatStream, (r, _) =>
        {
            var prompt = JsonSerializer.Deserialize<JsonElement>(r.GetProperty("messages")[1].GetProperty("text").GetString()!);
            object answer;
            if (prompt.TryGetProperty("parts", out var parts))
            {
                var keys = new List<string>();
                foreach (var part in parts.EnumerateArray())
                {
                    var key = part.GetProperty("key").GetString()!;
                    Assert.True(inspected.Add(key), key);
                    keys.Add(key);
                    var text = part.GetProperty("content").GetString();
                    if (text is null) { sawBinary = true; continue; }
                    Assert.InRange(text.Length, 0, 48000);
                    observedCharacters += text.Count(c => c == 'x');
                    if (text.StartsWith("claim-")) claims.Add(text[..8]);
                    if (part.TryGetProperty("shared", out var link) && link.ValueKind == JsonValueKind.Object)
                    {
                        Assert.Empty(text);
                        Assert.EndsWith("observation-00.md", link.GetProperty("sourcePath").GetString());
                        Assert.Equal(9, link.GetProperty("sourceOffset").GetInt32());
                        references++;
                    }
                    if (text.Contains(" end-")) endings.Add(text[^2..]);
                    sawCode |= text == "loadBricks();";
                    sawDocument |= text == document;
                }
                answer = new { summary = "Inspected launch evidence", notes = new[] { "Checked assigned files." },
                    defects = Array.Empty<string>(), coveredParts = keys };
            }
            else
            {
                Assert.True(sawCode && sawBinary && sawDocument);
                Assert.Equal(13, endings.Count);
                Assert.Equal(shared ? 13 : 0, claims.Count);
                Assert.Equal(shared ? 12 : 0, references);
                Assert.Equal(shared ? 224040 : 13 * 202000, observedCharacters);
                Assert.Equal(references, prompt.GetProperty("sharedObservations").GetArrayLength());
                Assert.Equal(JsonValueKind.Null, prompt.GetProperty("source").ValueKind);
                verdicts++;
                answer = new WorkDeliveryReviewResult(candidate.Digest, true, "Checked the launch.",
                    [new(criterion, true, "loadBricks runs on launch.")], []);
            }
            return Task.FromResult(JsonSerializer.SerializeToElement(new { role = "assistant", text = JsonSerializer.Serialize(answer, Json) }));
        });

        for (var replay = 0; replay < 2; replay++)
        {
            var host = new AgentTestHost(new SpecialistAgent(), runtime, installationId: reviewer.ToString());
            var configured = await host.ExecuteCapabilityAsync(AgentConfigurationCapabilities.Update,
                new { settings = new { llmProviderId = Guid.NewGuid(), llmModel = "review-test" } });
            Assert.True(configured.Succeeded, configured.Error);
            var result = await host.ExecuteCapabilityAsync(WorkManagementCapabilityNames.ExecutionRun, assignment);
            Assert.True(result.Succeeded, result.Error);
            var outcome = result.Value!.Value.Deserialize<WorkExecutionOutcomeV1>(Json)!;
            Assert.Equal("approved", outcome.OutcomeCode);
            Assert.Equal(assignment.AttemptId, outcome.AttemptId);
            Assert.Equal(candidate.Digest, outcome.Output.Deserialize<WorkDeliveryReviewResult>(Json)!.CandidateDigest);
        }
        Assert.Equal(2, verdicts);
        Assert.Equal(shared ? 5 + 12 * 3 + 3 : 13 * 6 + 3, inspected.Count);
    }
}
