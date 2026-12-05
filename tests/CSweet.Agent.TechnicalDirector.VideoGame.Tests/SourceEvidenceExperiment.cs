using System.Text.Json;
using System.Text.Json.Nodes;
using CSweet.Agent.SDK;
using CSweet.WorkManagement.Contracts;

namespace CSweet.Agent.TechnicalDirector.VideoGame.Tests;

public sealed partial class TechnicalReviewHarnessTests
{
    [LocalReviewFact, Trait("Category", "LocalInference")]
    public async Task Compare_source_grounding_at_the_review_decision()
    {
        using var live = new LocalReviewModel();
        foreach (var variant in new[] { "clean", "broken", "mixed" })
        for (var trial = 0; trial < 2; trial++)
        foreach (var grounded in new[] { trial % 2 == 1, trial % 2 == 0 })
        {
            var broken = variant == "broken";
            var mixed = variant == "mixed";
            var line = broken ? "  const detail = message.detail ? detail : {};" : "  const detail = message.detail ? message.detail : {};";
            var count = mixed ? "  return records.length;" : "  return records.slice(start).length;";
            string[] lines = ["export function readDetail(message) {", line, "  return detail;", "}",
                "export function countNew(records, start) {", count, "}"];
            var patch = "diff --git a/records.js b/records.js\nnew file mode 100644\n--- /dev/null\n+++ b/records.js\n@@ -0,0 +1,7 @@\n" +
                string.Concat(lines.Select(l => "+" + l + "\n"));
            var (_, original) = WorkflowReviewAssignmentTests.Create("technical-review", "game-technical-director");
            var plan = original.Planning! with { Requirements = ["Read the supplied message detail and count new records."],
                AcceptanceCriteria = ["Return the supplied detail or an empty object, and count only records from the given starting index."], Verifications = [] };
            var candidate = JsonSerializer.SerializeToElement(new { title = "Read message records", patch,
                source = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(patch)))[..40],
                target = new string('b', 40), files = new[] { "records.js" }, planning = plan, validations = Array.Empty<GitValidationResult>() }, Json);
            var fixture = new ReviewFixture(2, 0, async (request, ct) =>
            {
                var messages = request.GetProperty("messages");
                var input = JsonSerializer.Deserialize<JsonElement>(messages[1].GetProperty("text").GetString()!);
                if (input.TryGetProperty("page", out _))
                {
                    // Replay the same upstream allegation in both arms. The final reviewer must adjudicate it.
                    var findings = new List<object> { new { path = "records.js", problem = "Detail reads itself before initialization.",
                        evidence = "The line is: const detail = message.detail ? detail : {};", correction = "Read message.detail on the true branch." } };
                    if (mixed) findings.Add(new { path = "records.js", problem = "The count includes records before start.",
                        evidence = "return records.length;", correction = "Count records starting at start." });
                    return JsonSerializer.SerializeToElement(new { role = "assistant", text = JsonSerializer.Serialize(new {
                        summary = "Review the listed findings against the candidate.", blockingFindings = findings,
                        observations = Array.Empty<string>(), questions = Array.Empty<string>() }) });
                }
                if (!grounded && input.TryGetProperty("pages", out _))
                {
                    var edited = JsonNode.Parse(request.GetRawText())!;
                    var message = edited["messages"]![1]!;
                    var body = JsonNode.Parse(message["text"]!.GetValue<string>())!;
                    Assert.True(body.AsObject().Remove("candidateSourceExcerpts"));
                    message["text"] = body.ToJsonString();
                    var system = edited["messages"]![0]!;
                    system["text"] = system["text"]!.GetValue<string>().Replace(CandidateSourceEvidence.Guidance, "");
                    request = JsonSerializer.SerializeToElement(edited);
                }
                return await live.ReplyAsync(request, ct);
            }, candidate);
            var before = live.Calls;
            var decision = await fixture.RunAsync();
            Assert.True(live.Calls > before);
            var resolutions = decision.Output.GetProperty("resolutions").EnumerateArray().ToArray();
            Assert.Equal(candidate.GetProperty("source").GetString(), decision.Output.GetProperty("sourceCommitSha").GetString());
            bool detailOpen = decision.Diagnostics.Any(d => d.StartsWith("records.js: Detail reads itself before initialization.", StringComparison.Ordinal));
            bool countOpen = decision.Diagnostics.Any(d => d.StartsWith("records.js: The count includes records before start.", StringComparison.Ordinal));
            var openCount = decision.Output.GetProperty("openFindingIds").GetArrayLength();
            var correct = decision.OutcomeCode == (broken || mixed ? "rejected" : "approved")
                && detailOpen == broken && countOpen == mixed && openCount == (broken || mixed ? 1 : 0)
                && resolutions.Count(r => r.GetProperty("disposition").GetString() == "unresolved") == (broken || mixed ? 1 : 0);
            output.WriteLine(JsonSerializer.Serialize(new { variant, trial, grounded, decision.OutcomeCode, detailOpen, countOpen, openCount, correct, decision.Diagnostics, calls = live.Calls - before }));
        }
    }
}
