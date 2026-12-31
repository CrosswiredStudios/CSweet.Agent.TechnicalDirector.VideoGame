using System.Security.Cryptography;
using System.Text.Json;
using CSweet.Agent.SDK;
using Microsoft.Extensions.AI;

namespace CSweet.Agent.TechnicalDirector.VideoGame.Tests;

public sealed partial class ProgressivePlanningTests
{
    [Fact, Trait("Category","AgentHarness")]
    public void Deferral_cannot_silently_retire_an_open_decision()
    {
        var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"Fixtures","deferred-optional-review.json"));
        var reply = JsonSerializer.Deserialize<SpecialistAgent.PlanningQuestionAssessment>(json,Web)!;
        Assert.Throws<InvalidOperationException>(() =>
            SpecialistAgent.ValidateQuestionAssessment(reply,2,1,1,1,reviewingOpenQuestions:true));
        SpecialistAgent.ValidateQuestionAssessment(reply,2,1,1,1,reviewingOpenQuestions:false);
    }

    [LocalReviewFact]
    public Task Live_Neon_research_separates_runnable_evidence_and_replays_the_same_slices() => CheckResearchAsync(true);

    [Fact]
    public Task Neon_rejects_unclassified_and_unowned_execution_before_saving_the_revised_plan() => CheckResearchAsync(false);

    private static async Task CheckResearchAsync(bool live)
    {
        const string proof = "The Technical Director records the engine, language and library selection, and the desktop Chromium build uses that selected stack in a browser-playable fixed 2D arcade view.";
        var scope = SpecialistAgent.BindRoadmap(new([new("Prove a desktop arcade loop",
            "First deliver a separate feasibility report. After its review, implement the selected stack and demonstrate the running game.",
            [proof, "The researcher records a comparison of candidate stacks and the selection rationale in a reviewable feasibility report."],
            [0], [])], [], [], []), [new("brief", "Review the feasibility report before implementing the game.")]);
        using var model = live ? new LocalReviewModel() : null;
        using var client = new Client(model);
        if (!live)
        {
            SpecialistAgent.StorySlices original = new([
                new("Research", "Select the stack", [], [0,1], [], false),
                new("Demo", "Implement it", ["A playable demo"], [0], [0], true)]);
            client.Responses.Enqueue(JsonSerializer.Serialize(original, Web));
            client.Responses.Enqueue(JsonSerializer.Serialize(original with {
                RunnableCriterionIndexes = [0], Stories = [original.Stories[0], original.Stories[1] with { EpicCriterionIndexes = [] }]
            }, Web));
            client.Responses.Enqueue(JsonSerializer.Serialize(original with { RunnableCriterionIndexes = [0] }, Web));
        }
        var states = new Dictionary<string, AgentOperatingStateResponse>();
        var request = new SpecialistAgent.ProgressivePlanningRequest("Story", new string('d',64),
            StoryKey: scope.Plan.DeliveryItems.Single().ProposalKey + ".story-1", Adaptive: true);
        async Task CheckAsync()
        {
            var expanded = await new SpecialistAgent().ExpandApproachingEpicsAsync(scope, request, StateRuntime(states).CreateContext(),
                (input, type, ct) => client.GetResponseAsync(input, new ChatOptions {
                    ResponseFormat = ChatResponseFormat.ForJsonSchema(SpecialistAgent.PlanningResponseSchema(type), "progressive_planning") }, ct),
                [new(ChatRole.User, "Plan the approved research increment followed by a separate implementation increment.")], "neon-test", default);
            Assert.False(expanded.DeliversRunnableBuild);
            Assert.Empty(expanded.RunnableCriteria);
            var stories = expanded.Plan.DeliveryItems.Where(i => i.ParentProposalKey != null).ToArray();
            Assert.DoesNotContain(proof, stories.First().AcceptanceCriteria);
            Assert.Contains(stories.Skip(1), s => s.AcceptanceCriteria.Contains(proof));
        }
        await CheckAsync();
        var calls = client.Calls;
        Assert.InRange(calls, live ? 1 : 3, 3);
        if (!live)
        {
            Assert.Contains(client.Prompts[0], m => m.Text.Contains("full-scope checks"));
            Assert.Contains(client.Prompts[1], m => m.Text.Contains("Classify the Epic execution checks"));
            Assert.Contains(client.Prompts[2], m => m.Text.Contains("Each execution check needs an owner"));
        }
        await CheckAsync();
        Assert.Equal(calls, client.Calls);
    }

    [Fact, Trait("Category", "AgentHarness")]
    public void Deferred_choice_needs_a_closure_basis_on_new_review_but_retained_results_still_replay()
    {
        var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "deferred-question-review.json"));
        var review = JsonSerializer.Deserialize<SpecialistAgent.PlanningQuestionAssessment>(json, Web)!;
        SpecialistAgent.ValidateQuestionAssessment(review, 2, 1, 1, 1);
        Assert.Throws<InvalidOperationException>(() =>
            SpecialistAgent.ValidateQuestionAssessment(review, 2, 1, 1, 1, reviewingOpenQuestions: true));
        var second = review.Questions[1] with { Disposition = "answered", EvidenceIndexes = [] };
        Assert.Throws<InvalidOperationException>(() =>
            SpecialistAgent.ValidateQuestionAssessment(new([review.Questions[0], second]), 2, 1, 1, 1, true));
    }

    [Fact]
    public void Prism_breaker_accepts_the_recorded_explanation_and_still_validates_citations()
    {
        var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "prism-breaker-planning-question.json"));
        var review = JsonSerializer.Deserialize<SpecialistAgent.PlanningQuestionAssessment>(json, Web)!;
        Assert.Equal(2131, Assert.Single(review.Questions).Reason.Length);
        SpecialistAgent.ValidateQuestionAssessment(review, 1, 63, 64, 8);
        Assert.Throws<InvalidOperationException>(() => SpecialistAgent.ValidateQuestionAssessment(review, 1, 63, 63, 8));
    }

    [LocalReviewFact]
    public async Task Live_direction_review_preserves_approved_procedural_assets_after_restart()
    {
        using var model = new LocalReviewModel();
        var client = new Client(model);
        var scope = Scope();
        scope = scope with { Plan = scope.Plan with { OpenFeasibilityDecisions = ["May we import audio?"] } };
        var cycle = Cycle();
        var directions = new string('d', 64);
        string[] guidance = ["Generate all audio in code. Imported audio files remain excluded."];
        var reviewed = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(guidance)));
        var key = SpecialistAgent.ProgressiveScopeKey(cycle, directions);
        var digest = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(scope)));
        var states = new Dictionary<string, AgentOperatingStateResponse> { [key] = new(Guid.NewGuid(), key,
            "video-game.progressive-planning.v1", 1, "Active", new Dictionary<string, string>(), [], "scope", [],
            Guid.NewGuid(), JsonSerializer.SerializeToElement(scope), 1, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow) };
        var request = new SpecialistAgent.ProgressivePlanningRequest("Direction", directions, key, digest, ReviewDirectionsDigest: reviewed, ManagerDirections: guidance);
        for (int i = 0; i < 2; i++)
        {
            var result = await new SpecialistAgent().GenerateProgressivePlanningAsync(StateRuntime(states).CreateContext(), client,
                [], ["All audio must be generated in code. No imported audio files.\n\nAll levels and polish"], cycle, request, default);
            Assert.True(result.Artifact is not null, result.Content);
            var plan = result.Artifact.Payload.GetProperty("progressivePlanning");
            Assert.Empty(plan.GetProperty("reviewedAuthorityQuestions").EnumerateArray());
            Assert.Empty(plan.GetProperty("planningFollowUps").EnumerateArray());
        }
        Assert.Equal(1, model.Calls);
    }

    [Theory, Trait("Category", "AgentHarness")]
    [InlineData(false, 2131)] [InlineData(true, 1481)] [InlineData(false, 130000)]
    [InlineData(false, 112, true)]
    [InlineData(false, 112, true, true)]
    public async Task Direction_review_reads_frozen_scope_and_assesses_questions_once_without_regenerating_graph(
        bool amendment, int reasonLength, bool legacyClosure = false, bool partialClosure = false)
    {
        var scope = Scope();
        scope = scope with { Plan = scope.Plan with { OpenFeasibilityDecisions = ["Choose an implementation parameter.", "Resolve idle direction."] } };
        var cycle = Cycle(); var directions = new string('d', 64);
        string[] managerDirections = [amendment ? "Remove the approved idle treatment from scope." : "Keep the idle treatment quiet within accepted scope."];
        var reviewed = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(managerDirections)));
        var key = SpecialistAgent.ProgressiveScopeKey(cycle, directions);
        var digest = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(scope)));
        var states = new Dictionary<string, AgentOperatingStateResponse> { [key] = new(Guid.NewGuid(), key,
            "video-game.progressive-planning.v1", 1, "Active", new Dictionary<string, string>(), [], "scope", [],
            Guid.NewGuid(), JsonSerializer.SerializeToElement(scope), 1, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow) };
        var identity = Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(
            key + ":" + digest + ":" + reviewed)));
        var legacyKey = "planning-questions:v2:" + identity;
        var prior = JsonSerializer.SerializeToElement(new { questions = new[] {
            new { index = 0, disposition = "resolved", reason = "Owner will decide later.", evidenceIndexes = new[] { 0 }, workIndexes = new[] { 1 } },
            new { index = 1, disposition = "resolved", reason = "The direction covers it.", evidenceIndexes = new[] { 2 }, workIndexes = new[] { 1 } }
        } });
        if (legacyClosure) states.Add(legacyKey, states[key] with { StateKey = legacyKey, Payload = prior });
        if (partialClosure)
        {
            var partialKey = "planning-questions:v3:" + identity;
            var earlier = JsonSerializer.SerializeToElement(new SpecialistAgent.PlanningQuestionAssessment([
                new(0,"resolved","Intent confirmed.",[0],[],Answer:"Intended. The value is still unknown."),
                new(1,"resolved","Reviewed direction.",[2],[],Answer:"Keep the idle treatment quiet.")]),Web);
            states.Add(partialKey,states[key] with { StateKey=partialKey, Payload=earlier });
        }
        var runtime = StateRuntime(states); var client = new Client();
        client.Responses.Enqueue(JsonSerializer.Serialize(new SpecialistAgent.PlanningQuestionAssessment([
            new(0, "follow-up", "Measure the implementation parameter.", [0], [1], "Record a measurement in the spike." + new string('x', 601)),
            new(1, amendment ? "conflict" : "resolved", new string('x', reasonLength), amendment ? [0, 2] : [2], [1],
                Answer: amendment ? null : "Keep the idle treatment quiet.",AllPartsSettled:!amendment)]), Web));
        var request = new SpecialistAgent.ProgressivePlanningRequest("Direction", directions, key, digest, ReviewDirectionsDigest: reviewed, ManagerDirections: managerDirections);
        var result = await new SpecialistAgent().GenerateProgressivePlanningAsync(runtime.CreateContext(), client,
            [new(ChatRole.User, "Authenticated direction: keep the idle treatment within accepted scope.")],
            ["First playable\n\nAll levels and polish"], cycle, request, default);
        Assert.Equal(1, client.Calls); Assert.Equal(!amendment, result.Artifact is not null);
        if (!amendment)
        {
            var payload = result.Artifact!.Payload;
            Assert.Equal(JsonSerializer.Serialize(scope.Plan.DeliveryItems), JsonSerializer.Serialize(payload.GetProperty("DeliveryItems").Deserialize<
                IReadOnlyList<CSweet.Agent.SDK.VideoGame.Contracts.GameProposedWorkItemV1>>()));
            Assert.Equal(digest, payload.GetProperty("progressivePlanning").GetProperty("outlineDigest").GetString());
            Assert.Equal(0, payload.GetProperty("progressivePlanning").GetProperty("reviewedAuthorityQuestions").GetArrayLength());
            var check = Assert.Single(payload.GetProperty("progressivePlanning").GetProperty("planningFollowUps").EnumerateArray());
            Assert.EndsWith(new string('x', 601), check.GetProperty("check").GetString());
            var follow = (Task<(IReadOnlyList<ChatMessage> Messages, IReadOnlyList<string> Directions)>)typeof(SpecialistAgent).GetMethod("ApplyRetainedPlanningDirectionAsync",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(new SpecialistAgent(),
                [key, digest, request with { Phase = "Story", ManagerDirections = null }, runtime.CreateContext(), Array.Empty<ChatMessage>(), CancellationToken.None, null, null])!;
            Assert.Contains(managerDirections[0], string.Join("\n", (await follow).Messages.Select(x => x.Text)));

        }
        var count = states.Count;
        var replay = await new SpecialistAgent().GenerateProgressivePlanningAsync(StateRuntime(states).CreateContext(), client, [],
            ["First playable\n\nAll levels and polish"], cycle, request, default);
        Assert.Equal(result.Content, replay.Content);
        Assert.Equal(1, client.Calls); Assert.Equal(count, states.Count);
        if (legacyClosure)
        {
            Assert.Equal(prior.GetRawText(), states[legacyKey].Payload.GetRawText());
            Assert.Contains("planning-questions:v3:" + identity, states.Keys);
            if (partialClosure) Assert.Contains("planning-questions:v4:" + identity,states.Keys);
        }
        if (reasonLength > AgentOperatingStateValidation.MaximumPayloadCharacters)
        {
            Assert.True(count > 3);
            var chunk = states.First(pair => pair.Value.Payload.TryGetProperty("Bytes", out _));
            states.Remove(chunk.Key);
            var incomplete = await new SpecialistAgent().GenerateProgressivePlanningAsync(StateRuntime(states).CreateContext(), client, [],
                ["First playable\n\nAll levels and polish"], cycle, request, default);
            Assert.Null(incomplete.Artifact);
            Assert.Contains("missing page", incomplete.Content);
            Assert.Equal(1, client.Calls);
        }
    }

    [Theory]
    [InlineData("duplicate")] [InlineData("missing")] [InlineData("unknown-kind")] [InlineData("no-evidence")]
    [InlineData("unrelated-owner")] [InlineData("authority-owner")]
    public void Question_classification_requires_exact_coverage_and_evidenced_ownership(string scenario)
    {
        var first = new SpecialistAgent.PlanningQuestionDisposition(0, "follow-up", "Accepted task.", [0], [0], "Record the observation.");
        var second = first with { Index = 1 };
        var questions = scenario switch {
            "duplicate" => new[] { first, first }, "missing" => new[] { first },
            "unknown-kind" => new[] { first, second with { Disposition = "approved" } },
            "unrelated-owner" => new[] { first, second with { EvidenceWorkIndex = 1 } },
            "authority-owner" => new[] { first with { Disposition = "authority", Check = null, EvidenceWorkIndex = 0 }, second },
            _ => new[] { first, second with { Reason = "" } } };
        Assert.Throws<InvalidOperationException>(() => SpecialistAgent.ValidateQuestionAssessment(new(questions), 2, 1, 2, 2));
    }
}

public sealed class MechanicalReviewEvidenceTests
{
    [Fact]
    public void Valid_encoding_does_not_disprove_a_registry_checksum_mismatch()
    {
        var response = new ChatResponse(new ChatMessage(ChatRole.Assistant, JsonSerializer.Serialize(new {
            blockingFindings = new[] { new { problem = "Checksum differs from the expected registry value.",
                evidence = "The candidate has 'sha512-" + Convert.ToBase64String(new byte[64]) + "'." } } })));
        Assert.False(MechanicalReviewChatClient.ContradictsEncodingMeasurement(response));
    }

    [Theory]
    [InlineData(false, false, 2)] [InlineData(true, false, 1)] [InlineData(false, true, 2)]
    public async Task Contradictory_encoding_rejection_gets_one_correction_without_fabricating_approval(bool malformed, bool persistent, int calls)
    {
        var literal = Convert.ToBase64String(new byte[64]); if (malformed) literal = literal[1..];
        var bad = JsonSerializer.Serialize(new { blockingFindings = new[] { new { problem = "Malformed SHA-512 base64 length",
            evidence = "The literal 'sha512-" + literal + "' is invalid base64." } } });
        var model = new ScriptedClient([bad, persistent ? bad : "{\"blockingFindings\":[]}"]);
        using var client = new MechanicalReviewChatClient(model);
        if (persistent) await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetResponseAsync([new(ChatRole.User, "Review exact candidate.")]));
        else await client.GetResponseAsync([new(ChatRole.User, "Review exact candidate.")]);
        Assert.Equal(calls, model.Calls);
    }

    private sealed class ScriptedClient(IEnumerable<string> responses) : IChatClient
    {
        private readonly Queue<string> _responses = new(responses);
        public int Calls;
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        { Calls++; return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, _responses.Dequeue()))); }
        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public object? GetService(Type type, object? key = null) => null;
        public void Dispose() { }
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Hash_measurements_use_decoded_source_text_and_never_certify_authenticity(bool malformed)
    {
        const string observed = "mlsTRyGaPBjPedk6Bvw+aqbsXDtoAyAzm5MO7JgU+yVRyMQ5O8bD4Kcci7BS85f93veegeCPkL8R4GLClnjLFw==";
        var value = malformed ? observed[1..] : observed;
        ChatMessage[] messages = [new(ChatRole.User, JsonSerializer.Serialize(new { text = "+ \"integrity\": \"sha512-" + value + "\"" }))];
        using var evidence = JsonDocument.Parse(MechanicalReviewChatClient.Measurements(messages));
        var entry = Assert.Single(evidence.RootElement.EnumerateArray());
        Assert.Equal(!malformed, entry.GetProperty("validSha512Encoding").GetBoolean());
        if (!malformed) { Assert.Equal(88, entry.GetProperty("base64Characters").GetInt32()); Assert.Equal(64, entry.GetProperty("decodedBytes").GetInt32()); }
        var augmented = MechanicalReviewChatClient.Augment(messages);
        Assert.Same(messages[0], augmented[0]);
        Assert.Contains("not registry authenticity", augmented.Last().Text);
        Assert.Contains("Consolidate equivalent findings", augmented.Last().Text);
    }
}
