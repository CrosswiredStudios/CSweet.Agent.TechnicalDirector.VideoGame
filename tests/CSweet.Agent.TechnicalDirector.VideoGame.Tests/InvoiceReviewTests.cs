using System.Text.Json;
using CSweet.Agent.SDK;
using CSweet.WorkManagement.Contracts;

namespace CSweet.Agent.TechnicalDirector.VideoGame.Tests;

public sealed partial class TechnicalReviewHarnessTests
{
    private sealed class InvoiceHandoffAttribute : LocalReviewFactAttribute
    {
        public InvoiceHandoffAttribute()
        {
            if (!File.Exists(Environment.GetEnvironmentVariable("CSWEET_INVOICE_HANDOFF"))) Skip = "Run Adrian’s invoice publication first.";
        }
    }

    [InvoiceHandoff, Trait("Category","LocalInference")]
    public async Task Live_review_of_published_invoice()
    {
        var candidate = JsonSerializer.Deserialize<JsonElement>(await File.ReadAllTextAsync(Environment.GetEnvironmentVariable("CSWEET_INVOICE_HANDOFF")!));
        using var model = new LocalReviewModel();
        var fixture = new ReviewFixture(2, 0, model.ReplyAsync, candidate);
        var verdict = await fixture.RunAsync();
        output.WriteLine(JsonSerializer.Serialize(new { verdict.OutcomeCode, verdict.Summary, verdict.Diagnostics, model.Calls, fixture.FileCalls, fixture.Decisions,
            source = candidate.GetProperty("source"), target = candidate.GetProperty("target") }));
        Assert.Contains(verdict.OutcomeCode,new[]{"approved","rejected"});
        Assert.Equal(candidate.GetProperty("source").GetString(), verdict.Output.GetProperty("sourceCommitSha").GetString());
        Assert.Equal(candidate.GetProperty("target").GetString(), verdict.Output.GetProperty("targetCommitSha").GetString());
        Assert.True(fixture.FileCalls > 0 && fixture.Decisions > 0 && model.Calls >= fixture.FileCalls + fixture.Decisions);
    }

    [Fact]
    public async Task Final_decision_receives_candidate_side_lines_for_a_disputed_finding()
    {
        const string patch = "diff --git a/records.js b/records.js\n--- a/records.js\n+++ b/records.js\n@@ -16,2 +16,6 @@\n-  return all.length;\n+  return all.slice(start).length;\n }\n+\n+export function total(records) {\n+  return records.length;\n+}\n";
        var (_, input) = WorkflowReviewAssignmentTests.Create("technical-review","game-technical-director");
        var candidate = JsonSerializer.SerializeToElement(new { title="Count new records", patch, source=new string('c',40),target=new string('a',40),
            files=new[]{"records.js"},planning=input.Planning! with {Requirements=["Count new records."],AcceptanceCriteria=["Count records from start."]},validations=Array.Empty<GitValidationResult>() }, Json);
        bool checkedSource = false;
        var fixture = new ReviewFixture(2,0,(r,token) => {
            var data = JsonSerializer.Deserialize<JsonElement>(r.GetProperty("messages")[1].GetProperty("text").GetString()!);
            object reply;
            if (data.TryGetProperty("page",out _)) reply = new {summary="Review count.",blockingFindings=new[]{new {path="records.js",problem="Counts earlier records.",evidence="return all.length;",correction="Slice from start."}},observations=Array.Empty<string>(),questions=Array.Empty<string>()};
            else {
                var lines=Assert.Single(data.GetProperty("candidateSourceExcerpts").EnumerateArray()).GetProperty("lines");
                Assert.Equal(16,lines[0].GetProperty("number").GetInt32());
                Assert.Equal("  return all.slice(start).length;",lines[0].GetProperty("text").GetString());
                Assert.Contains(lines.EnumerateArray(), l => l.GetProperty("number").GetInt32() == 20 &&
                    l.GetProperty("text").GetString() == "  return records.length;");
                Assert.DoesNotContain("return all.length;",lines.GetRawText());
                checkedSource=true;
                reply=new {summary="Current code slices from start.",additionalFindings=Array.Empty<object>(),resolutions=new[]{new {disposition="resolved",reason="Current line 16 slices from start.",evidenceOffsets=new[]{0}}},
                    criteria=new[]{new{satisfied=true,evidence="The source slices at start.",evidenceOffsets=new[]{0},blockingFindingNumbers=Array.Empty<int>()}}};
            }
            return Task.FromResult(JsonSerializer.SerializeToElement(new {role="assistant",text=JsonSerializer.Serialize(reply)}));
        },candidate);
        Assert.Equal("approved",(await fixture.RunAsync()).OutcomeCode);
        Assert.True(checkedSource);
    }
}
