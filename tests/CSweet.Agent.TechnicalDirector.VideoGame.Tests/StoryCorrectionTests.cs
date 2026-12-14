using System.Text.Json;
using CSweet.Agent.SDK.VideoGame.Contracts;
using Microsoft.Extensions.AI;

namespace CSweet.Agent.TechnicalDirector.VideoGame.Tests;

public sealed partial class ProgressivePlanningTests
{
    [Fact]
    public async Task Targeted_return_requires_one_group_per_ticket_and_preserves_combined_verification()
    {
        var story = Scope().Plan.DeliveryItems[1] with { AcceptanceCriteria = ["Verify both sections in the recorded decision."] };
        var record = new SpecialistAgent.StoryTaskDraft("Record licenses", "Publish the license list",
            VideoGameWorkItemTypeKeys.Task, VideoGameRoleKeys.Engineer, [], [], [], ["Record covers the inputs."], "none", [], [], []);
        var verify = record with { Title = "Publish decision", Description = "Verify the earlier section.",
            StoryCriterionIndexes = [0], AdditionalCriteria = [], EarlierTaskIndexes = [0] };
        int calls = 0;
        var result = await SpecialistAgent.ReviewSegmentationAsync((messages, type, _) => {
            string answer;
            if (type == typeof(SpecialistAgent.OutcomeRouting))
            {
                Assert.Contains(messages, m => m.Text!.Contains("Assign authorship of each section once"));
                answer = """{"routes":[{"consumer":1,"inputs":[0]}],"checkOwners":[1]}""";
            }
            else if (++calls == 1) answer = """{"groups":[[]]}""";
            else
            {
                Assert.Contains(messages, m => m.Text!.Contains("Return exactly 1 groups"));
                answer = """{"groups":[[{"title":"Publish decision","test":"Read back the accumulated revision.","browserVerification":"none","observeInteraction":false}]]}""";
            }
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, answer)) { FinishReason = ChatFinishReason.Stop });
        }, [], new([record, verify]), value => SpecialistAgent.BindStoryTasks(value, story, []), default,
            new Dictionary<int,string> { [1] = "Verify the earlier license list without rewriting it." });
        Assert.Equal(2, calls);
        Assert.Equal(result.Items[0].ProposalKey, Assert.Single(result.Items[1].DependencyProposalKeys));
        Assert.Contains(story.AcceptanceCriteria[0], result.Items[1].AcceptanceCriteria);
        Assert.Empty(result.Items[0].DependencyProposalKeys);
    }

    [Fact]
    public async Task Unsplit_story_rejects_a_cycle_then_orders_a_later_missing_input()
    {
        var story = Scope().Plan.DeliveryItems[1] with { AcceptanceCriteria = ["View the recorded results"] };
        var readout = new SpecialistAgent.StoryTaskDraft("Show the result", "Consume the shared report",
            VideoGameWorkItemTypeKeys.Task, VideoGameRoleKeys.Engineer, [], [], [0], [], "none", [], [], []);
        var report = readout with { Title = "Generate the shared report", Description = "Write measurements",
            StoryCriterionIndexes = [], AdditionalCriteria = ["Report contains measurements"] };
        int calls = 0;
        var result = await SpecialistAgent.ReviewSegmentationAsync((_, type, _) => {
            var answer = type == typeof(SpecialistAgent.OutcomeInventory) ? """{"groups":[[],[]]}""" :
                ++calls == 1 ? """{"routes":[{"consumer":0,"inputs":[1]},{"consumer":1,"inputs":[0]}],"checkOwners":[]}""" :
                """{"routes":[{"consumer":0,"inputs":[1]}],"checkOwners":[]}""";
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, answer)) { FinishReason = ChatFinishReason.Stop });
        }, [], new([readout,report]), value => SpecialistAgent.BindStoryTasks(value, story, []), default);
        Assert.Equal(2, calls);
        Assert.Equal(report.Title, result.Items[0].Title);
        Assert.Equal(readout.Title, result.Items[1].Title);
        Assert.Equal(result.Items[0].ProposalKey, Assert.Single(result.Items[1].DependencyProposalKeys));
    }

    [Fact]
    public async Task Recorded_revision_keeps_the_later_prerequisite_and_the_existing_downstream_consumer()
    {
        var story = Scope().Plan.DeliveryItems[1] with { AcceptanceCriteria = ["Publish the combined result"] };
        var tasks = Enumerable.Range(0, 24).Select(i => new SpecialistAgent.StoryTaskDraft(
            $"Ticket {i}", $"Deliver output {i}", VideoGameWorkItemTypeKeys.Task, VideoGameRoleKeys.Engineer,
            [], [], i == 23 ? [0] : [], [$"Output {i} exists"], "none", [],
            i == 21 ? [0, 1, 3, 4, 5, 8, 9, 11, 12, 13, 14, 17, 20] : i == 23 ? [21] : [], [])).ToArray();
        var correction = new SpecialistAgent.OutcomePart("Ticket 21", "Consume the output of ticket 22", "none", false)
            { ReplacedAdditionalCriterionIndexes = [0] };
        var edits = new SpecialistAgent.OutcomeInventory([[correction]]);
        var routing = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "returned-ticket-later-input.json"));
        var result = await SpecialistAgent.ReviewSegmentationAsync((_, type, _) => {
            var json = type == typeof(SpecialistAgent.OutcomeInventory) ? JsonSerializer.Serialize(edits, Web) : routing;
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, json)) { FinishReason = ChatFinishReason.Stop });
        }, [], new(tasks), value => SpecialistAgent.BindStoryTasks(value, story, []), default,
            new Dictionary<int,string> { [21] = "Declare ticket 22 as a prerequisite." });

        var order = result.Items.Select(i => i.Title).ToList();
        Assert.Equal(new[] { "Ticket 22", "Ticket 21", "Ticket 23" }, order.TakeLast(3));
        var byTitle = result.Items.ToDictionary(i => i.Title);
        Assert.Contains(byTitle["Ticket 22"].ProposalKey, byTitle["Ticket 21"].DependencyProposalKeys);
        Assert.Contains(byTitle["Ticket 21"].ProposalKey, byTitle["Ticket 23"].DependencyProposalKeys);
    }

    [Fact]
    public async Task First_review_that_restates_four_focused_tickets_checks_inputs_and_preserves_existing_edges()
    {
        using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,
            "Fixtures", "first-submission-restated-tickets.json")));
        var draft = fixture.RootElement.GetProperty("draft").Deserialize<SpecialistAgent.StoryTaskDrafts>(Web)!;
        var story = Scope().Plan.DeliveryItems[1] with { AcceptanceCriteria = ["Shell opens", "One tone plays",
            "Default and reduced flash are observable", "Note records all observations"] };
        var original = SpecialistAgent.BindStoryTasks(draft, story, [], technicalConstraints: ["Use framework-free Canvas 2D and Web Audio."]);
        int reviews = 0;
        var result = await SpecialistAgent.ReviewSegmentationAsync((_, type, _) => {
            if (type == typeof(SpecialistAgent.OutcomeRouting))
                return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, """{"routes":[],"checkOwners":[]}""")) { FinishReason = ChatFinishReason.Stop });
            Assert.Equal(typeof(SpecialistAgent.OutcomeInventory), type);
            reviews++;
            var review = fixture.RootElement.GetProperty("review").GetRawText();
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, review)) { FinishReason = ChatFinishReason.Stop });
        }, [], draft, _ => original, default);
        Assert.Equal(1, reviews);
        Assert.Same(original, result);
    }

    [Fact]
    public async Task Prism_Breaker_recorded_routing_merges_existing_and_moved_checks_on_each_final_owner()
    {
        string[] criteria = ["Shell builds", "Lockfile committed", "Verify dependencies", "Check media",
            "Record browser floor", "Clean restore and version verification", "Check media and record browser floor"];
        var story = Scope().Plan.DeliveryItems[1] with { AcceptanceCriteria = criteria };
        var shell = new SpecialistAgent.StoryTaskDraft("Bootstrap", "Build the shell", VideoGameWorkItemTypeKeys.Task,
            VideoGameRoleKeys.Engineer, [], [], [0, 1, 5], [], "none", [], [], []);
        var verify = shell with { Title = "Dependencies", StoryCriterionIndexes = [2, 5], EarlierTaskIndexes = [0] };
        var media = verify with { Title = "Media", StoryCriterionIndexes = [3, 6], AdditionalCriteria = ["Record exit status"] };
        var browser = verify with { Title = "Browser", StoryCriterionIndexes = [4, 6], BrowserVerification = "page", InteractionCriteria = [1] };
        var draft = new SpecialistAgent.StoryTaskDrafts([shell, verify, media, browser]);
        var fixes = new Dictionary<int, string> { [0] = "Leave dependency verification to its owner.",
            [2] = "Only check media.", [3] = "Only record the browser floor." };
        var edits = new SpecialistAgent.OutcomeInventory([.. new[] { shell, media, browser }.Select(t =>
            new[] { new SpecialistAgent.OutcomePart(t.Title, t.Title + " passes", t.BrowserVerification, false) })]);
        var routing = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "prism-breaker-story-1-routing.json"));
        int routingCalls = 0;
        var result = await SpecialistAgent.ReviewSegmentationAsync((_, type, _) => {
            if (type == typeof(SpecialistAgent.OutcomeRouting)) routingCalls++;
            var json = type == typeof(SpecialistAgent.OutcomeInventory) ? JsonSerializer.Serialize(edits, Web) : routing;
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, json)) { FinishReason = ChatFinishReason.Stop });
        }, [], draft, value => SpecialistAgent.BindStoryTasks(value, story, []), default, fixes);

        Assert.Equal(1, routingCalls);
        Assert.Equal(verify.StoryCriterionIndexes.Select(i => criteria[i]), result.Items[1].AcceptanceCriteria);
        var target = result.Items[3];
        Assert.Single(target.AcceptanceCriteria, c => c == criteria[6]);
        Assert.Equal(criteria[6], target.AcceptanceCriteria[Assert.Single(target.InteractionCriteria!)]);
        Assert.Equal(new[] { result.Items[0].ProposalKey }, target.DependencyProposalKeys);
        Assert.All(criteria, criterion => Assert.Contains(result.Items, t => t.AcceptanceCriteria.Contains(criterion)));
    }
}
