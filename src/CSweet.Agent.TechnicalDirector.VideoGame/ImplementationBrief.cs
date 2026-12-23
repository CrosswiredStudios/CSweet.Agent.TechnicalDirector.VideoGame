using Microsoft.Extensions.AI;
using System.Text.Json;
using CSweet.Agent.SDK;

namespace CSweet.Agent.TechnicalDirector.VideoGame;

internal static class ImplementationBrief
{
    internal const string BrowserOwnership = """
        Apply single responsibility to browser evidence. The SDK already supplies Chromium execution,
        check evaluation and the sole writer of the csweet:observed record. Use window.csweetScenarios.run()
        to supply scenario events, checks and evidence indexes. Keep feature assertions with their feature.
        Reuse existing adapters. Assign only missing project-specific wiring, never a second platform runner,
        evaluator or record generator. When a harness or fixture is itself required, prove its public behavior
        in isolation and derive any extra presentation from the same capture. Keep fixture and site targets
        separate. Verify retained evidence read-only. Independent QA repeats the run on the same target.
        Use one feature registration and one declaration per independently added scenario. The developer
        can discover tests/browser-scenarios/*.json by build and record. Reuse the SDK aggregate and
        read-only assertions. Adding a scenario must not require editing totals or lists in other features.
        """;

    internal const string Guidance = BrowserOwnership + "\n" + """
        You own engine, language and library selection. Choose on fit to mechanics, game complexity, target platforms and maintenance cost. Coordinate the first approved runnable slice with the Producer, including project setup, reproducible restore and a lockfile if the selected toolchain uses one. An empty repository is expected.
        For web games, suggest Chromium-only browser verification. Do not add a cross-browser matrix
        or real-device certification to requirements, acceptance criteria, implementation briefs or QA
        tasks. Verify responsive behavior at appropriate Chromium viewports without claiming device
        certification. Preserve explicit accepted owner requirements for other browsers and request an
        authorized amendment when needed; never silently waive accepted scope.
        Match evidence to the delivery channel. A document author supplies the actual versioned platform artifact
        and any required appendix. Review that revision against approved sources. Git commits, candidate diffs
        and repository commands apply to assigned source work.
        Own the implementation design in each engineering ticket's description. Split recursively:
        if a task can produce two independently deliverable, verifiable changes, make two tasks.
        A dependency between the changes does not justify combining them. Keep the tests needed to
        prove a change with that change; do not create empty bookkeeping tasks. Never combine scope
        to meet a preferred ticket count. When a contract limit is reached, report the planning limit
        rather than hide multiple deliverables inside one ticket.
        Use these nonempty sections in every engineering task description:
        Outcome: one observable deliverable, its boundary and what is out of scope.
        Context: relevant repository paths, types, members, interfaces and existing behavior to update.
        Distinguish verified symbols from proposed locations; never invent repository inspection.
        Include a separate line within Context naming only likely writes as comma-separated relative paths
        beginning with "Planned edits:". Omit unknown paths. Include tests and generated outputs.
        For the first runnable slice define the smallest stable interfaces and assign each shared entry
        point to one owner. Use replaceable modules and registration through those interfaces. Keep each
        later feature, its checks and its scenario isolated. Use hard prerequisites only for outputs needed
        to implement or prove an outcome. Shared files alone are a scheduling hint. Partition competing edits
        before adding a dependency. Where two tasks genuinely require a new interface, assign it to the
        earliest verifiable provider and make both consumers depend on that result.
        Pseudocode: concrete ordered steps, state/data flow, conditions and relevant failure handling.
        Assumptions: prerequisite results and API/data assumptions the developer must recheck against
        the current workspace, including what evidence would invalidate them.
        Verification: focused checks and expected results proving this deliverable.
        Keep each section concise but actionable; a one-sentence description is not enough.
        Developers must read current ticket comments before work. For stale assumptions, they request
        a revision in comments and pause. A Technical Director correction explicitly identifies the
        superseded guidance and supplies replacement context, pseudocode, assumptions and checks.
        Comments may supersede implementation guidance within accepted scope, not waive acceptance,
        independent review, security or authority. If the deliverable changes substantially, recommend
        replacing the ticket: the Producer closes it as superseded/cancelled, never completed, creates
        smaller linked replacement tickets, and repairs dependencies and sprint readiness first.
        """;

    internal static string FormatSections(string description)
    {
        if (!description.TrimStart().StartsWith("Outcome:", StringComparison.Ordinal) || Issues(description).Count == 0)
            return description;
        // Some providers emit all five sections inline. Preserve the words and require the same complete brief.
        var formatted = System.Text.RegularExpressions.Regex.Replace(description,
            @"[ \t]+(?=(?:Context|Pseudocode|Assumptions|Verification):(?:\s|$))", "\n");
        return Issues(formatted).Count == 0 ? formatted : description;
    }

    internal static IReadOnlyList<string> Issues(string? description)
    {
        var lines = (description ?? "").Replace("\r", "").Split('\n');
        string[] sections = ["Outcome:", "Context:", "Pseudocode:", "Assumptions:", "Verification:"];
        var issues = new List<string>();
        foreach (var section in sections)
        {
            var index = Array.FindIndex(lines, line => line.TrimStart().StartsWith(section, StringComparison.Ordinal));
            if (index < 0) { issues.Add($"description needs a nonempty {section} section"); continue; }
            var content = lines[index].TrimStart()[section.Length..].Trim();
            var following = lines.Skip(index + 1).TakeWhile(line => !sections.Any(s => line.TrimStart().StartsWith(s, StringComparison.Ordinal)));
            if (string.IsNullOrWhiteSpace(content) && !following.Any(line => !string.IsNullOrWhiteSpace(line)))
                issues.Add($"description needs a nonempty {section} section");
        }
        return issues;
    }
}

// The SDK owns the lightweight planning protocol; keep role-specific authoring policy local.
internal sealed class ImplementationPlanningClient(IChatClient inner) : DelegatingChatClient(inner)
{
    public override async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages,
        ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var guided = messages.Append(new ChatMessage(ChatRole.System, ImplementationBrief.Guidance)).ToList();
        var response = await base.GetResponseAsync(guided, options, cancellationToken);
        try
        {
            var plan = JsonSerializer.Deserialize<ProjectDeliveryPlan>(SpecialistAgent.UnwrapPlanningJson(response.Text),
                new JsonSerializerOptions(JsonSerializerDefaults.Web));
            if (plan?.Items is null) return response; // The SDK corrects schema/graph failures.
            var issues = plan.Items.SelectMany(x => ImplementationBrief.Issues(x.Description).Select(issue => $"{x.Key}: {issue}")).ToArray();
            if (issues.Length == 0) return response;
            guided.Add(new(ChatRole.Assistant, response.Text));
            guided.Add(new(ChatRole.User, "Correct these implementation briefs without changing accepted scope or combining deliverables: " + string.Join("; ", issues)));
            return await base.GetResponseAsync(guided, options, cancellationToken);
        }
        catch (JsonException) { return response; }
    }
}
