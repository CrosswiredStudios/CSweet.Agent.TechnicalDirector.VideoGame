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
    [InlineData("owner", "blocked")]
    [InlineData("repair", "rejected")]
    public async Task Contradictory_advisories_cannot_authorize_integration(string action, string code)
    {
        var fixture = ScopedReview("pass", null, action);
        var result = await fixture.RunAsync();
        Assert.Equal(code, result.OutcomeCode);
        Assert.False(result.Output.GetProperty("approved").GetBoolean());
        Assert.Equal(action == "verify", result.Output.GetProperty("verificationRequest").ValueKind == JsonValueKind.Object);
        Assert.Equal(action == "owner", result.Diagnostics.Contains("decision-required:v1"));
        var replay = await fixture.RunAsync();
        Assert.True(replay.Output.GetProperty("reusedVerdict").GetBoolean());
        Assert.Equal(code, replay.OutcomeCode);
        Assert.Equal(result.Diagnostics, replay.Diagnostics);
    }

    private static ReviewFixture ScopedReview(string state, LocalReviewModel? model, string action = "optional")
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
        const string patch = "diff --git a/scripts/verify-scaffold.mjs b/scripts/verify-scaffold.mjs\n--- /dev/null\n+++ b/scripts/verify-scaffold.mjs\n@@ -0,0 +1,3 @@\n+// verify the preview launched by the runner\n+const result = await chromiumProbe(previewUrl);\n+if (!result.darkWebGL2Frame) throw Error('No dark WebGL2 frame');\n" +
            "diff --git a/src/main.ts b/src/main.ts\n--- /dev/null\n+++ b/src/main.ts\n@@ -0,0 +1,3 @@\n+function sampleCentrePixel(gl: WebGL2RenderingContext) {\n+  const pixel = new Uint8Array(4); gl.readPixels(0, 0, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, pixel); return Array.from(pixel);\n+}\n";
        var receipt = state == "pass" ? "Clean guest, preview HTTP 200, Chromium observed dark WebGL2 frame." :
            "Clean guest, preview HTTP 200, Chromium failed: No dark WebGL2 frame.";
        var candidate = JsonSerializer.SerializeToElement(new { title = "Scaffold browser verification", planning, patch,
            source = new string('a', 40), target = new string('b', 40), files = new[] { path, "src/main.ts" },
            validations = state == "unknown" ? Array.Empty<GitValidationResult>() :
                [new GitValidationResult("npm run verify:scaffold", state == "pass", state == "pass" ? 0 : 1, receipt)] }, Json);
        return new ReviewFixture(2, 0, async (request, ct) =>
        {
            var messages = request.GetProperty("messages");
            var prompt = JsonSerializer.Deserialize<JsonElement>(messages[1].GetProperty("text").GetString()!);
            object answer;
            if (prompt.TryGetProperty("page", out var page))
                answer = new { summary = "Review the two recorded issues against the clean checkout.",
                    blockingFindings = page.GetProperty("file").GetString()!.Contains(path) ? issues : [],
                    observations = Array.Empty<string>(), questions = Array.Empty<string>() };
            else if (model is not null) return await model.ReplyAsync(request, ct);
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
                            arguments = new { path = "src/main.ts", literal = "gl.readPixels", startLine = 1 } } } });
                return JsonSerializer.SerializeToElement(new { text = "Evidence inspected." });
            }
            else
            {
                Assert.Contains("Uint8Array", prompt.GetProperty("selectedSourceEvidence").GetRawText());
                answer = new { summary = "Scoped independent review", advisories = action == "optional" ? Array.Empty<string>() : new[] { "combo 0, domCombo 10. Possibly fixed on next render." }, additionalFindings = Array.Empty<object>(),
                    resolutions = issues.Select(i => new { disposition = "advisory",
                        reason = "The required clean environment has no evidence of this precondition.", evidenceOffsets = new[] { 0 } }),
                    criteria = new[] { new { satisfied = state == "pass", evidence = state == "unknown" ? "Browser result unavailable." : receipt, evidenceOffsets = new[] { 0 } } },
                    verificationRequest = state == "unknown" ? new { criterionNumber = 1, reason = "Rendering is unconfirmed.",
                        check = "Run the preview in a clean guest and inspect the frame." } : null };
            }
            return JsonSerializer.SerializeToElement(new { text = JsonSerializer.Serialize(answer, Json) });
        }, candidate);
    }
}
