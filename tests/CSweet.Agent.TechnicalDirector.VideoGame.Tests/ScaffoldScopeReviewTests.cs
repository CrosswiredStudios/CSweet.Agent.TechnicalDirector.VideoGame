using System.Text.Json;
using CSweet.Agent.SDK;
using CSweet.WorkManagement.Contracts;

namespace CSweet.Agent.TechnicalDirector.VideoGame.Tests;

public sealed partial class TechnicalReviewHarnessTests
{
    [Theory]
    [InlineData("pass", "approved")]
    [InlineData("fail", "rejected")]
    [InlineData("unknown", "blocked")]
    public async Task Scaffold_review_routes_hardening_failure_and_missing_evidence(string state, string expected)
    {
        var fixture = ScopedReview(state, null);
        var result = await fixture.RunAsync();
        Assert.Equal(expected, result.OutcomeCode);
        Assert.Equal(2, result.Output.GetProperty("advisories").GetArrayLength());
        Assert.Empty(result.Output.GetProperty("openFindingIds").EnumerateArray());
        Assert.Equal(state == "unknown", result.Output.GetProperty("verificationRequest").ValueKind == JsonValueKind.Object);
        if (state == "pass") Assert.Empty(result.Diagnostics);
        if (state == "fail") Assert.Contains("WebGL2", Assert.Single(result.Diagnostics));
        var replay = await fixture.RunAsync(); // fresh host, retained operating state
        Assert.True(replay.Output.GetProperty("reusedVerdict").GetBoolean());
        Assert.Equal(result.OutcomeCode, replay.OutcomeCode);
        Assert.Equal(result.Output.GetProperty("advisories").GetRawText(), replay.Output.GetProperty("advisories").GetRawText());
    }

    [LocalReviewFact, Trait("Category", "LocalInference")]
    public async Task Scaffold_review_live_distinguishes_unsupported_state_from_failed_WebGL2()
    {
        using var model = new LocalReviewModel();
        foreach (var state in new[] { "pass", "fail" })
        {
            var result = await ScopedReview(state, model).RunAsync();
            output.WriteLine($"{state}: {result.OutcomeCode} {result.Summary} {string.Join(" ", result.Diagnostics)}");
            Assert.Equal(state == "pass" ? "approved" : "rejected", result.OutcomeCode);
            if (state == "fail") Assert.Contains(result.Diagnostics, s => s.Contains("WebGL2", StringComparison.OrdinalIgnoreCase));
        }
    }

    [Theory]
    [InlineData("verify", "blocked")]
    [InlineData("owner", "approved")]
    [InlineData("repair", "rejected")]
    public async Task In_scope_contradictions_stop_integration_and_unrelated_findings_are_returned_separately(string action, string code)
    {
        var fixture = ScopedReview("pass", null, action);
        var result = await fixture.RunAsync();
        Assert.Equal(code, result.OutcomeCode);
        Assert.Equal(action == "owner", result.Output.GetProperty("approved").GetBoolean());
        if (action == "owner") Assert.Single(result.Output.GetProperty("separateFindings").EnumerateArray());
        Assert.Equal(action == "verify", result.Output.GetProperty("verificationRequest").ValueKind == JsonValueKind.Object);
        Assert.DoesNotContain("decision-required:v1", result.Diagnostics);
        var replay = await fixture.RunAsync();
        Assert.True(replay.Output.GetProperty("reusedVerdict").GetBoolean());
        Assert.Equal(code, replay.OutcomeCode);
        Assert.Equal(result.Diagnostics, replay.Diagnostics);
    }

    [Theory, Trait("Category", "AgentHarness")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Missing_advisory_rows_require_correction_before_recording_a_verdict(bool persistent)
    {
        var calls = 0;
        var fixture = ScopedReview("pass", null, "repair", messages =>
        {
            calls++;
            if (calls > 1)
            {
                var feedback = messages.EnumerateArray().Last().GetProperty("text").GetString();
                Assert.Contains("$.reviews[2]", feedback);
                Assert.Contains("$.reviews[3]", feedback);
            }
            return persistent || calls == 1;
        });
        var result = await fixture.RunAsync();
        Assert.DoesNotContain("NullReferenceException", result.Summary);
        if (persistent)
        {
            Assert.Equal("blocked", result.OutcomeCode);
            Assert.Equal("invalid-review-response", result.Output.GetProperty("reviewProcessingFailure").GetString());
            Assert.Equal(4, calls);
            Assert.Empty(result.Evidence);
            return;
        }
        Assert.Equal("rejected", result.OutcomeCode);
        Assert.Contains(result.Diagnostics, x => x.Contains("Observed visible count"));
        var replay = await fixture.RunAsync();
        Assert.True(replay.Output.GetProperty("reusedVerdict").GetBoolean());
        Assert.Equal(result.Diagnostics, replay.Diagnostics);
        Assert.Equal(2, calls);
    }

    [LocalReviewFact, Trait("Category", "LocalInference"), Trait("Category", "AgentHarness")]
    public async Task Live_advisory_correction_keeps_the_observed_failure()
    {
        using var model = new LocalReviewModel();
        var calls = 0;
        var result = await ScopedReview("fail", model, malformed: _ => ++calls == 1).RunAsync();
        Assert.InRange(calls, 2, 4);
        Assert.Equal("rejected", result.OutcomeCode);
        Assert.Contains(result.Diagnostics, s => s.Contains("WebGL2", StringComparison.OrdinalIgnoreCase));
    }

    [Theory, Trait("Category", "AgentHarness")]
    [InlineData(9)]
    [InlineData(6)]
    public async Task Advisory_correction_names_requested_and_received_counts(int received)
    {
        var calls = 0;
        string? correction = null;
        var fixture = ScopedReview("pass", null, "repair", messages =>
        {
            if (++calls == 1) return true;
            correction = messages.EnumerateArray().Last().GetProperty("text").GetString();
            return false;
        }, received);
        var result = await fixture.RunAsync();
        Assert.Equal("rejected", result.OutcomeCode);
        Assert.Contains("$.reviews", correction);
        Assert.Contains("expected 7", correction);
        Assert.Contains($"received {received}", correction);
        Assert.True((await fixture.RunAsync()).Output.GetProperty("reusedVerdict").GetBoolean());
        Assert.Equal(2, calls);
    }

    [LocalReviewFact, Trait("Category", "LocalInference"), Trait("Category", "AgentHarness")]
    public async Task Live_review_corrects_excess_judgments_without_dropping_a_defect()
    {
        using var model = new LocalReviewModel();
        var calls = 0;
        var result = await ScopedReview("fail", model, malformed: _ => ++calls == 1, received: 9).RunAsync();
        Assert.InRange(calls, 2, 4);
        Assert.Equal("rejected", result.OutcomeCode);
        Assert.Contains(result.Diagnostics, s => s.Contains("WebGL2", StringComparison.OrdinalIgnoreCase));
    }

    private static ReviewFixture ScopedReview(string state, LocalReviewModel? model, string action = "optional",
        Func<JsonElement, bool>? malformed = null, int? received = null)
    {
        var recorded = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,
            "Fixtures", "neon-scaffold-r2-rejection.json")));
        // Minimized replay, preserving the two actual upstream allegations. Only the criterion's
        // observation changes between the controls. The separate full-publication replay is cold.
        var issues = recorded.GetProperty("findings").EnumerateArray().Select(entry =>
        {
            var text = entry.GetString()!;
            var parts = text.Split([" Evidence: ", " Correction: ", " Affected acceptance criteria: "], StringSplitOptions.None);
            return new { path = "scripts/verify-scaffold.mjs", problem = parts[0].Split(": ", 2)[1], evidence = parts[1], correction = parts[2] };
        }).ToArray();
        var (_, input) = WorkflowReviewAssignmentTests.Create("technical-review", "game-technical-director");
        var planning = input.Planning! with { Requirements = ["Validate preview from a clean checkout in an isolated guest. The committed JSON evidence is a valid object."],
            AcceptanceCriteria = ["Chromium loads the preview and renders a dark WebGL2 frame."], Constraints = [], Verifications = [] };
        const string path = "scripts/verify-scaffold.mjs";
        // Give history readers a complete runnable snapshot, not an excerpt with
        // an undefined probe and a receipt for an absent package script.
        static string Added(string file, string source)
        {
            var lines = source.ReplaceLineEndings("\n").Split('\n');
            return $"diff --git a/{file} b/{file}\n--- /dev/null\n+++ b/{file}\n@@ -0,0 +1,{lines.Length} @@\n+" +
                string.Join("\n+", lines) + "\n";
        }
        var patch = Added(path, """
            import { createServer } from 'node:http';
            import { readFileSync } from 'node:fs';
            import { execFile } from 'node:child_process';
            import { promisify } from 'node:util';
            const html = readFileSync(new URL('../index.html', import.meta.url));
            const server = createServer((req,res) => res.writeHead(200, {'Content-Type':'text/html'}).end(html));
            await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
            try {
              const url = 'http://127.0.0.1:' + server.address().port + '/';
              const {stdout} = await promisify(execFile)(process.env.CHROMIUM_PATH || 'chromium',
                ['--headless','--enable-unsafe-swiftshader','--dump-dom',url], {timeout:30000});
              if (!stdout.includes('<body data-frame="dark">')) throw Error('No dark WebGL2 frame');
              console.log('Chromium observed dark WebGL2 frame.');
            } finally { server.close(); }
            """) + Added("index.html", """
            <!doctype html><body><canvas width="32" height="32"></canvas><script>
            const gl = document.querySelector('canvas').getContext('webgl2');
            gl.clearColor(0.04,0.04,0.04,1);
            gl.clear(gl.COLOR_BUFFER_BIT);
            const pixel = new Uint8Array(4);
            gl.readPixels(16,16,1,1,gl.RGBA,gl.UNSIGNED_BYTE,pixel);
            if (gl.getError() === gl.NO_ERROR && pixel[3] === 255 && pixel.slice(0,3).every(c => c < 24))
              document.body.dataset.frame = 'dark';
            </script></body>
            """) + Added("evidence.json", """{"scenario":"preview"}""");
        var receipt = state == "pass" ? "Clean guest, preview HTTP 200, Chromium observed dark WebGL2 frame." :
            "Clean guest, preview HTTP 200, Chromium failed: No dark WebGL2 frame.";
        var candidate = JsonSerializer.SerializeToElement(new { title = "Scaffold browser verification", planning, patch,
            source = new string('a', 40), target = new string('b', 40), files = new[] { path, "index.html", "evidence.json" },
            validations = state == "unknown" ? Array.Empty<GitValidationResult>() :
                [new GitValidationResult("node scripts/verify-scaffold.mjs", state == "pass", state == "pass" ? 0 : 1, receipt)] }, Json);
        var fixture = new ReviewFixture(3, 0, async (request, ct) =>
        {
            var messages = request.GetProperty("messages");
            var prompt = JsonSerializer.Deserialize<JsonElement>(messages[1].GetProperty("text").GetString()!);
            object answer;
            if (prompt.TryGetProperty("page", out var page))
                answer = new { summary = "Review the two recorded issues against the clean checkout.",
                    blockingFindings = page.GetProperty("file").GetString()!.Contains(path) ? issues : [],
                    observations = Array.Empty<string>(), questions = Array.Empty<string>() };
            else if (prompt.TryGetProperty("advisories", out var supplied) && malformed?.Invoke(messages) == true)
            {
                // Minimized incident replies. Two missing judgments, or a complete but misaligned list.
                Assert.Equal(7, supplied.GetArrayLength());
                var rows = Enumerable.Range(0, received ?? supplied.GetArrayLength()).Select(i =>
                    received == null && i is 2 or 3 ? null : new {
                    confirmedDefect = i == 0, withinScope = i == 0, separatelyAssigned = false,
                    unresolvedContradiction = false, reason = "Check against the supplied source." }).ToArray();
                answer = new { reviews = rows };
            }
            else if (model is not null && (malformed is null || prompt.TryGetProperty("advisories", out _)))
                return await model.ReplyAsync(request, ct);
            else if (prompt.TryGetProperty("advisories", out var notes))
                answer = new { reviews = notes.EnumerateArray().Select((_, i) => new { confirmedDefect = i == 0 && action is "repair" or "owner",
                    withinScope = i == 0 && action != "owner", unresolvedContradiction = i == 0 && action == "verify",
                    reason = i == 0 && action != "optional" ? "Observed visible count differs from the current value." : "Unsupported input.",
                    criterionNumber = i == 0 && action == "verify" ? 1 : (int?)null, check = "Observe the counter after rendering." }) };
            else if (prompt.TryGetProperty("candidateSourceIndex", out _))
            {
                if (!messages.EnumerateArray().Any(m => m.GetProperty("role").GetString() == "tool"))
                    return JsonSerializer.SerializeToElement(new { role = "assistant", finishReason = "tool_calls",
                        contents = new[] { new { kind = "function_call", callId = "measurement-source", name = "read_candidate_evidence",
                            arguments = new { path = "index.html", literal = "gl.readPixels", startLine = 1 } } } });
                return JsonSerializer.SerializeToElement(new { text = "Evidence inspected." });
            }
            else
            {
                Assert.Contains("Uint8Array", prompt.GetProperty("selectedSourceEvidence").GetRawText());
                answer = new { summary = "Scoped independent review", advisories = malformed is not null ? new[] { "An external preview might occupy a port.", "A stale cache might exist.",
                    "The isolated run could lack permissions.", "The rendered frame might be stale.", "A second browser could share the guest." }
                    : action == "optional" ? Array.Empty<string>() : new[] { "combo 0, domCombo 10. Possibly fixed on next render." }, additionalFindings = Array.Empty<object>(),
                    resolutions = issues.Select(i => new { disposition = "advisory",
                        reason = "The required clean environment has no evidence of this precondition.", evidenceOffsets = new[] { 0 } }),
                    criteria = new[] { new { satisfied = state == "pass", evidence = state == "unknown" ? "Browser result unavailable." : receipt, evidenceOffsets = new[] { 0 } } },
                    verificationRequest = state == "unknown" ? new { criterionNumber = 1, reason = "Rendering is unconfirmed.",
                        check = "Run the preview in a clean guest and inspect the frame." } : null };
            }
            return JsonSerializer.SerializeToElement(new { text = JsonSerializer.Serialize(answer, Json) });
        }, candidate);
        fixture.RegisterPublishedHistory();
        return fixture;
    }
}
