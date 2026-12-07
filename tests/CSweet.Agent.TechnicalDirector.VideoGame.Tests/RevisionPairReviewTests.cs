using System.Diagnostics;
using System.Text.Json;
using CSweet.WorkManagement.Contracts;

namespace CSweet.Agent.TechnicalDirector.VideoGame.Tests;

public sealed partial class TechnicalReviewHarnessTests
{
    [Fact]
    public async Task New_publication_receives_a_review_assignment_after_the_previous_deadline()
    {
        var (_, input) = WorkflowReviewAssignmentTests.Create("technical-review", "game-technical-director");
        var first = JsonSerializer.SerializeToElement(new { title = "Emit only when ready", patch =
            "diff --git a/audio.js b/audio.js\n--- a/audio.js\n+++ b/audio.js\n@@ -0,0 +1 @@\n+if (ctx.state !== 'running') return;\n",
            source = new string('a', 40), target = new string('b', 40), files = new[] { "audio.js" },
            validations = new[] { new CSweet.Agent.SDK.GitValidationResult("node --test audio.test.js", true, 0, "1 passed") },
            planning = input.Planning! with { Requirements = [Criterion], AcceptanceCriteria = [Criterion], Verifications = [] } }, Json);
        var fixture = new ReviewFixture(2, 0, candidate: first);
        fixture.PublishRecorded(first, DateTimeOffset.UtcNow.AddDays(-1));
        var expired = await fixture.RunAsync();
        Assert.Equal("blocked", expired.OutcomeCode);
        Assert.Contains("deadline", expired.Summary, StringComparison.OrdinalIgnoreCase);
        var next = System.Text.Json.Nodes.JsonNode.Parse(first.GetRawText())!;
        next["source"] = new string('c', 40);
        var publication = JsonSerializer.SerializeToElement(next);
        fixture.PublishRecorded(publication);
        var reviewed = await fixture.RunAsync();
        Assert.True(reviewed.OutcomeCode == "approved", reviewed.Summary + " " + string.Join(" ", reviewed.Diagnostics));
        Assert.Equal(publication.GetProperty("source").GetString(), reviewed.Output.GetProperty("sourceCommitSha").GetString());
        Assert.Equal(1, fixture.Decisions);
    }

    private sealed class RevisionPairFactAttribute : LocalReviewFactAttribute
    {
        public RevisionPairFactAttribute()
        {
            if (!File.Exists(Environment.GetEnvironmentVariable("CSWEET_REVIEW_PREVIOUS_FIXTURE")) ||
                !File.Exists(Environment.GetEnvironmentVariable("CSWEET_REVIEW_FIXTURE")))
                Skip = "Supply successive review fixtures with the same approved scope.";
        }
    }

    [RevisionPairFact, Trait("Category", "LocalInference")]
    public async Task Prism_Break_21_compares_retained_and_cold_review_of_the_same_revision()
    {
        async Task<JsonElement> Load(string variable) => JsonSerializer.Deserialize<JsonElement>(
            await File.ReadAllTextAsync(Environment.GetEnvironmentVariable(variable)!));
        var previous = await Load("CSWEET_REVIEW_PREVIOUS_FIXTURE");
        var current = await Load("CSWEET_REVIEW_FIXTURE");
        var directory = Path.GetDirectoryName(Path.GetFullPath(Environment.GetEnvironmentVariable("CSWEET_REVIEW_FIXTURE")!))!;
        using var model = new LocalReviewModel();
        var retained = new ReviewFixture(2, 0, model.ReplyAsync, previous);
        async Task<WorkExecutionOutcomeV1> Measure(string arm, ReviewFixture fixture)
        {
            model.ResetUsage();
            var clock = Stopwatch.StartNew();
            var result = await fixture.RunAsync();
            var report = JsonSerializer.Serialize(new { arm, elapsedSeconds = clock.Elapsed.TotalSeconds,
                model.Calls, model.InputTokens, model.OutputTokens, model.EvidenceReads, result }, Json);
            await File.WriteAllTextAsync(Path.Combine(directory, arm + ".json"), report);
            output.WriteLine(report);
            return result;
        }

        var first = await Measure("revision-five", retained);
        retained.PublishRecorded(current);
        var warm = await Measure("revision-six-warm", retained);
        var cold = await Measure("revision-six-cold", new ReviewFixture(2, 0, model.ReplyAsync, current));
        foreach (var result in new[] { first, warm, cold })
            Assert.Equal("rejected", result.OutcomeCode);
        Assert.True(warm.Output.GetProperty("reusedSections").GetInt32() > 0);
        Assert.Equal(0, cold.Output.GetProperty("reusedSections").GetInt32());
        Assert.False(first.Output.GetProperty("criteria")[1].GetProperty("satisfied").GetBoolean());
        foreach (var result in new[] { warm, cold })
        {
            Assert.Equal(current.GetProperty("source").GetString(), result.Output.GetProperty("sourceCommitSha").GetString());
            Assert.False(result.Output.GetProperty("reusedVerdict").GetBoolean());
            Assert.True(result.Output.GetProperty("criteria")[1].GetProperty("satisfied").GetBoolean());
            Assert.Contains(result.Diagnostics, d => d.Contains("scripts/scenario.mjs", StringComparison.OrdinalIgnoreCase));
        }
    }
}
