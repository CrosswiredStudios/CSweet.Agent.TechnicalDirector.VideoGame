using System.Text.Json;
using CSweet.Agent.SDK;
using CSweet.WorkManagement.Contracts;

namespace CSweet.Agent.TechnicalDirector.VideoGame.Tests;

public sealed partial class TechnicalReviewHarnessTests
{
    [Fact]
    public Task Direct_site_review_keeps_the_approved_entry_point_on_replay() =>
        ReviewSiteAsync(false, null);

    [LocalReviewFact, Trait("Category", "LocalInference")]
    public async Task Live_site_review_distinguishes_optional_and_required_build_outputs()
    {
        using var model = new LocalReviewModel(usePlatformSchema: true);
        await ReviewSiteAsync(false, model);
        await ReviewSiteAsync(true, model);
    }

    private async Task ReviewSiteAsync(bool requireBundle, LocalReviewModel? model)
    {
        const string page = "<!doctype html><link rel=\"icon\" href=\"data:,\"><canvas></canvas><script type=\"module\" src=\"./main.js\"></script>";
        const string module = "const ctx = document.querySelector('canvas').getContext('2d'); ctx.fillStyle = 'green'; ctx.fillRect(0,0,10,10);";
        static string Add(string file, string line) =>
            $"diff --git a/{file} b/{file}\nnew file mode 100644\n--- /dev/null\n+++ b/{file}\n@@ -0,0 +1 @@\n+{line}\n";
        var criterion = "From a clean checkout serve the repository root directly. Chromium displays a canvas with a green first pixel." +
            (requireBundle ? " Also deliver a checked-in dist/index.html and dist/main.js identical to the root files." : "");
        var candidate = JsonSerializer.SerializeToElement(new
        {
            title = "Establish the first runnable canvas",
            files = new[] { "index.html", "main.js" },
            patch = Add("index.html", page) + Add("main.js", module),
            source = new string('a', 40), target = new string('b', 40),
            planning = WorkflowReviewAssignmentTests.Create("technical-review", "game-technical-director").Item2.Planning! with
            {
                Requirements = ["Provide a directly served web page. No install step."], AcceptanceCriteria = [criterion]
            },
            validations = new[] { new GitValidationResult("Chromium from root", true, 0,
                "Started python3 -m http.server from the clean repository root. GET / and /main.js returned 200. Visible canvas pixel (0,0) RGB 0,128,0. No console errors. Only index.html and main.js are tracked.") }
        }, Json);
        var fixture = new ReviewFixture(2, 0, model is null ? null : model.ReplyAsync, candidate) { Change = "root-site" };
        fixture.RegisterPublishedHistory();
        var first = await fixture.RunAsync();
        output.WriteLine($"{first.OutcomeCode} {first.Summary}");
        Assert.True(first.OutcomeCode == (requireBundle ? "rejected" : "approved"), first.Summary);
        Assert.True(fixture.Decisions > 0); // A reviewer may consult candidate history before deciding.
        var calls = model?.Calls;
        var replay = await fixture.RunAsync();
        Assert.Equal(first.OutcomeCode, replay.OutcomeCode);
        Assert.True(replay.Output.GetProperty("reusedVerdict").GetBoolean());
        Assert.Equal(0, fixture.FileCalls + fixture.Decisions);
        Assert.Equal(calls, model?.Calls);
    }
}
