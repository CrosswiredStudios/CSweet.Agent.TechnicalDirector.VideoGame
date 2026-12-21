using System.Text;
using System.Text.Json;
using CSweet.Agent.SDK;
using CSweet.WorkManagement.Contracts;

namespace CSweet.Agent.TechnicalDirector.VideoGame.Tests;

public sealed partial class TechnicalReviewHarnessTests
{
    [Theory]
    [InlineData(6, false)]
    [InlineData(7, true)]
    public async Task Glimmer_observations_review_one_capture_and_every_interpretation(int copies, bool failed)
    {
        var fixture = new ReviewFixture(2, 0) { Change = "repeated-observation" };
        var paths = fixture.PublishObservations(copies, failed);
        var result = await fixture.RunAsync();
        Assert.Equal(failed ? "rejected" : "approved", result.OutcomeCode);
        Assert.Equal(94000, fixture.CapturePayloadSeen);
        Assert.Equal(paths.Order(), fixture.AssertionsSeen.Order());
        Assert.Equal(1, fixture.Decisions);
        if (failed) Assert.Contains(result.Diagnostics, message => message.Contains("Chromium reported a failing scenario"));
        int sections = result.Output.GetProperty("sectionCount").GetInt32();
        Assert.True(fixture.FileCalls < sections * 0.7, $"Used {fixture.FileCalls} calls for {sections} sections.");
        output.WriteLine($"{copies} records, {sections} sections, {fixture.FileCalls} file calls, {fixture.PromptCharacters} input characters.");
        var replay = await fixture.RunAsync();
        Assert.Equal(result.OutcomeCode, replay.OutcomeCode);
        Assert.True(replay.Output.GetProperty("reusedVerdict").GetBoolean());
        Assert.Equal(0, fixture.FileCalls + fixture.Decisions);
    }

    [Theory]
    [InlineData("valid")]
    [InlineData("wrong-target")]
    [InlineData("wrong-publication")]
    [InlineData("malformed")]
    public async Task Repeat_review_prioritizes_only_the_current_comparison_and_detects_regression(string variant)
    {
        var fixture = new ReviewFixture(5, 0);
        var first = await fixture.RunAsync();
        Assert.Equal("rejected", first.OutcomeCode);
        fixture.PublishCorrection(variant);
        var repair = await fixture.RunAsync();
        Assert.Equal("approved", repair.OutcomeCode);
        Assert.Equal(1, fixture.FileCalls);
        Assert.Equal(4, repair.Output.GetProperty("reusedSections").GetInt32());
        Assert.Equal("resolved", Assert.Single(repair.Output.GetProperty("resolutions").EnumerateArray()).GetProperty("disposition").GetString());
        if (variant == "valid")
        {
            var delta = Assert.Single(fixture.FocusSeen);
            Assert.Equal("a/audio.js b/audio.js", Assert.Single(delta.GetProperty("changedPatchEntries").EnumerateArray()).GetString());
            Assert.False(delta.GetProperty("targetChanged").GetBoolean());
        }
        else Assert.Empty(fixture.FocusSeen);
        fixture.FocusSeen.Clear();
        fixture.Publish(false);
        var regression = await fixture.RunAsync();
        Assert.Equal("rejected", regression.OutcomeCode);
        Assert.Empty(fixture.FocusSeen);
        Assert.Contains(regression.Diagnostics, message => message.Contains("suspended"));
    }

    [LocalReviewFact, Trait("Category", "LocalInference")]
    public async Task Live_review_rejects_a_defect_and_accepts_the_correction_with_repeated_records()
    {
        using var model = new LocalReviewModel(usePlatformSchema: true);
        var fixture = new ReviewFixture(2, 0, model.ReplyAsync);
        fixture.PublishObservations(2, false, live: true);
        fixture.RegisterPublishedHistory();
        var first = await fixture.RunAsync();
        output.WriteLine($"{first.OutcomeCode} in {model.Calls} calls. {first.Summary}");
        Assert.Equal("rejected", first.OutcomeCode);
        Assert.Contains(first.Diagnostics, d => d.Contains("audio.js"));
        model.ResetUsage();
        fixture.PublishCorrection("valid", retainRecords: true);
        var corrected = await fixture.RunAsync();
        output.WriteLine($"{corrected.OutcomeCode} in {model.Calls} calls. {corrected.Summary}");
        Assert.Equal("approved", corrected.OutcomeCode);
        Assert.NotEmpty(fixture.FocusSeen);
        Assert.Equal(4, corrected.Output.GetProperty("reusedSections").GetInt32());
        Assert.False(corrected.Output.GetProperty("reusedVerdict").GetBoolean());
    }

    private sealed partial class ReviewFixture
    {
        public List<JsonElement> FocusSeen { get; } = [];
        public List<GitHistoryQuery> HistoryReads { get; } = [];

        public void RegisterPublishedHistory() =>
            runtime.RegisterCapability<GitHistoryQuery, GitHistoryResult>(GitWorkspaceCapabilities.History, (query, _) =>
            {
                Assert.Equal(publication, query.Assignment.PublicationId);
                HistoryReads.Add(query);
                Assert.Equal(Source, query.Assignment.ExpectedCommitSha);
                Assert.Equal(item.Id, query.Assignment.WorkItemId);
                if (query.CommitSha is not null && query.CommitSha != Source)
                    throw new InvalidOperationException("Only this synthetic snapshot has history.");
                var file = query.Path;
                var diff = patch.Split("diff --git ").Skip(1).Where(f => file is null ||
                    f.StartsWith($"a/{file} b/{file}\n", StringComparison.Ordinal)).Select(f => "diff --git " + f).ToArray();
                var lines = diff.SelectMany(d => d.Split('\n')).Where(l => l.StartsWith('+') && !l.StartsWith("+++ "))
                    .Select((l, i) => new GitBlameLine(i + 1, i + 1, Source, "Publish source", l[1..], false))
                    .Skip(query.StartLine - 1).Take(query.LineCount).ToArray();
                return Task.FromResult(query.Operation == "blame"
                    ? new GitHistoryResult(Source, Source, file, lines, null, [], null, null, false, [])
                    : new GitHistoryResult(Source, Source, file, [], "Publish source", [],
                        string.Concat(diff)[Math.Min(query.Offset, diff.Sum(d => d.Length))..], null, false, []));
            });

        public string[] PublishObservations(int copies, bool failed, bool live = false)
        {
            var records = new[] { "docs/observation-life-loss.md", "measurements/independent evidence.MD",
                "score.md", "docs/observation-launch-pause.md", "docs/observation-rebounds.md",
                "other/evidence.md", "docs/observation-powerups.md" }.Take(copies).ToArray();
            Publish(fixedAudio: !live);
            files = [.. files, .. records];
            var text = new StringBuilder($"Review base: {new string('b', 40)}\n").Append(patch);
            var record = JsonSerializer.Serialize(new { contract = 1, build = new string('c', 64), valid = true,
                passed = !failed, problems = Array.Empty<string>(), scenarios = new[] { new { id = "load",
                    passed = !failed, checks = new[] { new { name = "loads", expected = true, observed = !failed, passed = !failed } },
                    events = new[] { new { type = "loaded", data = live ? "ok" : new string('~', 94000) } } } } });
            foreach (var file in records)
                text.Append($"diff --git a/{file} b/{file}\n--- /dev/null\n+++ b/{file}\n@@ -0,0 +1,6 @@\n")
                    .Append($"+independent-document-assertion {file} records load only.\n+<!-- csweet:observed:begin -->\n")
                    .Append($"+```json\n+{record}\n+```\n+<!-- csweet:observed:end -->\n");
            patch = text.ToString();
            Source = Hash(patch)[..40];
            return records.Select(f => $"a/{f} b/{f}").ToArray();
        }

        public void PublishCorrection(string variant, bool retainRecords = false)
        {
            var prior = Source;
            if (retainRecords)
            {
                publication = Guid.NewGuid();
                patch = patch.Replace("+  emit('ready'", "+  if (ctx.state !== 'running') return;\n+  emit('ready'", StringComparison.Ordinal)
                    .Replace("@@ -0,0 +1,3 @@", "@@ -0,0 +1,4 @@", StringComparison.Ordinal);
                Source = Hash(patch)[..40];
            }
            else Publish(true);
            var changes = new ReviewChanges(variant == "wrong-publication" ? Guid.NewGuid() : publication, Source,
                new string(variant == "wrong-target" ? 'd' : 'b', 40), prior, new string('b', 40),
                ["a/audio.js b/audio.js"], [], files.Length - 1);
            assignment = assignment with { Traversal = 1, AssignmentRevision = 2, StageExecutionId = Guid.NewGuid(), AttemptId = Guid.NewGuid(),
                Evidence = [new(ReviewVerification.HistoryKind, ReviewChanges.Name,
                    variant == "malformed" ? "{" : JsonSerializer.Serialize(changes, Json), "application/json")] };
        }
    }
}
