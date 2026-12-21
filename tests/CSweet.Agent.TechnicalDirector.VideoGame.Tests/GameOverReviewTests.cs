using System.Text.Json;
using CSweet.WorkManagement.Contracts;

namespace CSweet.Agent.TechnicalDirector.VideoGame.Tests;

public sealed partial class TechnicalReviewHarnessTests
{
    [Theory, Trait("Category", "AgentHarness")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Game_over_tool_narration_preserves_the_terminal_judgment_and_fresh_history(bool malformed)
    {
        var fixture = new ReviewFixture(2, 0) { Change = "game-over", Malformed = malformed };
        fixture.PublishGameOver();
        fixture.RegisterPublishedHistory();
        var result = await fixture.RunAsync();
        Assert.Single(fixture.HistoryReads);
        if (malformed)
        {
            Assert.Equal(WorkExecutionDispositions.Blocked, result.Disposition);
            Assert.Equal("invalid-review-response", result.Output.GetProperty("reviewProcessingFailure").GetString());
            Assert.Equal(4, fixture.FinalSections);
            Assert.Equal(0, fixture.Decisions);
            fixture.Malformed = false;
            fixture.FinalSections = 0;
            fixture.Resume();
            result = await fixture.RunAsync();
            Assert.Equal(1, result.Output.GetProperty("reusedSections").GetInt32());
            Assert.Equal(2, fixture.HistoryReads.Count);
        }
        Assert.Equal(1, fixture.FinalSections);
        Assert.Equal(1, fixture.Decisions);
        Assert.True(fixture.SawObservation);
        Assert.True(result.OutcomeCode == "rejected", result.Summary);
        Assert.Contains(result.Diagnostics, m => m.Contains("suspended"));
        var replay = await fixture.RunAsync();
        Assert.Equal("rejected", replay.OutcomeCode);
        Assert.True(replay.Output.GetProperty("reusedVerdict").GetBoolean());
        Assert.Equal(0, fixture.FileCalls + fixture.Decisions);
        Assert.Equal(malformed ? 2 : 1, fixture.HistoryReads.Count);
    }

    [Theory, Trait("Category", "AgentHarness")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Powerups_unfinished_Git_requests_get_one_evidence_only_correction(bool restart)
    {
        var fixture = new ReviewFixture(2, 0) { Change = "game-over", Powerups = true, Malformed = restart };
        fixture.PublishGameOver();
        fixture.RegisterPublishedHistory();
        var result = await fixture.RunAsync();
        if (restart)
        {
            Assert.Equal(WorkExecutionDispositions.Blocked, result.Disposition);
            Assert.Equal(4, fixture.FinalSections);
            Assert.Equal(0, fixture.Decisions);
            fixture.Malformed = false;
            fixture.FinalSections = 0;
            fixture.Resume();
            result = await fixture.RunAsync();
            Assert.Equal(11, result.Output.GetProperty("reusedSections").GetInt32());
            Assert.Equal(2, fixture.FileCalls);
        }
        Assert.True(result.OutcomeCode == "rejected", result.Summary);
        Assert.Contains(result.Diagnostics, m => m.Contains("suspended"));
        Assert.Empty(fixture.HistoryReads);
        Assert.Equal(2, fixture.FinalSections);
        Assert.Equal(11, fixture.MeasurementOffsets.Count);
        Assert.Equal(1, fixture.Decisions);
        Assert.True((await fixture.RunAsync()).Output.GetProperty("reusedVerdict").GetBoolean());
        Assert.Equal(0, fixture.FileCalls + fixture.Decisions);
    }

    private sealed partial class ReviewFixture
    {
        public bool Malformed, SawObservation, Powerups;
        public HashSet<int> MeasurementOffsets { get; } = [];
        private string ObservationFile => Powerups ? "docs/observation-powerups.md" : "docs/observation-game-over.md";
        public int FinalSections;

        public void PublishGameOver()
        {
            files[1] = ObservationFile;
            Publish(false);
            if (Powerups)
            {
                var capture = new { contract = 1, build = new string('c', 64),
                    scenarios = new[] { new { id = "powerups", passed = true, data = new string('~', 246000) } } };
                patch += "+" + JsonSerializer.Serialize(capture, Json) + "\n";
            }
            else patch += "+The scenario scores 40 points. Recorded finalScore 90, highScore 90.\n";
            Source = Hash(patch)[..40];
        }

        public void Resume() => assignment = assignment with { AttemptId = Guid.NewGuid() };

        public JsonElement? GameOverTurn(JsonElement prompt, JsonElement[] messages, JsonElement request)
        {
            var history = request.TryGetProperty("tools", out var offered) && offered.ValueKind == JsonValueKind.Array &&
                offered.EnumerateArray().Any(t => t.GetRawText().Contains("git_show"));
            if (!prompt.TryGetProperty("page", out var page))
            {
                if (prompt.TryGetProperty("reference", out _)) Assert.True(history);
                SawObservation = prompt.GetRawText().Contains("HUD score 90");
                return null;
            }
            if (!page.GetProperty("file").GetString()!.EndsWith(ObservationFile))
            {
                Assert.True(history);
                return null;
            }
            if (Powerups)
            {
                Assert.False(history);
                var offset = page.GetProperty("offset").GetInt32();
                MeasurementOffsets.Add(offset);
                if (offset < 240000) return null;
            }
            // The final provider turn on #24 was 1628 characters. The 100 characters in the
            // earlier tool call plus a separator made the old validator see 1729 characters.
            const string progress = "Fixing the schema error — re-inspecting the observation file and returning one complete JSON object.";
            var tools = messages.Count(m => m.GetProperty("role").GetString() == "tool");
            var correction = messages.Length == 4 && messages[3].GetProperty("role").GetString() == "user";
            if (!Powerups && !correction && tools < 2)
                return JsonSerializer.SerializeToElement(new { role = "assistant", finishReason = "tool_calls",
                    contents = new object[] {
                        new { kind = "text", text = tools == 0 ? progress : "" },
                        new { kind = "function_call", callId = $"show-{tools}", name = "git_show",
                            arguments = new { path = ObservationFile } }
                    } });
            FinalSections++;
            if (Powerups)
            {
                var failed = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "glimmer-powerups-incomplete.txt"))
                    .ReplaceLineEndings("\n").TrimEnd();
                Assert.Equal(572, failed.Length);
                if (correction) Assert.Equal(failed, messages[2].GetProperty("text").GetString());
                return JsonSerializer.SerializeToElement(new { role = "assistant", finishReason = "stop",
                    text = correction && !Malformed ? JsonSerializer.Serialize(Answer(prompt), Json) : failed });
            }
            var reply = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "glimmer-game-over-section.json")).TrimEnd();
            Assert.Equal(1628, reply.Length);
            return JsonSerializer.SerializeToElement(new { role = "assistant", finishReason = "stop",
                text = Malformed ? progress + "\n" + reply : reply });
        }
    }
}
