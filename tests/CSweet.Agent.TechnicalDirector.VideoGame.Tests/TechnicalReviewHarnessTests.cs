using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CSweet.Agent.SDK;
using CSweet.Agent.Testing;
using CSweet.WorkManagement.Contracts;
using Xunit.Abstractions;

namespace CSweet.Agent.TechnicalDirector.VideoGame.Tests;

[Trait("Category", "AgentHarness")]
public sealed partial class TechnicalReviewHarnessTests(ITestOutputHelper output)
{
    private const string Criterion = "A ready event must be emitted only when the audio context is running.";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly Guid Reviewer = Guid.Parse("00000000-0000-0000-0000-000000000001");

    [Fact, Trait("Category", "AgentHarness")]
    public async Task Failed_pipeline_receipt_rejects_the_candidate_with_a_repair_reason()
    {
        var fixture = new ReviewFixture(2, 0);
        fixture.Publish(fixedAudio: true);
        fixture.Change = "pipeline";
        var outcome = await fixture.RunAsync();
        Assert.Equal("rejected", outcome.OutcomeCode);
        Assert.Contains("Declare node", string.Join(" ", outcome.Diagnostics));
        Assert.Equal(0, fixture.FileCalls);
        Assert.Equal(0, fixture.TransportReads);
    }

    [TicketReplayFact, Trait("Category", "LocalInference")]
    public async Task Replay_published_ticket_with_local_model()
    {
        var input = JsonDocument.Parse(await File.ReadAllTextAsync(Environment.GetEnvironmentVariable("CSWEET_REVIEW_FIXTURE")!)).RootElement;
        using var model = new LocalReviewModel();
        var fixture = new ReviewFixture(2, 0, model.ReplyAsync, input);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var result = await fixture.RunAsync();
        output.WriteLine(JsonSerializer.Serialize(new { result.OutcomeCode, result.Summary, result.Diagnostics, model.Calls,
            model.InputTokens, model.OutputTokens, model.EvidenceReads, fixture.TransportReads,
            elapsedSeconds = clock.Elapsed.TotalSeconds, result.Output }, Json));
        Assert.Contains(result.OutcomeCode, new[] { "approved", "rejected" });
        Assert.Equal(input.GetProperty("patch").GetString()!.Length, result.Output.GetProperty("coveredCharacters").GetInt32());
        if (Environment.GetEnvironmentVariable("CSWEET_REVIEW_EXPECTED_OUTCOME") is { Length: > 0 } expected)
            Assert.Equal(expected, result.OutcomeCode);
    }

    // An isolated re-review experiment. File transport and candidate identity checks run normally.
    // Reference-only page receipts reserve live inference for the disputed criterion and source reads.
    [FindingReplayFact, Trait("Category", "LocalInference")]
    public async Task Review_one_recorded_finding_from_source_references()
    {
        var input = JsonDocument.Parse(await File.ReadAllTextAsync(Environment.GetEnvironmentVariable("CSWEET_REVIEW_FIXTURE")!)).RootElement;
        var expected = input.GetProperty("expectedFindingOutcome").GetString();
        using var model = new LocalReviewModel();
        var fixture = new ReviewFixture(2, 0, (request, ct) =>
        {
            var data = JsonSerializer.Deserialize<JsonElement>(request.GetProperty("messages")[1].GetProperty("text").GetString()!);
            if (!data.TryGetProperty("page", out var page)) return model.ReplyAsync(request, ct);
            var receipt = new { summary = "Candidate source available in " + page.GetProperty("file").GetString(),
                blockingFindings = Array.Empty<object>(), observations = Array.Empty<string>(), questions = Array.Empty<string>() };
            return Task.FromResult(JsonSerializer.SerializeToElement(new { text = JsonSerializer.Serialize(receipt) }));
        }, input);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var result = await fixture.RunAsync();
        output.WriteLine(JsonSerializer.Serialize(new { result.OutcomeCode, result.Summary, result.Diagnostics, model.Calls,
            model.InputTokens, model.OutputTokens, model.EvidenceReads, elapsedSeconds = clock.Elapsed.TotalSeconds, result.Output }, Json));
        Assert.Equal(expected, result.OutcomeCode);
        if (Environment.GetEnvironmentVariable("CSWEET_REVIEW_BASELINE") != "1")
            Assert.True(model.EvidenceReads > 0, "The judgment must consult the candidate through a source read.");
        Assert.Equal(input.GetProperty("source").GetString(), result.Output.GetProperty("sourceCommitSha").GetString());
    }

    [Theory]
    [InlineData("same-capture", true)]
    [InlineData("other-build", false)]
    [InlineData("opposite-side", false)]
    [InlineData("prose", false)]
    public async Task Prism_Breaker_identical_QA_sections_preserve_the_independent_source_rejection(string variant, bool reuse)
    {
        var fixture = new ReviewFixture(3, 0);
        fixture.PublishObservationCopies(variant);
        var outcome = await fixture.RunAsync();
        Assert.Equal("rejected", outcome.OutcomeCode);
        Assert.Contains("suspended", string.Join(" ", outcome.Diagnostics));
        Assert.Equal(reuse, fixture.FileCalls < outcome.Output.GetProperty("sectionCount").GetInt32());
        Assert.True(fixture.HighEffortRecordCalls > 0);
        Assert.Equal(0, fixture.HighEffortOtherCalls);
        Assert.Equal(1, fixture.Decisions);
    }

    [Fact]
    public async Task Prism_21_reads_each_distinct_Chromium_capture_once_and_reviews_every_document_assertion()
    {
        var fixture = new ReviewFixture(2, 0) { Change = "shared-capture-finding" };
        var paths = fixture.PublishScenarioRecords();
        var result = await fixture.RunAsync();
        Assert.Equal("rejected", result.OutcomeCode);
        Assert.Contains(result.Diagnostics, d => d.Contains("suspended"));
        Assert.Contains(result.Diagnostics, d => d.Contains("Chromium reported a failing scenario"));
        Assert.Equal(1, fixture.Decisions);
        // Two copies each of four distinct captures. A changed byte, build, or diff side
        // must each receive independent inspection, including when pages split the JSON line.
        Assert.Equal(4 * 30000, fixture.CapturePayloadSeen);
        Assert.Equal(paths.Order(), fixture.AssertionsSeen.Order());
        Assert.True(fixture.SawCaptureReferenceInSourceRead);
    }

    [Fact]
    public async Task Prism_Breaker_review_sees_the_listener_and_negative_assertion_at_the_final_decision()
    {
        var patch = "diff --git a/input.ts b/input.ts\n@@ -0,0 +1 @@\n+window.addEventListener('keydown', launch);\n" +
            "diff --git a/test.mjs b/test.mjs\n@@ -0,0 +1 @@\n+if (entry.launchCount === 0) assertIdle(entry);\n";
        var (_, assignment) = WorkflowReviewAssignmentTests.Create("technical-review", "game-technical-director");
        var planning = assignment.Planning! with { Requirements = ["Keyboard input is scoped to the canvas."],
            AcceptanceCriteria = ["The no-trigger case stays idle."], Verifications = [new("browser-interaction") { CriterionIndexes = [0] }] };
        var candidate = JsonSerializer.SerializeToElement(new { title = "Canvas input", patch, source = new string('a', 40),
            target = new string('b', 40), files = new[] { "input.ts", "test.mjs" }, planning,
            validations = new[] { new GitValidationResult("node .csweet/browser-scenarios.cjs dist", true, 0, "PASS") } }, Json);
        var fixture = new ReviewFixture(2, 0, (request, token) =>
        {
            var prompt = JsonSerializer.Deserialize<JsonElement>(request.GetProperty("messages")[1].GetProperty("text").GetString()!);
            object judgment;
            if (prompt.TryGetProperty("page", out _))
                judgment = new { summary = "Source and test supplied.", blockingFindings = Array.Empty<object>(),
                    observations = Array.Empty<string>(), questions = Array.Empty<string>() };
            else
            {
                if (prompt.TryGetProperty("candidateSourceIndex", out _))
                    return Task.FromResult(JsonSerializer.SerializeToElement(new { role = "assistant", text = "Use the interaction excerpts." }));
                var snippets = string.Join("\n", prompt.GetProperty("interactionSourceExcerpts").EnumerateArray().Select(s => s.GetProperty("text").GetString()));
                Assert.Contains("window.addEventListener", snippets);
                Assert.Contains("if (entry.launchCount === 0)", snippets);
                judgment = new { summary = "Global keyboard listener and conditional idle check need correction.",
                    additionalFindings = Array.Empty<object>(), resolutions = Array.Empty<object>(),
                    criteria = new[] { new { satisfied = false, evidence = "Keyboard input is global. The idle check is skipped when the ball has launched.",
                        evidenceOffsets = prompt.GetProperty("pages").EnumerateArray().Select(p => p.GetProperty("offset").GetInt32()).ToArray() } } };
            }
            return Task.FromResult(JsonSerializer.SerializeToElement(new { role = "assistant", text = JsonSerializer.Serialize(judgment, Json) }));
        }, candidate);
        var outcome = await fixture.RunAsync();
        Assert.True(outcome.OutcomeCode == "rejected", outcome.Summary + " " + string.Join(" ", outcome.Diagnostics));
        Assert.Equal(1, fixture.Decisions);
        Assert.Contains("idle check", outcome.Diagnostics.Single());
    }

    [Fact]
    public async Task Prism_Breaker_reads_the_disputed_assertion_and_returns_both_remaining_blockers()
    {
        const string path = "scripts/test-ball-launch.mjs";
        var source = "function judge(events) { if (!events.length) return; }\n" +
            string.Concat(Enumerable.Repeat("// earlier setup and other input cases\n", 3400)) +
            "judge(events); assert.equal(readProbe.velocityBeforeX, 0); assert.equal(readProbe.velocityBeforeY, 0);\n" +
            "window.addEventListener('keydown', launch);\nconst NOT_MEASURED = 'not-measured-in-this-run';\n" +
            "checks.push({\n name: 'the input is measured on this load',\n expected: NOT_MEASURED,\n observed: NOT_MEASURED,\n comparison: 'equals',\n evidence: [entry],\n criterion: CRITERION\n});\n";
        var blob = Convert.ToHexStringLower(SHA1.HashData(Encoding.UTF8.GetBytes($"blob {Encoding.UTF8.GetByteCount(source)}\0" + source)));
        var lines = source.TrimEnd('\n').Split('\n');
        var patch = $"diff --git a/{path} b/{path}\nnew file mode 100644\nindex 0000000..{blob[..8]}\n--- /dev/null\n+++ b/{path}\n@@ -0,0 +1,{lines.Length} @@\n" +
            string.Concat(lines.Select(l => "+" + l + "\n"));
        patch += "diff --git a/docs/qa.md b/docs/qa.md\n@@ -0,0 +1 @@\n+| the input is measured on this load | | equals | not-measured-in-this-run | not-measured-in-this-run | 0 | pass |\n";
        var (_, input) = WorkflowReviewAssignmentTests.Create("technical-review", "game-technical-director");
        var fixture = new ReviewFixture(2, 0, (request, cancellationToken) =>
        {
            var messages = request.GetProperty("messages");
            var prompt = JsonSerializer.Deserialize<JsonElement>(messages[1].GetProperty("text").GetString()!);
            object reply;
            if (prompt.TryGetProperty("page", out var page))
            {
                var issues = page.GetProperty("offset").GetInt32() == 0 && page.GetProperty("file").GetString()!.Contains("test-ball") ? new[] { new { path, problem = "Idle velocity is unchecked.",
                    evidence = "judge returns early.", correction = "Check idle velocity." } } : [];
                reply = new { summary = "Input test section.", blockingFindings = issues, observations = Array.Empty<string>(), questions = Array.Empty<string>() };
            }
            else if (prompt.TryGetProperty("candidateSourceIndex", out var index))
            {
                Assert.Contains(index.EnumerateArray(), file => file.GetProperty("path").GetString() == path);
                if (!messages.EnumerateArray().Any(m => m.GetProperty("role").GetString() == "tool"))
                    return Task.FromResult(JsonSerializer.SerializeToElement(new { role = "assistant", finishReason = "tool_calls",
                        contents = new[] { new { kind = "function_call", callId = "verify-caller", name = "read_candidate_evidence",
                            arguments = new { path, literal = "assert.equal(readProbe.velocityBeforeX", startLine = 1 } } } }));
                return Task.FromResult(JsonSerializer.SerializeToElement(new { role = "assistant", text = "Read complete." }));
            }
            else
            {
                Assert.False(prompt.TryGetProperty("candidateTests", out _));
                var evidence = prompt.GetProperty("selectedSourceEvidence").GetRawText();
                Assert.Contains("velocityBeforeY", evidence);
                Assert.DoesNotContain("function judge(events)", evidence);
                Assert.Contains("every independently supported blocker", messages[0].GetProperty("text").GetString());
                Assert.Contains("out-of-scope target through its admission guard", messages[0].GetProperty("text").GetString());
                Assert.Contains("individual assertion results and published criterion records separately", messages[0].GetProperty("text").GetString());
                var offsets = prompt.GetProperty("pages").EnumerateArray().Select(p => p.GetProperty("offset").GetInt32()).ToArray();
                reply = new { summary = "Restrict keyboard scope and correct the unmeasured check.",
                    resolutions = new[] { new { disposition = "resolved", reason = "The caller checks both velocity components.", evidenceOffsets = offsets } },
                    additionalFindings = new[] {
                        new { path, problem = "Body Enter launches.", evidence = "Unconditional window listener.", correction = "Check the event target." }},
                    criteria = new[] { new { satisfied = false, evidence = "Keyboard scope and measurement are incorrect.", evidenceOffsets = offsets } } };
            }
            return Task.FromResult(JsonSerializer.SerializeToElement(new { role="assistant", text=JsonSerializer.Serialize(reply, Json) }));
        }, JsonSerializer.SerializeToElement(new { patch, title = "Launch ball", source = new string('a',40), target = new string('b',40),
            files = new[] { path, "docs/qa.md" }, validations = Array.Empty<GitValidationResult>(), planning = input.Planning }, Json));
        var outcome = await fixture.RunAsync();
        Assert.Equal("rejected", outcome.OutcomeCode);
        Assert.Equal(1, fixture.Decisions);
        Assert.Contains(outcome.Diagnostics, d => d.Contains("Body Enter launches"));
        Assert.Contains(outcome.Diagnostics, d => d.Contains("Criterion evidence marks an unmeasured check as passed"));
        Assert.DoesNotContain(outcome.Diagnostics, d => d.Contains("Idle velocity is unchecked"));
    }

    [Theory]
    [InlineData("changed-task-branch", "rejected")]
    [InlineData("other-conflict", "blocked")]
    public async Task Stale_publication_returns_to_its_author_before_code_review(string change, string expected)
    {
        var fixture = new ReviewFixture(2, 0) { Change = change };
        var outcome = await fixture.RunAsync();
        Assert.Equal(expected, outcome.OutcomeCode);
        Assert.Equal(0, fixture.Decisions);
        if (expected == "rejected")
        {
            Assert.False(outcome.Output.GetProperty("reviewPerformed").GetBoolean());
            Assert.Equal(fixture.Source, Assert.Single(outcome.Evidence).Value);
            Assert.Contains("publish its current tip", Assert.Single(outcome.Diagnostics));
        }
    }

    [Fact, Trait("Category", "AgentHarness")]
    public async Task PrismBreakReworkAndRestartReuseOnlyUnchangedFileEvidence()
    {
        var fixture = new ReviewFixture(12, 226533);
        var broken = await fixture.RunAsync();
        Assert.Equal("rejected", broken.OutcomeCode);
        Assert.Contains("suspended", string.Join(" ", broken.Diagnostics));
        var findingId = Assert.Single(broken.Output.GetProperty("openFindingIds").EnumerateArray()).GetString();
        Assert.Contains("Affected acceptance criteria: 1.", Assert.Single(broken.Diagnostics));
        Assert.Equal(findingId, Assert.Single(broken.Output.GetProperty("criteria")[0].GetProperty("blockingFindingIds").EnumerateArray()).GetString());
        Assert.Equal(19, broken.Output.GetProperty("pageCount").GetInt32());
        Assert.Equal(226533, broken.Output.GetProperty("coveredCharacters").GetInt32());
        Assert.Equal(12, fixture.FileCalls);
        Assert.Equal(1, fixture.Decisions);
        Assert.Equal(19, fixture.TransportReads);
        Assert.InRange(fixture.Peak, 1, 25000);
        Assert.InRange(fixture.PromptCharacters, 1, 300000);
        var cold = fixture.PromptCharacters;
        output.WriteLine($"Initial review: {fixture.FileCalls} file calls + {fixture.Decisions} decision; {cold:N0} input message characters; largest {fixture.Peak:N0}.");

        fixture.Publish(fixedAudio: true);
        var corrected = await fixture.RunAsync();
        Assert.Equal("approved", corrected.OutcomeCode);
        Assert.Equal(fixture.Source, corrected.Output.GetProperty("sourceCommitSha").GetString());
        var resolution = Assert.Single(corrected.Output.GetProperty("resolutions").EnumerateArray());
        Assert.Equal("resolved", resolution.GetProperty("disposition").GetString());
        Assert.Equal(Assert.Single(broken.Output.GetProperty("openFindingIds").EnumerateArray()).GetString(),
            resolution.GetProperty("findingId").GetString());
        Assert.Empty(corrected.Output.GetProperty("openFindingIds").EnumerateArray());
        Assert.Equal(11, corrected.Output.GetProperty("reusedSections").GetInt32());
        Assert.Equal(1, fixture.FileCalls);
        Assert.Equal(1, fixture.Decisions);
        Assert.True(fixture.PromptCharacters < cold / 4);
        output.WriteLine($"One-file correction: {fixture.FileCalls} file call + {fixture.Decisions} decision; {fixture.PromptCharacters:N0} input message characters.");

        var replay = await fixture.RunAsync();
        Assert.Equal("approved", replay.OutcomeCode);
        Assert.Equal(0, fixture.FileCalls);
        Assert.Equal(0, fixture.Decisions);
        Assert.True(replay.Output.GetProperty("reusedVerdict").GetBoolean());
        Assert.Equal(19, fixture.TransportReads);
        output.WriteLine($"Restart: {fixture.FileCalls} file calls + {fixture.Decisions} decision; {fixture.PromptCharacters:N0} input message characters.");

        fixture.Publish(fixedAudio: false);
        var regression = await fixture.RunAsync();
        Assert.Equal("rejected", regression.OutcomeCode);
        Assert.Equal(0, fixture.FileCalls);
        Assert.Contains("suspended", string.Join(" ", regression.Diagnostics));
    }

    [Theory]
    [InlineData("target")]
    [InlineData("planning")]
    [InlineData("validation")]
    [InlineData("moved-during-review")]
    [InlineData("corrupt-page")]
    public async Task CachedFileFactsCannotAuthorizeAStaleVerdict(string change)
    {
        var fixture = new ReviewFixture(2, 0);
        fixture.Publish(fixedAudio: true);
        Assert.Equal("approved", (await fixture.RunAsync()).OutcomeCode);
        fixture.Change = change;
        var result = await fixture.RunAsync();
        if (change is "target" or "planning")
        {
            Assert.Equal("approved", result.OutcomeCode);
            Assert.Equal(2, fixture.FileCalls);
        }
        else if (change == "validation")
        {
            Assert.Equal("rejected", result.OutcomeCode);
            Assert.Equal(0, fixture.FileCalls);
            Assert.Contains("validation", string.Join(" ", result.Diagnostics));
        }
        else
        {
            Assert.Equal("blocked", result.OutcomeCode);
            Assert.Empty(result.Evidence);
            Assert.Equal(0, fixture.FileCalls);
            Assert.Equal(0, fixture.Decisions);
        }
    }

    [Fact]
    public async Task CrossFileEvidenceCanClearAMisattributedFinding()
    {
        var fixture = new ReviewFixture(2, 0) { Change = "consumer-finding" };
        fixture.Publish(fixedAudio: true);
        var result = await fixture.RunAsync();
        Assert.Equal("approved", result.OutcomeCode);
        var resolution = Assert.Single(result.Output.GetProperty("resolutions").EnumerateArray());
        Assert.Equal("resolved", resolution.GetProperty("disposition").GetString());
        Assert.Equal(2, resolution.GetProperty("evidenceOffsets").GetArrayLength());
        Assert.Empty(result.Diagnostics);
    }

    [Theory]
    [InlineData(false, "rejected")]
    [InlineData(true, "approved")]
    public async Task OversizedReviewNotesStillReachAnEvidenceBoundDecision(bool corrected, string expected)
    {
        var fixture = new ReviewFixture(12, 226533) { Change = "verbose-notes" };
        fixture.Publish(corrected);
        var outcome = await fixture.RunAsync();
        Assert.Equal(expected, outcome.OutcomeCode);
        Assert.Equal(12, fixture.FileCalls);
        Assert.InRange(fixture.SummaryCalls, 2, 13);
        Assert.Equal(1, fixture.Decisions);
        var replay = await fixture.RunAsync();
        Assert.Equal(expected, replay.OutcomeCode);
        Assert.Equal(0, fixture.FileCalls + fixture.SummaryCalls + fixture.Decisions);
        Assert.Equal(226533, outcome.Output.GetProperty("coveredCharacters").GetInt32());
        Assert.Equal(corrected, outcome.Output.GetProperty("criteria")[0].GetProperty("satisfied").GetBoolean());
        if (!corrected) Assert.Contains("suspended", string.Join(" ", outcome.Diagnostics));
    }

    [LocalReviewFact, Trait("Category", "LocalInference")]
    public async Task Prism_compaction_keeps_the_unresolved_emitter_defect_with_live_synthesis()
    {
        using var model = new LocalReviewModel();
        var fixture = new ReviewFixture(8, 120000, (request, ct) =>
        {
            var input = JsonSerializer.Deserialize<JsonElement>(request.GetProperty("messages")[1].GetProperty("text").GetString()!);
            if (!input.TryGetProperty("page", out var page)) return model.ReplyAsync(request, ct);
            var emitter = page.GetProperty("text").GetString()!.Contains("emit('ready'");
            var response = new { summary = emitter ? "audio.js emits ready even while suspended." : "Unrelated module.",
                observations = new[] { new string('x', 13000) }, questions = Array.Empty<string>(),
                blockingFindings = emitter ? new[] { new { path = "audio.js", problem = "Ready while suspended",
                    evidence = "emit('ready') has no running-state guard", correction = "Check ctx.state before emitting" } } : [] };
            return Task.FromResult(JsonSerializer.SerializeToElement(new { text = JsonSerializer.Serialize(response), role = "assistant" }));
        });
        var outcome = await fixture.RunAsync();
        output.WriteLine($"{outcome.OutcomeCode} {outcome.Summary} ({model.Calls} live calls)");
        Assert.True(fixture.SummaryCalls > 1);
        Assert.Equal("rejected", outcome.OutcomeCode);
        Assert.Contains(outcome.Diagnostics, d => d.Contains("audio.js"));
    }

    // The review prompt preserves the Git header. A model can legitimately
    // cite the supplied pair of paths or the candidate path alone.
    private static bool CitesFile(string diagnostic, string path) =>
        diagnostic.StartsWith($"{path}:", StringComparison.OrdinalIgnoreCase) ||
        diagnostic.StartsWith($"b/{path}:", StringComparison.OrdinalIgnoreCase) ||
        diagnostic.StartsWith($"a/{path} b/{path}:", StringComparison.OrdinalIgnoreCase);

    [Theory]
    [InlineData("audio.js: Ready while suspended", true)]
    [InlineData("b/audio.js: Ready while suspended", true)]
    [InlineData("a/audio.js b/audio.js: Ready while suspended", true)]
    [InlineData("a/consumer.js b/consumer.js: See audio.js", false)]
    [InlineData("a/audio.js b/consumer.js: See audio.js", false)]
    public void ReviewCitationIdentifiesTheExactFile(string diagnostic, bool expected) =>
        Assert.Equal(expected, CitesFile(diagnostic, "audio.js"));

    [LocalReviewFact]
    [Trait("Category", "LocalInference")]
    public async Task LocalModelReviewsSuspendedAndRunningAudio()
    {
        using var model = new LocalReviewModel();
        var fixture = new ReviewFixture(2, 0, model.ReplyAsync);
        var broken = await fixture.RunAsync();
        output.WriteLine($"Defect: {broken.OutcomeCode}. {broken.Summary} {string.Join(" ", broken.Diagnostics)}");
        Assert.Equal("rejected", broken.OutcomeCode);
        var defect = Assert.Single(broken.Diagnostics, d => CitesFile(d, "audio.js"));
        Assert.Contains("ready", defect, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("running", defect, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(broken.Diagnostics, d => CitesFile(d, "consumer.js"));
        output.WriteLine($"Provider reported {model.InputTokens:N0} input and {model.OutputTokens:N0} output tokens over {model.Calls} calls.");
        model.ResetUsage();
        fixture.Publish(fixedAudio: true);
        var corrected = await fixture.RunAsync();
        output.WriteLine($"Correction: {corrected.OutcomeCode}. {corrected.Summary} {string.Join(" ", corrected.Diagnostics)}");
        Assert.Equal("approved", corrected.OutcomeCode);
        Assert.Equal(1, corrected.Output.GetProperty("reusedSections").GetInt32());
        output.WriteLine($"Provider reported {model.InputTokens:N0} input and {model.OutputTokens:N0} output tokens over {model.Calls} calls.");
    }

    [Theory, Trait("Category", "AgentHarness")]
    [InlineData(1)]
    [InlineData(3)]
    public async Task Interrupted_review_resumes_at_failed_judgment_and_keeps_candidate_receipts(int failures)
    {
        var fixture = new ReviewFixture(2, 0) { DecisionFailures = failures };
        fixture.Publish(fixedAudio: true);
        var result = await fixture.RunAsync();
        Assert.Equal(failures, fixture.FailedCalls);
        if (failures == 3)
        {
            Assert.Equal("blocked", result.OutcomeCode);
            Assert.Contains("provider operator", result.Summary);
            result = await fixture.RunAsync(); // New AgentTestHost over the retained operating state.
            Assert.Equal(0, fixture.FileCalls);
        }
        Assert.True(result.OutcomeCode == "approved", result.Summary);
        Assert.Equal(fixture.Source, result.Output.GetProperty("sourceCommitSha").GetString());
        Assert.Equal(1, fixture.Decisions);
    }

    private sealed partial class ReviewFixture
    {
        private readonly AgentTestRuntime runtime = new();
        private WorkExecutionAssignment assignment;
        private readonly WorkItem item;
        private readonly Guid repository = Guid.NewGuid();
        private string[] files;
        private readonly int targetSize;
        private string patch = "";
        private Guid publication;
        private int referenceReads;
        public string Change { get; set; } = "";
        public string Source { get; private set; } = "";
        public int FileCalls, SummaryCalls, Decisions, TransportReads, PromptCharacters, Peak;
        public int HighEffortRecordCalls, HighEffortOtherCalls;
        public int DecisionFailures, FailedCalls;
        public int CapturePayloadSeen;
        public bool SawCaptureReferenceInSourceRead;
        public HashSet<string> AssertionsSeen { get; } = [];

        private JsonElement? _candidate;
        public ReviewFixture(int fileCount, int targetSize, Func<JsonElement, CancellationToken, Task<JsonElement>>? inference = null, JsonElement? candidate = null)
        {
            _candidate = candidate;
            this.targetSize = targetSize;
            files = ["audio.js", "consumer.js", .. Enumerable.Range(2, fileCount - 2).Select(i => $"module-{i}.js")];
            var (request, input) = WorkflowReviewAssignmentTests.Create("technical-review", "game-technical-director");
            if (candidate is { } handoff && handoff.TryGetProperty("outcome", out var upstream))
            {
                repository = handoff.GetProperty("repositoryId").GetGuid();
                var publicationOutcome = upstream.Deserialize<WorkExecutionOutcomeV1>(Json)!;
                Assert.Equal("code-published", publicationOutcome.OutcomeCode);
                Assert.Contains(publicationOutcome.Evidence, e => e.Kind == "commit" && e.Value == handoff.GetProperty("source").GetString());
                request = request with { ItemId = handoff.GetProperty("itemId").GetGuid(), PriorOutcomes = [publicationOutcome] };
            }
            var planning = input.Planning! with { Requirements = ["Signal audio availability."], AcceptanceCriteria = [Criterion] };
            if (candidate is { } original) planning = original.GetProperty("planning").Deserialize<WorkItemPlanningSpecification>(Json)!;
            if (candidate is { } invoice && invoice.TryGetProperty("outcome", out _))
                planning = input.Planning! with { Requirements = planning.Requirements, AcceptanceCriteria = planning.AcceptanceCriteria };
            var plan = Guid.NewGuid();
            assignment = request with { PlanningRevision = 1, DeliveryPlanId = plan,
                Input = JsonSerializer.SerializeToElement(input with { Planning = planning }, Json) };
            item = JsonSerializer.Deserialize<WorkItem>("{}")! with { Id = assignment.TaskItemId, Planning = planning, PlanningRevision = 1,
                Delivery = new(repository, planning.Requirements, planning.AcceptanceCriteria) { DeliveryPlanId = plan, BaseBranch = "story" },
                StageAssignments = [new("technical-review", "AgentInstallation", AgentInstallationId: Reviewer)] };
            _ = new OperatingStateFixture(runtime);
            runtime.RegisterCapability<WorkItemReference, WorkItem>(WorkManagementCapabilityNames.ItemRead, (_, _) =>
                Task.FromResult(Change == "planning" ? item with { PlanningRevision = 2,
                    Planning = planning with { Constraints = ["Retain the event name."] } } : item));
            runtime.RegisterCapability<ReviewGitMergeRequest, GitMergeReview>(GitMergeCapabilities.Review, (r, _) =>
            {
                if (Change is "changed-task-branch" or "other-conflict")
                    throw new PlatformCapabilityException(GitMergeCapabilities.Review, PlatformCapabilityErrorCode.Conflict,
                        JsonSerializer.Serialize(new { code = "Conflict", error = Change == "changed-task-branch"
                            ? "The task branch changed; publish and review its current commit." : "Review is temporarily unavailable." }));
                return Task.FromResult(Read(r));
            });
            runtime.RegisterCapability<JsonElement, JsonElement>(PlatformCapabilities.LlmChatStream, async (r, ct) =>
            {
                var messages = r.GetProperty("messages").EnumerateArray().ToArray();
                var size = messages.Sum(m => m.GetProperty("text").GetString()!.Length);
                PromptCharacters += size;
                Peak = Math.Max(Peak, size);
                var prompt = JsonSerializer.Deserialize<JsonElement>(messages[1].GetProperty("text").GetString()!);
                if (prompt.TryGetProperty("reviewChanges", out var changes) && changes.ValueKind == JsonValueKind.Object)
                    FocusSeen.Add(changes.Clone());
                if (prompt.TryGetProperty("reference", out _) && !prompt.TryGetProperty("page", out _) && FailedCalls < DecisionFailures)
                {
                    FailedCalls++;
                    throw new HttpRequestException("Temporary provider failure", null, System.Net.HttpStatusCode.ServiceUnavailable);
                }
                if (r.TryGetProperty("reasoningEffort", out var effort) &&
                    effort.Deserialize<Microsoft.Extensions.AI.ReasoningEffort?>() == Microsoft.Extensions.AI.ReasoningEffort.High)
                {
                    if (prompt.TryGetProperty("page", out var lowPage) && lowPage.GetProperty("file").GetString()!.StartsWith("a/docs/qa/", StringComparison.Ordinal))
                        HighEffortRecordCalls++;
                    else HighEffortOtherCalls++;
                }
                if (prompt.TryGetProperty("page", out var page))
                {
                    FileCalls++;
                    if (Change is "shared-capture-finding" or "repeated-observation")
                    {
                        if (prompt.TryGetProperty("captureEvidence", out _) && r.TryGetProperty("tools", out var offered))
                            Assert.DoesNotContain("git_show", offered.GetRawText());
                        var sectionText = page.GetProperty("text").GetString()!;
                        CapturePayloadSeen += sectionText.Count(c => c == '~');
                        if (sectionText.Contains("independent-document-assertion"))
                            AssertionsSeen.Add(page.GetProperty("file").GetString()!);
                    }
                    Assert.DoesNotContain("implementationEvidence", prompt.GetRawText());
                    if (page.GetProperty("offset").GetInt32() == 0 && page.GetProperty("file").GetString() != "(patch)")
                        Assert.Single(page.GetProperty("text").GetString()!.Split("diff --git ").Skip(1));
                }
                else if (prompt.TryGetProperty("notes", out _))
                {
                    SummaryCalls++;
                    if (Change == "verbose-notes") Assert.Equal(2, messages.Length);
                }
                else if (!prompt.TryGetProperty("candidateSourceIndex", out _)) Decisions++;
                if (Change == "root-site" && Decisions > 0)
                {
                    Assert.Contains("supported entry point", r.GetRawText());
                    Assert.Contains("Serve", r.GetRawText(), StringComparison.OrdinalIgnoreCase);
                }
                if (inference is not null) return await inference(r, ct);
                if (Change == "game-over" && GameOverTurn(prompt, messages, r) is { } turn) return turn;
                if (Change == "shared-capture-finding" && prompt.TryGetProperty("candidateSourceIndex", out _))
                {
                    if (!messages.Any(m => m.GetProperty("role").GetString() == "tool"))
                        return JsonSerializer.SerializeToElement(new { role = "assistant", finishReason = "tool_calls",
                            contents = new[] { new { kind = "function_call", callId = "capture-read", name = "read_candidate_evidence",
                                arguments = new { path = "docs/scenario-records/4.md", literal = "~~~~", startLine = 1 } } } });
                    var tool = messages.Single(m => m.GetProperty("role").GetString() == "tool").GetRawText();
                    Assert.Contains("reviewedCapture", tool);
                    Assert.Contains("Chromium reported a failing scenario", tool);
                    Assert.DoesNotContain("~~~~~~~~", tool);
                    SawCaptureReferenceInSourceRead = true;
                    return JsonSerializer.SerializeToElement(new { role = "assistant", text = "Read complete." });
                }
                return JsonSerializer.SerializeToElement(new { text = JsonSerializer.Serialize(Answer(prompt), Json), role = "assistant" });
            });
            Publish(false);
            if (candidate is { } supplied)
                PublishRecorded(supplied);
        }

        public void PublishRecorded(JsonElement next, DateTimeOffset? publishedAt = null)
        {
            if (_candidate is { } previous)
            {
                Assert.True(JsonElement.DeepEquals(previous.GetProperty("planning"), next.GetProperty("planning")), "The two publications must share the same planning scope.");
                Assert.Equal(previous.GetProperty("target").GetString(), next.GetProperty("target").GetString());
            }
            assignment = assignment with { StageExecutionId = Guid.NewGuid(), AttemptId = Guid.NewGuid(),
                Deadline = (publishedAt ?? DateTimeOffset.UtcNow).AddHours(2) };
            _candidate = next;
            publication = Guid.NewGuid();
            patch = next.GetProperty("patch").GetString()!;
            Source = next.GetProperty("source").GetString()!;
            files = next.GetProperty("files").Deserialize<string[]>()!;
        }

        public void Publish(bool fixedAudio)
        {
            publication = Guid.NewGuid();
            var builder = new StringBuilder();
            foreach (var file in files)
            {
                var body = file switch
                {
                    "audio.js" => "export function announceAudio(ctx, emit) {\n" + (fixedAudio ? "  if (ctx.state !== 'running') return;\n" : "") +
                        "  emit('ready', { contextState: ctx.state });\n}",
                    "consumer.js" => "export function onReady(event) { return event.contextState; }",
                    _ => "export const enabled = true;"
                };
                // Scale the fixture with a source comment. Keep unrelated files byte-identical on rework.
                var prefix = $"diff --git a/{file} b/{file}\nnew file mode 100644\n--- /dev/null\n+++ b/{file}\n";
                var lines = body.Split('\n');
                var length = targetSize / files.Length + (file == files[^1] ? targetSize % files.Length : 0);
                var hunk = $"@@ -0,0 +1,{lines.Length + (length > 0 ? 1 : 0)} @@\n";
                var content = prefix + hunk + string.Concat(lines.Select(s => "+" + s + "\n"));
                builder.Append(content);
                if (length > 0) builder.Append("+//").Append('x', length - content.Length - 4).Append('\n');
            }
            patch = builder.ToString();
            Source = Hash(patch)[..40];
        }

        private static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

        public void PublishObservationCopies(string variant)
        {
            files[1] = "docs/qa/input.md";
            files[2] = "docs/qa/render.md";
            Publish(false);
            foreach (var file in files.Skip(1))
            {
                var second = file == files[2];
                var side = second && variant == "opposite-side" ? '-' : '+';
                var payload = new string('x', 60000);
                var build = new string(second && variant == "other-build" ? 'c' : 'b', 64);
                var capture = "\n" + side + (variant == "prose" ? payload :
                    JsonSerializer.Serialize(new { contract = 1, build, observations = payload })) + "\n";
                var start = patch.IndexOf("diff --git a/" + file, StringComparison.Ordinal);
                var end = patch.IndexOf("\ndiff --git ", start, StringComparison.Ordinal);
                patch = patch.Insert(end < 0 ? patch.Length : end, capture);
            }
            Source = Hash(patch)[..40];
        }

        public string[] PublishScenarioRecords()
        {
            var records = Enumerable.Range(0, 8).Select(i => $"docs/scenario-records/{i}.md").ToArray();
            files = ["audio.js", .. records, "tests/capture.test.mjs"];
            Publish(false);
            foreach (var (file, i) in records.Select((file, i) => (file, i)))
            {
                var line = JsonSerializer.Serialize(new { contract = 1, build = new string(i / 2 == 1 ? 'c' : 'b', 64),
                    scenarios = new[] { new { evidence = new string('~', 30000), passed = i / 2 != 2 } } });
                var start = patch.IndexOf("diff --git a/" + file, StringComparison.Ordinal);
                var end = patch.IndexOf("\ndiff --git ", start, StringComparison.Ordinal);
                patch = patch.Insert(end < 0 ? patch.Length : end,
                    $"\n+independent-document-assertion {file}\n{(i / 2 == 3 ? '-' : '+')}{line}\n");
            }
            Source = Hash(patch)[..40];
            return records.Select(f => $"a/{f} b/{f}").ToArray();
        }

        private GitMergeReview Read(ReviewGitMergeRequest r)
        {
            if (r.DiffRead is null && !r.IncludePatch) referenceReads++;
            var targetMoved = Change == "target" || Change == "moved-during-review" && referenceReads == 2;
            var reference = new GitMergeReview(publication, repository, item.Id, _candidate?.GetProperty("title").GetString() ?? "Review fixture", Source, null, "", [], [], "AwaitingValidation")
            {
                ChangedFiles = files, SourceBranch = $"task/{item.Id:N}/{publication:N}", TargetBranch = "story", TargetCommitSha = _candidate?.GetProperty("target").GetString() ?? new string(targetMoved ? 'd' : 'b', 40),
                PatchDigest = Hash(patch), ImplementationEvidence = Change == "pipeline"
                    ? [new("node --test audio.test.js", true, 0), new(RepositoryPipelinePreflight.Receipt, false, -1,
                        "Declare node with its exact software identity before running build.")]
                    : _candidate is { } supplied ? supplied.GetProperty("validations").Deserialize<GitValidationResult[]>(Json)! : Change == "validation" ? [] :
                    [new("node --test audio.test.js", true, 0, targetSize == 0 ? "1 passed: ready-event contract" : new string('v', 4000))]
            };
            if (r.DiffRead is not { } read) return r.IncludePatch ? reference with { DiffSummary = patch } : reference;
            Assert.Equal(reference.PatchDigest, read.PatchDigest);
            Assert.Equal(reference.CandidateCommitSha, read.CandidateCommitSha);
            Assert.Equal(reference.TargetCommitSha, read.TargetCommitSha);
            TransportReads++;
            var text = patch.Substring(read.Offset, Math.Min(12000, patch.Length - read.Offset));
            if (Change == "corrupt-page") text = "!" + text[1..];
            var end = read.Offset + text.Length;
            return reference with { DiffPage = new(read.PatchDigest, read.Offset, patch.Length, text, end < patch.Length ? end : null) };
        }

        private object Answer(JsonElement prompt)
        {
            if (prompt.TryGetProperty("notes", out var notes))
            {
                Assert.NotEmpty(notes.EnumerateArray());
                if (Change == "verbose-notes" && SummaryCalls == 1)
                    return new { evidence = new string('v', 1501) };
                return new { evidence = "Condensed section observations." };
            }
            if (prompt.TryGetProperty("page", out var page))
            {
                var text = page.GetProperty("text").GetString()!;
                if (Change is "shared-capture-finding" or "repeated-observation" && prompt.TryGetProperty("captureEvidence", out var capture) &&
                    capture.ValueKind == JsonValueKind.Object && text.Contains("\"passed\":false"))
                    return new { summary = "The recorded scenario failed.", observations = Array.Empty<string>(),
                        questions = Array.Empty<string>(), blockingFindings = new[] { new { path = Change == "repeated-observation" ? "docs/observation-life-loss.md" : "docs/scenario-records/4.md",
                            problem = "Chromium reported a failing scenario", evidence = "passed is false", correction = "Fix the failing scenario." } } };
                if (Change == "consumer-finding" && text.Contains("export function onReady"))
                {
                    var finding = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,
                        "Fixtures", "technical-review-consumer-finding.json")));
                    return new { summary = "Consumer returns the state reported by the emitter.", blockingFindings = new[] { finding },
                        observations = Array.Empty<string>(), questions = Array.Empty<string>() };
                }
                var faulty = text.Contains("emit('ready'") && !text.Contains("!== 'running'");
                var summary = faulty ? "Ready may be emitted while suspended" : text.Contains("announceAudio") ? "audio.js guards emission on running state." : "Source section checked.";
                if (Change == "verbose-notes") summary += new string('v', 11500);
                return new { summary,
                    blockingFindings = faulty ? new[] { new { path = "audio.js", problem = "Ready while suspended",
                        evidence = "emit('ready') has no running-state guard", correction = "Check ctx.state before emitting" } } : [],
                    observations = Array.Empty<string>(), questions = Array.Empty<string>() };
            }
            if (Change == "verbose-notes")
            {
                var pages = prompt.GetProperty("pages");
                Assert.Equal(new string('v', 1501), pages[0].GetProperty("evidence").GetString());
                Assert.Equal(12, pages.EnumerateArray().SelectMany(p => p.GetProperty("evidenceOffsets").EnumerateArray())
                    .Select(o => o.GetInt32()).Distinct().Count());
            }
            var findings = prompt.GetProperty("findings").EnumerateArray().ToArray();
            var receipt = prompt.GetProperty("reference").GetProperty("implementationEvidence").GetArrayLength() > 0;
            if (Change == "consumer-finding")
            {
                var pages = prompt.GetProperty("pages").EnumerateArray().ToArray();
                Assert.Contains(pages, p => p.GetProperty("summary").GetString()!.Contains("guards emission"));
                Assert.Equal("consumer.js", Assert.Single(findings).GetProperty("finding").GetProperty("path").GetString());
                var evidenceOffsets = pages.Select(p => p.GetProperty("offset").GetInt32()).ToArray();
                return new { summary = "The guard is present at the emitter.", additionalFindings = Array.Empty<object>(),
                    resolutions = new[] { new { disposition = "resolved", reason = "The emitter owns the guard. The consumer receives the resulting event.", evidenceOffsets } },
                    criteria = new[] { new { satisfied = true, evidence = "The emitter enforces running state before sending to the consumer.", evidenceOffsets } } };
            }
            var stillFaulty = findings.Any(f => f.GetProperty("evidenceOffsets").GetArrayLength() > 0);
            var first = prompt.GetProperty("pages")[0];
            var offset = first.TryGetProperty("offset", out var sectionOffset) ? sectionOffset.GetInt32() : first.GetProperty("evidenceOffsets")[0].GetInt32();
            return new { summary = "Candidate reviewed.", additionalFindings = Array.Empty<object>(),
                resolutions = findings.Select(f => new { disposition = stillFaulty ? "unresolved" : "resolved", reason = stillFaulty ? "The cited code emits the event while suspended." : "The current audio.js guard checks running before emitting.",
                    evidenceOffsets = stillFaulty ? f.GetProperty("evidenceOffsets").EnumerateArray().Select(o => o.GetInt32()).ToArray() : [offset] }),
                criteria = new[] { new { satisfied = receipt && !stillFaulty,
                    blockingFindingNumbers = stillFaulty && receipt ? new[] { 1 } : Array.Empty<int>(),
                    evidence = !receipt ? "Missing candidate validation" : Change == "root-site" ? "The submitted module paints the canvas and Chromium measured a green pixel at the root." : "Checked the event guard and current validation receipt.",
                    evidenceOffsets = new[] { offset } } } };
        }

        public async Task<WorkExecutionOutcomeV1> RunAsync()
        {
            FileCalls = SummaryCalls = Decisions = TransportReads = PromptCharacters = Peak = referenceReads = 0;
            var host = new AgentTestHost(new SpecialistAgent(), runtime);
            var configured = await host.ExecuteCapabilityAsync(AgentConfigurationCapabilities.Update,
                new { settings = new { llmProviderId = Guid.NewGuid(), llmModel = "review-test" } });
            Assert.True(configured.Succeeded, configured.Error);
            var delivery = Change == "planning" ? assignment with { PlanningRevision = 2,
                Input = JsonSerializer.SerializeToElement(assignment.Input.Deserialize<WorkExecutionInputV1>(Json)! with { PlanningRevision = 2 }, Json) } : assignment;
            if (Change is "changed-task-branch" or "other-conflict")
                delivery = delivery with { PriorOutcomes = [new(Guid.NewGuid(), Guid.NewGuid(),
                    WorkExecutionDispositions.Completed, "code-published", "Published the verified task.",
                    JsonSerializer.SerializeToElement(new { CommitSha = Source }), [new("commit", "Published source", Source)], [])] };
            var work = await host.ExecuteCapabilityAsync(WorkManagementCapabilityNames.ExecutionRun, delivery);
            Assert.True(work.Succeeded, work.Error);
            return work.Value!.Value.Deserialize<WorkExecutionOutcomeV1>(Json)!;
        }
    }
}
