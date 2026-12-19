using CSweet.Agent.SDK.VideoGame.Contracts;
namespace CSweet.Agent.TechnicalDirector.VideoGame.Tests;

public class AdaptiveRoadmapTests
{
    [Fact]
    public void Neon_research_keeps_its_decision_and_requires_a_real_owner_for_the_shared_execution_check()
    {
        const string execution = "The Technical Director records the engine, language and library selection, and the desktop Chromium build uses that selected stack in a browser-playable fixed 2D arcade view.";
        var epic = SpecialistAgent.BindRoadmap(new([new("Arcade loop", "Prove the stack",
            [execution, "Input works", "The game renders", "Record constraints"], [0], [])], [], [], []),
            [new("brief", "Demonstrate a playable game")]).Plan.DeliveryItems.Single();
        // Neon Breakout, 18 December. Original four slices reduced to the classification and ownership fields.
        SpecialistAgent.StorySlices retained = new([
            new("Research", "Select the stack", ["Document the stack"], [0,3], [], false),
            new("Core loop", "Prove the loop", [], [0,1,2,3], [0], true),
            new("Polish", "Finish the loop", [], [0,1,2], [1], true),
            new("Review", "Review constraints", [], [1,2,3], [2], false)]);
        Assert.Contains(execution, SpecialistAgent.BindSlices(epic, retained)[0].AcceptanceCriteria);
        var classified = retained with { RunnableCriterionIndexes = [0,1,2] };
        var slices = SpecialistAgent.BindSlices(epic, classified);
        Assert.Equal(["Document the stack", "Record constraints"], slices[0].AcceptanceCriteria);
        Assert.Equal(["Record constraints"], slices[3].AcceptanceCriteria);
        Assert.Contains(execution, slices[1].AcceptanceCriteria);
        Assert.Throws<InvalidOperationException>(() => SpecialistAgent.BindSlices(epic, classified with { Stories = [retained.Stories[0]] }));
        Assert.Throws<InvalidOperationException>(() => SpecialistAgent.BindSlices(epic, classified with { RunnableCriterionIndexes = [5] }));
        Assert.Throws<InvalidOperationException>(() => SpecialistAgent.ValidateEvidenceOwners([slices[1]], [execution]));
        SpecialistAgent.ValidateEvidenceOwners([slices[1] with { AccountableRoleKey = VideoGameRoleKeys.Engineer, WorkItemTypeKey = VideoGameWorkItemTypeKeys.Task }], [execution]);
    }

    [Fact]
    public void Prism_first_increment_reply_cannot_cover_a_complete_approved_product_ledger()
    {
        // Actual 2026-11-15 delivered outline, minimized to one criterion per Epic.
        // Stable proposal/source bindings are normalized back to the authored index contract.
        var draft = System.Text.Json.JsonSerializer.Deserialize<SpecialistAgent.RoadmapDraft>(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "prism-break-first-increment-roadmap.json")),
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!;
        var increment = Enumerable.Range(0, 6).Select(i => new SpecialistAgent.ScopeSource($"commitment-{i}", "Accepted first-increment outcome")).ToArray();
        Assert.Equal(5, SpecialistAgent.BindRoadmap(draft, increment).Plan.DeliveryItems.Count);
        var completeProduct = increment.Append(new SpecialistAgent.ScopeSource("later-content", "Deliver ten designed levels and the approved power-ups.")).ToArray();
        Assert.Contains("Missing sourceIndexes include 6", Assert.Throws<InvalidOperationException>(() =>
            SpecialistAgent.BindRoadmap(draft, completeProduct)).Message);
        // This is ledger validation, not a claim that code can judge semantic completeness.
        // The full-source inventory prompt and Producer ownership review supply that judgment.
    }

    [Fact]
    public void Constraints_attach_to_outcome_epics_and_cannot_form_a_governance_epic()
    {
        SpecialistAgent.ScopeSource[] sources = [new("commitment-0", "Paddle rebounds the ball"), new("commitment-1", "No multiplayer or monetization")];
        var constraints = new HashSet<int> { 1 };
        var governance = new SpecialistAgent.RoadmapEpic("Scope guardrails", "Baseline the exclusions", ["Exclusions are recorded"], [1], []);
        var loop = new SpecialistAgent.RoadmapEpic("Playable loop", "Prove ball interaction", ["Ball rebounds"], [0], [0]);
        // The recorded Prism Break shape: a constraint-only Epic that everything else waits for.
        var error = Assert.Throws<InvalidOperationException>(() =>
            SpecialistAgent.BindRoadmap(new([governance, loop], [], [], []), sources, constraints));
        Assert.Contains("own only constraints or exclusions", error.Message);
        var attached = loop with { SourceIndexes = [0, 1], PrerequisiteIndexes = [],
            AcceptanceCriteria = ["Ball rebounds", "The build offers no multiplayer or purchase flow"] };
        var road = SpecialistAgent.BindRoadmap(new([attached], [], [], []), sources, constraints);
        Assert.Empty(Assert.Single(road.Plan.DeliveryItems).DependencyProposalKeys);
        // Inventories retained from earlier releases carry no kinds and keep their behaviour.
        Assert.Equal(2, SpecialistAgent.BindRoadmap(new([governance, loop], [], [], []), sources).Plan.DeliveryItems.Count);
        SpecialistAgent.ValidateCommitments(new([new("Paddle rebounds the ball", [0]) { Kind = "Outcome" },
            new("No multiplayer or monetization", [0]) { Kind = "Constraint" }, new("Retained entry", [0])]), 1);
        Assert.Contains("Outcome or Constraint", Assert.Throws<InvalidOperationException>(() =>
            SpecialistAgent.ValidateCommitments(new([new("Paddle rebounds the ball", [0]) { Kind = "Governance" }]), 1)).Message);
    }

    [Fact]
    public void Uncited_commitments_are_reported_together_and_can_be_omitted_without_failing_the_inventory()
    {
        // QFN Games Brickstorm, November 17: 42 commitments, four with no source index because they restated
        // manager direction about asset fallback. One was named per attempt and the page failed after three.
        var inventory = new SpecialistAgent.ApprovedCommitments([
            new("Paddle rebounds the ball", [0]) { Kind = "Outcome" },
            new("Procedural fallback is allowed", []) { Kind = "Constraint" },
            new("Every asset must have declared project-use rights", []) { Kind = "Constraint" },
            new("No multiplayer", [9]) { Kind = "Constraint" }]);
        var message = Assert.Throws<InvalidOperationException>(() => SpecialistAgent.ValidateCommitments(inventory, 2)).Message;
        Assert.Contains("3 commitment(s)", message);
        Assert.Contains("Procedural fallback is allowed", message);
        Assert.Contains("Every asset must have declared project-use rights", message);
        Assert.Contains("No multiplayer", message);
        Assert.Contains("remove it", message);

        var kept = SpecialistAgent.WithoutUncited(inventory, 2, out var omitted);
        Assert.Equal("Paddle rebounds the ball", Assert.Single(kept.Commitments).Statement);
        Assert.Equal(3, omitted.Count);
        SpecialistAgent.ValidateCommitments(kept, 2);
        // Nothing citable at all is still a failure, never an empty roadmap.
        Assert.Throws<InvalidOperationException>(() => SpecialistAgent.ValidateCommitments(
            SpecialistAgent.WithoutUncited(new([new("Procedural fallback is allowed", [])]), 2, out _), 2));
    }

    [Fact]
    public void Dependencies_follow_the_graph_regardless_of_presentation_order()
    {
        SpecialistAgent.ScopeSource[] sources = [new("s", "Accepted scope")];
        var dependent = new SpecialistAgent.RoadmapEpic("Scoring", "Score a hit", ["Score increases"], [0], [1]);
        var prerequisite = new SpecialistAgent.RoadmapEpic("Playable loop", "Exercise a hit", ["Brick breaks"], [0], []);
        var draft = new SpecialistAgent.RoadmapDraft([dependent, prerequisite], [], [], []);
        var items = SpecialistAgent.BindRoadmap(draft, sources).Plan.DeliveryItems;
        Assert.Equal(items[1].ProposalKey, Assert.Single(items[0].DependencyProposalKeys));
        var cycle = draft with { Epics = [dependent, prerequisite with { PrerequisiteIndexes = [0] }] };
        Assert.Contains("cycle", Assert.Throws<InvalidOperationException>(() => SpecialistAgent.BindRoadmap(cycle, sources)).Message);
    }

    [Fact]
    public void Roadmap_owns_all_sources_before_approaching_epic_acquires_stories()
    {
        SpecialistAgent.ScopeSource[] sources = [new("brief/0","Paddle rebounds the ball"),new("brief/1","Each broken brick scores once")];
        var epic = new SpecialistAgent.RoadmapEpic("Playable loop","Prove ball interaction",["Ball rebounds", "Brick breaks"],[0],[]);
        var scoring = new SpecialistAgent.RoadmapEpic("Scoring","Score each hit",["Score increases once"],[1],[0]);
        var road = SpecialistAgent.BindRoadmap(new([epic, scoring], [], [], []), sources);
        Assert.All(road.Plan.DeliveryItems, e => Assert.Equal(VideoGameWorkItemTypeKeys.Milestone, e.WorkItemTypeKey));
        Assert.Throws<InvalidOperationException>(() => SpecialistAgent.BindRoadmap(new([epic],[],[],[]), sources));
        var stories = SpecialistAgent.BindSlices(road.Plan.DeliveryItems[0], new([
            new("Rebound", "Bounce the ball", [], [0], []), new("Brick hit", "Remove the brick", [], [1], [0])]));
        Assert.Equal(2,stories.Count);
        Assert.Equal(stories[0].ParentProposalKey,stories[1].ParentProposalKey);
        Assert.Contains(stories[0].ProposalKey,stories[1].DependencyProposalKeys);
        Assert.Equal(["Brick breaks"],stories[1].AcceptanceCriteria);
    }
}
