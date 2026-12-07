using System.Diagnostics;
using System.Text.Json;
using CSweet.WorkManagement.Contracts;

namespace CSweet.Agent.TechnicalDirector.VideoGame.Tests;

public sealed partial class TechnicalReviewHarnessTests
{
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
