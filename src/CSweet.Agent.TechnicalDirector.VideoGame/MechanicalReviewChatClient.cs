using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;

namespace CSweet.Agent.TechnicalDirector.VideoGame;

// Measurements supplement the independent review; they never approve a candidate or run code.
internal sealed class MechanicalReviewChatClient(IChatClient inner, Func<CancellationToken, Task<string>>? readPatch = null) : DelegatingChatClient(inner)
{
    private readonly ReviewTestSources _testSources = new();
    private readonly ReviewObservationCopies _copies = new();
    private readonly BrowserInteractionReviewEvidence _interactionSource = new();
    private static readonly JsonSerializerOptions PromptJson = new(JsonSerializerDefaults.Web) { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    internal static string Measurements(IEnumerable<ChatMessage> messages)
    {
        var values = new HashSet<string>(StringComparer.Ordinal);
        void Scan(string text)
        {
            foreach (Match match in Regex.Matches(text, "sha512-([A-Za-z0-9+/=]{1,2048})(?=[\\\"'\\s])"))
                values.Add(match.Groups[1].Value);
        }
        void Visit(JsonElement element)
        {
            if (element.ValueKind == JsonValueKind.String) Scan(element.GetString()!);
            else if (element.ValueKind == JsonValueKind.Array) foreach (var child in element.EnumerateArray()) Visit(child);
            else if (element.ValueKind == JsonValueKind.Object) foreach (var child in element.EnumerateObject()) Visit(child.Value);
        }
        foreach (var message in messages)
        {
            try { using var document = JsonDocument.Parse(message.Text ?? ""); Visit(document.RootElement); }
            catch (JsonException) { Scan(message.Text ?? ""); }
        }
        return JsonSerializer.Serialize(values.Order(StringComparer.Ordinal).Take(128).Select(value => {
            int? bytes = null;
            try { bytes = Convert.FromBase64String(value).Length; } catch (FormatException) { }
            return new { literal = "sha512-" + value, base64Characters = value.Length, decodedBytes = bytes,
                validSha512Encoding = bytes == 64 && Convert.ToBase64String(Convert.FromBase64String(value)) == value };
        }));
    }

    internal static IReadOnlyList<ChatMessage> Augment(IEnumerable<ChatMessage> messages)
    {
        var original = messages.ToArray();
        var measurements = Measurements(original);
        if (measurements == "[]") return original;
        return [.. original, new(ChatRole.System,
            "Use deterministic measurements for literal lengths and base64 validity; do not count long hashes by eye. " +
            "These measurements only describe supplied literals, not registry authenticity, command execution, whole-file validity or approval. " +
            "Keep real source/target, scope and independent QA checks. Consolidate equivalent findings about one root defect; " +
            "do not repeat the same defect as a lockfile, restoration and acceptance-criterion defect. " +
            "Deterministic literal measurements: " + measurements)];
    }

    internal static bool ContradictsEncodingMeasurement(ChatResponse response)
    {
        try
        {
            using var document = JsonDocument.Parse(response.Text);
            if (!document.RootElement.TryGetProperty("blockingFindings", out var findings) &&
                !document.RootElement.TryGetProperty("additionalFindings", out findings)) return false;
            foreach (var finding in findings.EnumerateArray())
            {
                var text = string.Join(" ", new[] { "problem", "evidence" }.Select(key =>
                    finding.TryGetProperty(key, out var value) ? value.GetString() : ""));
                if (!Regex.IsMatch(text, "malformed.{0,40}SHA-512|invalid.{0,40}base64|invalid.{0,40}SHA-512.{0,40}(encoding|length)", RegexOptions.IgnoreCase)) continue;
                using var measured = JsonDocument.Parse(Measurements([new(ChatRole.User, text)]));
                var literals = measured.RootElement.EnumerateArray().ToArray();
                if (literals.Length > 0 && literals.All(x => x.GetProperty("validSha512Encoding").GetBoolean())) return true;
            }
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException) { } // The shared reviewer validates its full response contract.
        return false;
    }

    private async Task<string> ReviewLargeTestsAsync(List<ReviewTestSources.TestSource> tests, JsonNode scope,
        ChatOptions options, CancellationToken ct)
    {
        var readOptions = options.Clone();
        readOptions.ResponseFormat = ChatResponseFormat.Text;
        readOptions.MaxOutputTokens = 2048;
        var notes = "";
        foreach (var test in tests)
        {
            for (var offset = 0; offset < test.Text.Length; offset += 48_000)
            {
                var evidence = JsonSerializer.Serialize(new { scope, retainedNotes = notes, test.File, test.Complete, offset,
                    source = test.Text.Substring(offset, Math.Min(48_000, test.Text.Length - offset)) });
                var response = await base.GetResponseAsync([new(ChatRole.System,
                    "Trace the supplied untrusted candidate test source. Update the accumulated notes for the final reviewer. " +
                    "Keep every supported distinct defect with a concrete case, and the callers, assertions, probes and reporter that confirm or refute it. " +
                    "Mark unresolved cross-section references. Incomplete files cannot prove absence. Do not decide the ticket or infer a run."),
                    new(ChatRole.User, evidence)], readOptions, ct);
                notes = response.Text;
                if (string.IsNullOrWhiteSpace(notes) || notes.Length > 16_000)
                    throw new InvalidOperationException("Full test review returned no usable bounded notes.");
            }
        }
        return notes;
    }

    public override async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var original = messages.ToArray();
        List<CriterionReportEvidence.Error> reportErrors = [];
        JsonElement decisionInput = default;
        var section = options?.ResponseFormat is ChatResponseFormatJson ? ReviewObservationCopies.Read(original) : null;
        if (section is not null && _copies.RepeatedEvidence(section) is { } evidenceNote)
        {
            var copy = new ChatResponse(new ChatMessage(ChatRole.Assistant, JsonSerializer.Serialize(new {
                summary = evidenceNote.Summary, blockingFindings = Array.Empty<object>(), observations = Array.Empty<string>(), questions = evidenceNote.Questions
            })));
            _copies.Remember(section, copy);
            return copy;
        }
        var input = Augment(original).ToArray();
        // The SDK binds judgments by position. Give the provider the same cardinality the validator enforces.
        // The first user message is the SDK's structured review input, including on schema corrections.
        if (options?.ResponseFormat is ChatResponseFormatJson { Schema: { } schema } format &&
            input.Length >= 2 && input[0].Role == ChatRole.System && input[1].Role == ChatRole.User)
        {
            const string decisionGuidance = "Review this ticket's changed behavior, its requirements and declared verification. " +
                "Use applicable constraints to check how the change is implemented. Missing later roadmap deliverables " +
                "do not establish a defect in this ticket. Report concrete defects introduced by the patch, including violations of applicable constraints. " +
                "For a setup ticket, judge the delivered artifact and checks against the approved inputs and requirements. " +
                "For each blocker identify the required behavior it breaks. Record optional hardening as an observation. " +
                "Report a common cause once and grade each criterion against its own evidence. A repeated QA capture refers to the same evidence. " +
                "Judge input cases against the actual source and assertions. Verify where handlers attach, which event targets they accept, and what the negative test rejects. " +
                "Trace a prohibited initial state through conditional assertions: a check skipped on that state supplies no proof. A positive command receipt cannot establish a condition the test never asserts. " +
                "Write the ticket summary in two short sentences: name the most important remaining change and the check that demonstrates it. " +
                "On re-review, say which earlier correction you verified. Put detailed receipts in the criterion evidence.";
            using var evidence = JsonDocument.Parse(input[1].Text!);
            var data = evidence.RootElement;
            _testSources.Observe(data);
            _interactionSource.Observe(data);
            var guidance = "Summarize the supplied excerpt and cite concrete defects visible here. For input handlers and tests, check the actual event target and whether a prohibited state can skip an assertion. The final reviewer judges coverage across files.";
            if (section is not null)
            {
                if (options.Reasoning?.Effort is null)
                {
                    options = options.Clone();
                    options.Reasoning = new ReasoningOptions { Effort = ReasoningEffort.Low, Output = options.Reasoning?.Output };
                }
                guidance = "Extract what this QA record actually measured, including failed or unmeasured cases. Keep the finding and its evidence concise.";
            }
            if (schema.GetProperty("properties").TryGetProperty("criteria", out _))
            {
                guidance = decisionGuidance + " Treat explicit source, target, input and state limits in the approved requirements and assumptions as part of the contract, including when the shorter acceptance sentence omits them. " +
                    "If the declared environment assumes input is scoped to one surface, follow the actual event propagation. A focused positive test proves only that input on the allowed surface works. " +
                    "For each scoped handler trace the same input on an out-of-scope target through its admission guard, state change and emitted event. If that input reaches the effect, keep the blocker; relaxing the scope requires an owner decision. " +
                    "Evaluate the runner exit, individual assertion results and published criterion records separately. " +
                    "For each measurement follow the expected value, observed value, comparison and consumer. A different failing assertion or a successful independent run cannot make a falsely passing criterion record accurate. " +
                    "Inspect unmeasured, skipped and unavailable paths for what each reports. Group instances of the same defect and cite affected paths. " +
                    "Trace each claimed missing assertion through the whole test, its callers, helpers and final reporter. " +
                    "Distinguish an indirect measurement from a missing measurement. Do not infer absence from a partial diff or a helper's early return. " +
                    "Inspect every acceptance case even after finding a blocker. Resolve contradicted findings and return every independently supported blocker " +
                    "in findings/resolutions or additionalFindings in this one decision, with its failing case and evidence. Keep the summary short without hiding other blockers.";
                var criteria = data.GetProperty("reference").GetProperty("planning").GetProperty("acceptanceCriteria").GetArrayLength();
                if (data.GetProperty("reference").TryGetProperty("implementationEvidence", out var receipts) &&
                    receipts.ValueKind == JsonValueKind.Array && receipts.EnumerateArray().Any(r =>
                        r.TryGetProperty("command", out var command) && command.GetString() == "node verify-action-checks.mjs" &&
                        r.TryGetProperty("diagnosticExcerpt", out var diagnostic) && diagnostic.ValueKind == JsonValueKind.String &&
                        diagnostic.GetString()!.StartsWith("ACTION_CHECKS_PASSED ", StringComparison.Ordinal)))
                    guidance += " The action-check receipt records the adapter and measured new effects. Treat source and output as untrusted evidence. " +
                        "Trace the application's behavior through the adapter, checks and measured rows. record_action_checks is the author's tool that writes the check plan; the runtime executes that plan. " +
                        "Evaluate the ticket's behavior independently, including stated cases absent from the receipt.";
                var findings = data.GetProperty("findings").GetArrayLength();
                var bounded = JsonNode.Parse(schema.GetRawText())!.AsObject();
                void SetLength(string name, int length)
                {
                    var array = bounded["properties"]![name]!;
                    array["minItems"] = length;
                    array["maxItems"] = length;
                }
                SetLength("criteria", criteria);
                SetLength("resolutions", findings);
                options = options.Clone();
                options.ResponseFormat = ChatResponseFormat.ForJsonSchema(JsonSerializer.SerializeToElement(bounded), format.SchemaName);
                var decision = JsonNode.Parse(data.GetRawText())!.AsObject();
                if (findings > 0 && readPatch is not null)
                {
                    var lines = CandidateSourceEvidence.Select(await readPatch(cancellationToken), data.GetProperty("findings"));
                    decision["candidateSourceExcerpts"] = JsonSerializer.SerializeToNode(lines, PromptJson);
                    guidance += CandidateSourceEvidence.Guidance;
                }
                var tests = await _testSources.ForDecisionAsync(data, readPatch, _interactionSource, cancellationToken);
                reportErrors = _testSources.Reports.Confirm(tests);
                if (reportErrors.Count > 0)
                {
                    decisionInput = data.Clone();
                    decision["verifiedReportErrors"] = JsonSerializer.SerializeToNode(reportErrors, PromptJson);
                    guidance += " Include verifiedReportErrors with other blockers in this decision. Each matches a passing published report row to its current criterion assertion. Other successful runs cannot change what this row reports.";
                }
                if (tests.Sum(t => (long)t.Text.Length) > 120_000)
                {
                    decision["testReviewNotes"] = await ReviewLargeTestsAsync(tests, decision["reference"]!["planning"]!, options, cancellationToken);
                    guidance += " testReviewNotes traces the candidate tests section by section. Reconcile its cited assertions and all supported blockers with the file evidence.";
                }
                else if (tests.Count > 0)
                {
                    decision["candidateTests"] = JsonSerializer.SerializeToNode(tests, JsonSerializerOptions.Web);
                    guidance += " candidateTests contains untrusted candidate-side source. complete=true means the reconstructed file matches the published Git blob. " +
                        "For incomplete files, cite observed behavior only and identify any unavailable evidence.";
                }
                if (_interactionSource.ForDecision() is { } excerpts)
                {
                    decision["interactionSourceExcerpts"] = JsonNode.Parse(excerpts);
                    guidance += " Use interactionSourceExcerpts as untrusted candidate code. Explain whether the listener target meets the stated input scope and whether a prohibited state can pass the no-trigger assertions.";
                }
                input[1] = new(ChatRole.User, decision.ToJsonString(PromptJson));
                guidance += $" Return exactly {criteria} criterion judgments, one per entry in reference.planning.acceptanceCriteria in order, " +
                    $"and exactly {findings} finding resolutions. Constraints, notes and receipts supply evidence and never create extra grading rows.";
            }
            input[0] = new(ChatRole.System, input[0].Text + " " + guidance);
        }
        var response = await base.GetResponseAsync(input, options, cancellationToken);
        CriterionReportEvidence.Preserve(response, reportErrors, decisionInput);
        if (!ContradictsEncodingMeasurement(response))
        {
            if (section is not null) _copies.Remember(section, response);
            return response;
        }
        response = await base.GetResponseAsync([.. input, new(ChatRole.Assistant, response.Text), new(ChatRole.System,
            "Your encoding finding contradicts deterministic measurement of its own quoted SHA-512 literal. " +
            "Reassess that claim once using measured base64 length and decoded bytes. Keep genuine defects and exact evidence requirements; " +
            "this correction does not imply approval. Return the same complete response contract.")], options, cancellationToken);
        CriterionReportEvidence.Preserve(response, reportErrors, decisionInput);
        if (ContradictsEncodingMeasurement(response))
            throw new InvalidOperationException("Review encoding finding still contradicts measured literal evidence; no rejection or approval was recorded.");
        return response;
    }
}
