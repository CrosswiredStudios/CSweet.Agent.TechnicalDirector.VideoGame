using System.Text.Json;
using Microsoft.Extensions.AI;

namespace CSweet.Agent.TechnicalDirector.VideoGame;

public sealed partial class SpecialistAgent
{
    internal sealed record OutcomePart(string Title, string Test, string BrowserVerification, bool ObserveInteraction)
    {
        public int? OverlappingSourceIndex { get; init; }
        public string? AccountableRoleKey { get; init; }
        public IReadOnlyList<int>? ReplacedAdditionalCriterionIndexes { get; init; }
    }
    internal sealed record OutcomeInventory(IReadOnlyList<IReadOnlyList<OutcomePart>> Groups);
    internal sealed record OutcomeSplit(int SourceIndex, IReadOnlyList<OutcomePart> Parts);
    internal sealed record OutcomeEdits(IReadOnlyList<OutcomeSplit> Splits);
    internal sealed record SplitInputs(int Consumer, IReadOnlyList<int> Inputs);
    internal sealed record ObsoleteInput(int ConsumerSource, int InputSource, string Reason);
    internal sealed record OutcomeRouting(IReadOnlyList<SplitInputs> Routes, IReadOnlyList<int> CheckOwners)
    {
        public IReadOnlyList<ObsoleteInput>? ObsoleteInputs { get; init; }
    }
    private sealed record SourceCheck(string Kind, int Source, int Index, string Text, bool Interactive);

    internal static async Task<ProgressiveStoryIndex> ReviewSegmentationAsync(
        Func<IReadOnlyList<ChatMessage>, Type, CancellationToken, Task<ChatResponse>> generate,
        IReadOnlyList<ChatMessage> taskMessages, StoryTaskDrafts draft, Func<StoryTaskDrafts, ProgressiveStoryIndex> validate,
        CancellationToken token, IReadOnlyDictionary<int,string>? corrections = null, Action<IReadOnlyList<int>>? mapSources = null,
        IReadOnlyList<string>? reviewedKeys = null, IReadOnlyList<string>? reviewedDescriptions = null)
    {
        var original = validate(draft);
        var sources = draft.Tasks.Select((t, i) => new { t.Title, t.Description, t.AccountableRoleKey, checks = original.Items[i].AcceptanceCriteria,
            t.EarlierTaskIndexes }).ToArray();
        const string reviewPolicy = """
            Review the provisional task graph before writing briefs. Inventory every independently testable change inside each source.
            Mentally remove a behavior. If its sibling could still pass its own focused test, they are different tickets, even in one file,
            on a sequential path, or under one compound Story criterion. Apply the same removal test recursively to each proposed part.
            When both are new, inventory a default visual effect and an accessibility override as separate changes if the default can ship on its own.
            A ticket delivering a record must author the record from available inputs. A check against a nonexistent record cannot create it.
            For example, an audio cue can be muted while a visual flash still passes; displaying a final score can pass before restart works.
            Multiple fixtures for one rule, directions of one reflection algorithm, and sections establishing one research conclusion stay together.
            Split a separately useful behavior or deliverable, not each example, parameter or measurement. Read descriptions for hidden changes. Separate runnable boot,
            recurring frame updates, screen drawing, audio activation, input handling, simulation rules, visual feedback and distinct
            state transitions whenever each can be tested with a fixture or controlled input. A human should be able to mark a ticket
            complete even with unrelated behavior absent. Do not add speculative behavior, temporary versions of later work or a second
            implementation of the same feature. Compare each outcome with the other tickets before splitting. If a setup or
            verification ticket repeats work a sibling already owns, narrow the former to its own deliverable with one
            replacement. In a first draft set overlappingSourceIndex to the other ticket's zero-based index when narrowing.
            Keep an already focused ticket unchanged even if its test could be reworded. Leave the implementation with its existing owner. Keep routine proof with its implementation. One research conclusion can have several supporting measurements.
            Treat already-implemented inputs and integration checks as verification. Split independently owned implementation work.
            For a bundle give every replacement part in dependency order, each with one short action title and one concrete pass/fail test.
            browserVerification is canvas, page or none. observeInteraction means this test requires observing behavior in the running build.
            If dividing the initial project setup, place the clean runnable proof first. Consider the earliest output a consumer actually needs.
            """;
        bool Unchanged(IReadOnlyList<OutcomePart> group) => group.Count == 0 ||
            corrections == null && group is [{ OverlappingSourceIndex: null }];
        void ValidateInventory(OutcomeInventory value)
        {
            if (value.Groups.Count != sources.Length || value.Groups.Any(g => g is null) ||
                value.Groups.Sum(g => Math.Max(1, g.Count)) > 200)
                throw new InvalidOperationException("Return one group per input task, empty for unchanged, one part for a narrowed ticket, or several for a split, up to 200 tickets total.");
            var parts = value.Groups.SelectMany(g => g).ToList();
            if (parts.Any(p => p is null || string.IsNullOrWhiteSpace(p.Title) || string.IsNullOrWhiteSpace(p.Test) ||
                p.BrowserVerification is not ("canvas" or "page" or "none") || p.ObserveInteraction && p.BrowserVerification == "none"))
                throw new InvalidOperationException("Each new outcome needs a distinct title, concrete test, and applicable browser verification.");
            if (corrections == null && value.Groups.Where((g, i) => g is [{ OverlappingSourceIndex: int other }] &&
                (other < 0 || other >= sources.Length || other == i)).Any())
                throw new InvalidOperationException("A narrowed ticket must identify a different existing ticket that owns the removed outcome.");
            var titles = value.Groups.SelectMany((group, i) => Unchanged(group)
                ? new[] { (Title: sources[i].Title, Changed: false) } : group.Select(part => (Title: part.Title, Changed: true)));
            // A focused revision cannot edit a collision between two untouched historical tickets.
            var duplicate = titles.GroupBy(t => t.Title.Trim(), StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault(g => g.Count() > 1 && (corrections == null || g.Any(t => t.Changed)));
            if (duplicate != null)
                throw new InvalidOperationException($"The resulting Story contains two tickets titled '{duplicate.Key}'. Keep one owner for that outcome; give genuinely distinct outputs distinct titles.");
        }

        OutcomeInventory inventory;
        if (corrections is { Count: > 0 })
        {
            var targets = corrections.Keys.Order().ToArray();
            OutcomeInventory ExpandCorrections(OutcomeInventory value)
            {
                if (value.Groups.Count != targets.Length || value.Groups.Any(g => g is not { Count: > 0 }))
                    throw new InvalidOperationException($"Return exactly {targets.Length} groups in ticket order, each containing at least one replacement. Received {value.Groups.Count} groups. Every replacement needs title, test, browserVerification and observeInteraction.");
                var groups = sources.Select(_ => (IReadOnlyList<OutcomePart>)Array.Empty<OutcomePart>()).ToArray();
                for (int i = 0; i < targets.Length; i++)
                {
                    var source = targets[i];
                    groups[source] = value.Groups[i];
                    var replaced = groups[source].SelectMany(p => p?.ReplacedAdditionalCriterionIndexes ?? []).ToArray();
                    if (replaced.Distinct().Count() != replaced.Length || replaced.Any(n => n < 0 || n >= draft.Tasks[source].AdditionalCriteria.Count))
                        throw new InvalidOperationException("Replace a supplied local acceptance index at most once on its own returned ticket.");
                }
                return new(groups);
            }
            var edits = await ReadPlanningPageAsync<OutcomeInventory>(generate, [.. taskMessages,
                new(ChatRole.User, "Tickets returned by the Producer: " + JsonSerializer.Serialize(targets.Select(i =>
                    new { original = sources[i], correction = corrections[i], localAcceptance = draft.Tasks[i].AdditionalCriteria.Select((text, index) => new { index, text }) }), PlanningJson))], "targeted ticket revisions",
                "Revise only the returned tickets. " + reviewPolicy + " Return one nonempty group for each returned ticket in the supplied order, including when only its inputs need correcting. Exclude untouched siblings. Each replacement requires title, test, browserVerification and observeInteraction. Give one replacement for a corrected single outcome, or several for a real bundle. If ownership changes, set accountableRoleKey on the replacement to the role responsible for the corrected outcome. Otherwise omit it to keep the existing owner. For a static shell, verify restore, build and launch of that shell; keep rendering and gameplay proof on their owning tasks. If the correction supersedes a localAcceptance check, put its index in replacedAdditionalCriterionIndexes on the part whose test replaces it. Preserve all applicable requirements; approved Story criteria and planning checks are retained separately.",
                value => ValidateInventory(ExpandCorrections(value)), token, includeRejectedDraft: true);
            inventory = ExpandCorrections(edits);
        }
        else if (sources.Length <= 12)
        {
            inventory = await ReadPlanningPageAsync<OutcomeInventory>(generate, [.. taskMessages,
                new(ChatRole.User, "Provisional task graph (project data): " + JsonSerializer.Serialize(sources, PlanningJson))],
                "task outcome inventory", reviewPolicy + "\nReturn groups, one array per original task in its original order. Use [] for an unchanged ticket. To narrow a ticket that repeats a sibling, return just its own outcome.",
                ValidateInventory, token, includeRejectedDraft: true);
        }
        else
        {
            var messages = taskMessages.Where(m => m.Text?.StartsWith("Earlier provisional work for the same Story.") != true).ToList();
            messages.Add(new(ChatRole.User, "Revised task graph (project data): " + JsonSerializer.Serialize(
                sources.Select((task, sourceIndex) => new { sourceIndex, task }), PlanningJson)));
            OutcomeInventory Expand(OutcomeEdits edits)
            {
                var groups = sources.Select(_ => (IReadOnlyList<OutcomePart>)Array.Empty<OutcomePart>()).ToArray();
                foreach (var split in edits.Splits)
                {
                    if (split is null || split.SourceIndex < 0 || split.SourceIndex >= groups.Length ||
                        groups[split.SourceIndex].Count != 0 || split.Parts is not { Count: > 0 })
                        throw new InvalidOperationException("Each split needs a distinct supplied sourceIndex and one narrowed outcome or multiple split parts.");
                    groups[split.SourceIndex] = split.Parts;
                }
                return new(groups);
            }
            var edits = await ReadPlanningPageAsync<OutcomeEdits>(generate, messages, "task outcome edits",
                reviewPolicy + "\nReturn only splits [{sourceIndex,parts}]. A single part narrows a ticket that repeats a sibling. Omit unchanged tasks. Use splits:[] when the reviewed tickets each have one outcome. " +
                "Preserve sound boundaries from the previous review. Most tickets in an already revised plan may need no edit.",
                value => ValidateInventory(Expand(value)), token, includeRejectedDraft: true);
            inventory = Expand(edits);
        }
        // Some models restate every focused ticket as a one-part group. Only a named overlap
        // warrants rewriting its brief and routing its dependencies again on the initial review.
        if (corrections == null)
            inventory = new(inventory.Groups.Select(g => Unchanged(g) ? Array.Empty<OutcomePart>() : g).ToArray());
        // A decision to keep the proposed boundaries says nothing about omitted inputs.
        if (sources.Length == 1 && inventory.Groups.All(g => g.Count == 0)) return original;

        var leaves = new List<(int Source, OutcomePart? Part)>();
        var checks = new List<SourceCheck>();
        for (int source = 0; source < sources.Length; source++)
        {
            var task = draft.Tasks[source];
            if (inventory.Groups[source].Count == 0) leaves.Add((source, null));
            else leaves.AddRange(inventory.Groups[source].Select(p => (source, (OutcomePart?)p)));
            var labels = task.StoryCriterionIndexes.Select(i => ("story", i))
                .Concat(task.AdditionalCriteria.Select((_, i) => ("additional", i)))
                .Concat(task.PlanningCheckIndexes.Select(i => ("planning", i))).ToArray();
            for (int i = 0; i < labels.Length; i++)
            {
                var (kind, index) = labels[i];
                if (kind == "additional" && corrections?.ContainsKey(source) == true &&
                    (inventory.Groups[source].Any(p => p.ReplacedAdditionalCriterionIndexes?.Contains(index) == true) ||
                     inventory.Groups[source].Count == 1 && reviewedDescriptions?[source] == task.AdditionalCriteria[index])) continue;
                var check = new SourceCheck(kind, source, index, original.Items[source].AcceptanceCriteria[i], task.InteractionCriteria.Contains(i));
                // One owner of evidence suffices for a shared Story criterion.
                int existing = kind == "story" && corrections is null ? checks.FindIndex(c => c.Kind == kind && c.Index == index) : -1;
                if (existing < 0) checks.Add(check);
                else if (check.Interactive && !checks[existing].Interactive) checks[existing] = check;
            }
        }

        var replacements = leaves.Select((leaf, index) => (leaf.Source, index)).ToLookup(l => l.Source, l => l.index);
        var fixedInputs = leaves.Select(_ => new List<int>()).ToArray();
        var affected = new List<(int Consumer, int Input)>();
        for (int source = 0; source < sources.Length; source++)
        {
            foreach (var input in sources[source].EarlierTaskIndexes)
            {
                if (inventory.Groups[source].Count == 0 && inventory.Groups[input].Count == 0)
                    fixedInputs[replacements[source].Single()].Add(replacements[input].Single());
                else
                    affected.Add((source, input));
            }
        }
        var movableChecks = checks.Where(c => inventory.Groups[c.Source].Count > 0).ToArray();
        string BrowserMode(int leaf) => leaves[leaf].Part?.BrowserVerification ?? draft.Tasks[leaves[leaf].Source].BrowserVerification;
        int[] EvidenceOwners(SourceCheck check)
        {
            var siblings = replacements[check.Source].ToArray();
            var capable = siblings.Where(i => BrowserMode(i) != "none").ToArray();
            // If splitting removed the only observation mode, the chosen successor to the
            // original deliverable inherits its validated evidence requirement.
            return capable.Length == 0 ? siblings : capable;
        }
        var ledger = new { leaves = leaves.Select((l, index) => new { index, source = l.Source, reviewedKey = reviewedKeys?[l.Source], title = l.Part?.Title ?? sources[l.Source].Title,
            test = l.Part?.Test, existingInputs = fixedInputs[index], acceptance = sources[l.Source].checks, consumerScope = l.Part == null ? draft.Tasks[l.Source].Description : null,
            needsBrowserScenario = l.Part?.ObserveInteraction ?? (draft.Tasks[l.Source].InteractionCriteria.Count > 0), browserVerification = l.Part?.BrowserVerification ?? draft.Tasks[l.Source].BrowserVerification }),
            checks = movableChecks.Select((c, index) => new { index, c.Source, c.Text, c.Interactive,
                sourceEvidenceOwners = c.Interactive ? EvidenceOwners(c) : null }),
            corrections, affectedDependencies = affected.Select(edge => new { consumerSource = edge.Consumer, inputSource = edge.Input,
                consumers = replacements[edge.Consumer], inputs = replacements[edge.Input] }) };
        ProgressiveStoryIndex? accepted = null;
        await ReadPlanningPageAsync<OutcomeRouting>(generate, [new(ChatRole.User, JsonSerializer.Serialize(ledger, PlanningJson))],
            "outcome dependencies and evidence", """
            Wire the reviewed outcomes. Code carries forward all dependencies between untouched tickets. For each affectedDependencies row,
            select which listed consumer needs which listed input. Group these decisions in routes [{consumer, inputs}] using zero-based leaf indexes.
            Treat each leaf title and test as its output. For EVERY leaf, including unchanged leaves, ask whether its
            implementation and verification can succeed with only its existingInputs in an otherwise clean workspace.
            Add missing producers to routes even if neither ticket changed. Check shared entry points, interfaces, observed
            behavior and instructions that must describe delivered work. Never assume another ticket has already landed.
            A report or feasibility note that records several observations needs every feature it observes.
            Trace each conjunct in the verification scope back to the leaf that produces it, including split outputs.
            A necessary input may appear later in the list. Code orders the acyclic graph. Leave independent outputs parallel.
            Compare planned edits. Sharing a file alone never creates a dependency. Link a consumer to the
            earliest task providing a required interface, entry point or test adapter. Keep unrelated
            registration and feature evidence independently extensible.
            Read the consumer's scope and its verification needs. The SDK supplies the shared scenario runner.
            Link consumers to the project adapter and runnable shell they actually use. Standalone fixture proof needs no site shell.
            Omit empty rows and edges already listed under existingInputs. Return routes:[] when no additions are needed. Use the earliest sufficient output. A controlled-input test can exercise an input handler before any menu exists.
            Return checkOwners: one leaf index per supplied check, in check order.
            Put each compound check on the downstream result that can verify the integrated prior work. Verification does not reassign
            its prerequisites' implementation to that ticket. For a document revision, a requirement on the accumulated
            document can be verified by reading earlier sections. Assign authorship of each section once. A named
            downstream consumer or an excluded sibling is not an input unless it supplies something this leaf needs. For interactive checks, choose a sourceEvidenceOwners index
            or a downstream verifier with the required browser mode. A split successor can inherit its source's observation mode.
            """ + (corrections == null ? "" : " Apply the supplied Producer corrections to these routes. A corrected ticket can require a later-listed output. Use its supplied index and keep dependencies acyclic. The platform orders tickets for execution. If a correction makes an old input unnecessary for a returned consumer, omit that edge and report it in obsoleteInputs [{consumerSource,inputSource,reason}]. Use the source numbers from affectedDependencies. Keep other required relations. Use reviewedKey to interpret the Producer's ticket references."), routing => {
                if (routing.CheckOwners.Count != movableChecks.Length ||
                    routing.CheckOwners.Any(i => i < 0 || i >= leaves.Count))
                    throw new InvalidOperationException($"Return {movableChecks.Length} valid checkOwners for the supplied checks.");
                var inputsByLeaf = fixedInputs.Select(inputs => inputs.ToList()).ToArray();
                var routed = new HashSet<int>();
                foreach (var route in routing.Routes)
                {
                    if (route is null || route.Consumer < 0 || route.Consumer >= leaves.Count || !routed.Add(route.Consumer) ||
                        route.Inputs is not { Count: > 0 } || route.Inputs.Distinct().Count() != route.Inputs.Count ||
                        route.Inputs.Any(j => j < 0 || j >= leaves.Count || j == route.Consumer))
                        throw new InvalidOperationException("Use one row per consumer with distinct valid inputs other than itself.");
                    inputsByLeaf[route.Consumer].AddRange(route.Inputs.Except(fixedInputs[route.Consumer]));
                }
                var owners = new Dictionary<SourceCheck, int>();
                foreach (var (check, suggested) in movableChecks.Zip(routing.CheckOwners))
                {
                    var owner = suggested;
                    if (check.Interactive && BrowserMode(owner) == "none")
                    {
                        var candidates = EvidenceOwners(check);
                        if (candidates.Length == 1) owner = candidates[0];
                        else if (!candidates.Contains(owner))
                            throw new InvalidOperationException($"For interactive check '{check.Text}', select a source evidence owner [{string.Join(", ", candidates)}] or a downstream browser-capable verifier.");
                    }
                    owners.Add(check, owner);
                }
                var tasks = new List<StoryTaskDraft>();
                var order = DependencyOrder(inputsByLeaf);
                var position = new int[leaves.Count];
                var ancestors = new HashSet<int>[leaves.Count];
                foreach (var i in order)
                {
                    var inputs = inputsByLeaf[i];
                    position[i] = tasks.Count;
                    ancestors[i] = inputs.Concat(inputs.SelectMany(j => ancestors[j])).ToHashSet();
                    var (source, part) = leaves[i];
                    var parent = draft.Tasks[source];
                    var owned = checks.Where(c => owners.TryGetValue(c, out var owner) ? owner == i : c.Source == source).ToArray();
                    // A moved check can land on a verifier that already owns the same Story criterion.
                    // Keep the verifier's existing order and the strongest observation requirement.
                    var story = owned.Where(c => c.Kind == "story")
                        .OrderBy(c => part is null && c.Source != source)
                        .GroupBy(c => c.Index)
                        .Select(group => group.First() with { Interactive = group.Any(c => c.Interactive) })
                        .ToArray();
                    var extra = owned.Where(c => c.Kind == "additional").ToArray();
                    var planning = owned.Where(c => c.Kind == "planning").ToArray();
                    string[] test = part == null || owned.Any(c => c.Text == part.Test) ? [] : [part.Test];
                    bool Interactive(SourceCheck check) => check.Interactive || part is { ObserveInteraction: true } && check.Text == part.Test;
                    var live = story.Select(Interactive).Concat(test.Select(_ => part!.ObserveInteraction))
                        .Concat(extra.Concat(planning).Select(Interactive)).ToArray();
                    var browser = part?.BrowserVerification ?? parent.BrowserVerification;
                    if (browser == "none" && owned.Any(c => c.Interactive))
                        browser = parent.BrowserVerification;
                    tasks.Add(parent with { Title = part?.Title ?? parent.Title, Description = part?.Test ?? parent.Description,
                        AccountableRoleKey = corrections?.ContainsKey(source) == true && part?.AccountableRoleKey is { } role ? role : parent.AccountableRoleKey,
                        EarlierTaskIndexes = inputs.Select(j => position[j]).ToArray(), StoryCriterionIndexes = story.Select(c => c.Index).ToArray(),
                        AdditionalCriteria = [..test, ..extra.Select(c => c.Text)], PlanningCheckIndexes = planning.Select(c => c.Index).ToArray(),
                        InteractionCriteria = Enumerable.Range(0, live.Length).Where(j => live[j]).ToArray(), BrowserVerification = browser });
                }
                var obsolete = new HashSet<(int Consumer, int Input)>();
                foreach (var retired in routing.ObsoleteInputs ?? [])
                {
                    if (retired == null || string.IsNullOrWhiteSpace(retired.Reason) || corrections?.ContainsKey(retired.ConsumerSource) != true ||
                        !affected.Contains((retired.ConsumerSource, retired.InputSource)) || !obsolete.Add((retired.ConsumerSource, retired.InputSource)) ||
                        replacements[retired.ConsumerSource].Any(i => inputsByLeaf[i].Any(j => leaves[j].Source == retired.InputSource)))
                        throw new InvalidOperationException("Only retire an existing direct input of a returned consumer, once, with a reason and no replacement edge to that input.");
                }
                var missing = affected.Where(edge => !obsolete.Contains(edge) && !replacements[edge.Consumer].Any(i =>
                    ancestors[i].Overlaps(replacements[edge.Input]))).ToList();
                if (missing.Count > 0)
                    throw new InvalidOperationException("Route the missing dependencies (consumer choices <- input choices): " +
                        string.Join("; ", missing.Select(edge => $"[{string.Join(",", replacements[edge.Consumer])}] <- [{string.Join(",", replacements[edge.Input])}]")));
                accepted = validate(new(tasks, draft.SetupTaskIndex is int setup ? position[leaves.FindIndex(l => l.Source == setup)] : null));
                mapSources?.Invoke(order.Select(i => leaves[i].Source).ToArray());
            }, token, includeRejectedDraft: true);
        return accepted!;
    }

    private static int[] DependencyOrder(IReadOnlyList<IReadOnlyList<int>> inputs)
    {
        var remaining = new SortedSet<int>(Enumerable.Range(0, inputs.Count));
        var order = new List<int>(inputs.Count);
        while (remaining.Count > 0)
        {
            var next = remaining.FirstOrDefault(i => !inputs[i].Any(remaining.Contains), -1);
            if (next < 0) throw new InvalidOperationException("The revised ticket dependencies contain a cycle.");
            remaining.Remove(next);
            order.Add(next);
        }
        return order.ToArray();
    }
}
