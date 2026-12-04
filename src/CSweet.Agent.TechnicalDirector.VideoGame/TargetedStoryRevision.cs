using CSweet.Agent.SDK.VideoGame.Contracts;

namespace CSweet.Agent.TechnicalDirector.VideoGame;

public sealed partial class SpecialistAgent
{
    private sealed record ReviewedStory(ProgressiveStoryIndex Index, GameProposedWorkItemV1[] Briefs,
        IReadOnlyDictionary<string,string> Corrections);

    private static ReviewedStory RetireDuplicates(ReviewedStory prior, IReadOnlyDictionary<string,string> retired)
    {
        var byKey = prior.Index.Items.ToDictionary(t => t.ProposalKey);
        foreach (var (duplicate, survivor) in retired)
            if (!byKey.TryGetValue(duplicate, out var from) || !byKey.TryGetValue(survivor, out var to) ||
                retired.ContainsKey(survivor) || prior.Corrections.ContainsKey(duplicate) || from.WorkItemTypeKey != to.WorkItemTypeKey)
                throw new InvalidOperationException("Retire each duplicate into a surviving ticket of the same work type on the exact reviewed Story.");

        string Owner(string key) => retired.GetValueOrDefault(key, key);
        var items = new List<GameProposedWorkItemV1>();
        var rules = new Dictionary<string,string[]>();
        var families = prior.Index.Items.ToLookup(t => Owner(t.ProposalKey));
        foreach (var item in prior.Index.Items.Where(t => !retired.ContainsKey(t.ProposalKey)))
        {
            var family = families[item.ProposalKey].OrderByDescending(t => t.ProposalKey == item.ProposalKey).ToArray();
            var inputs = family.SelectMany(t => t.DependencyProposalKeys).Select(Owner).Where(k => k != item.ProposalKey).Distinct().ToArray();
            rules[item.ProposalKey] = family.SelectMany(t => prior.Index.TaskConstraints?.GetValueOrDefault(t.ProposalKey) ?? []).Distinct().ToArray();
            if (family.Length == 1)
            {
                items.Add(item with { DependencyProposalKeys = inputs });
                continue;
            }
            var criteria = family.SelectMany(t => t.AcceptanceCriteria).Distinct().ToArray();
            var observations = family.SelectMany(t => (t.InteractionCriteria ?? []).Select(i => t.AcceptanceCriteria[i])).ToHashSet();
            var modes = family.Select(t => t.BrowserVerification).ToHashSet();
            items.Add(item with { DependencyProposalKeys = inputs, AcceptanceCriteria = criteria,
                InteractionCriteria = Enumerable.Range(0, criteria.Length).Where(i => observations.Contains(criteria[i])).ToArray(),
                BrowserVerification = modes.Contains("canvas") ? "canvas" : modes.Contains("page") ? "page" : item.BrowserVerification,
                RequiredSpecializationKeys = family.SelectMany(t => t.RequiredSpecializationKeys).Distinct().ToArray(),
                PreferredSpecializationKeys = family.SelectMany(t => t.PreferredSpecializationKeys).Distinct().ToArray(),
                RequiredCapabilityKeys = family.SelectMany(t => t.RequiredCapabilityKeys).Distinct().ToArray() });
        }
        // Redirected inputs may now refer to a later survivor. Preserve stable source order among eligible tickets.
        var ordered = new List<GameProposedWorkItemV1>();
        var pending = items.Select(t => t.ProposalKey).ToHashSet();
        while (pending.Count > 0)
        {
            var next = items.FirstOrDefault(t => pending.Contains(t.ProposalKey) && !t.DependencyProposalKeys.Any(pending.Contains))
                ?? throw new InvalidOperationException("Retiring these tickets would introduce a dependency cycle.");
            ordered.Add(next);
            pending.Remove(next.ProposalKey);
        }
        var index = prior.Index with { Items = ordered, TaskConstraints = rules,
            RetiredKeys = (prior.Index.RetiredKeys ?? []).Concat(retired.Keys).Distinct().Order().ToArray(),
            Coverage = prior.Index.Coverage.Select(c => c with { ProposalKeys = c.ProposalKeys.Select(Owner).Distinct().ToArray() }).ToArray() };
        var briefs = prior.Briefs.ToDictionary(t => t.ProposalKey);
        return prior with { Index = index, Briefs = ordered.Select(t => briefs[t.ProposalKey]).ToArray() };
    }

    private static StoryTaskDrafts RestoreStoryDraft(ReviewedStory previous, GameProposedWorkItemV1 story,
        IReadOnlyList<GameProposedWorkItemV1> prior, IReadOnlyList<string> catalog, IReadOnlyList<string> planningChecks, ProjectStack? setup)
    {
        var items = previous.Index.Items;
        var keys = items.Select((t, i) => (t.ProposalKey, i)).ToDictionary(t => t.ProposalKey, t => t.i);
        var priorKeys = prior.Select((t, i) => (t.ProposalKey, i)).ToDictionary(t => t.ProposalKey, t => t.i);
        var tasks = new List<StoryTaskDraft>();
        int? setupOwner = null;
        foreach (var item in items)
        {
            var edited = previous.Corrections.ContainsKey(item.ProposalKey);
            var storyIndexes = story.AcceptanceCriteria.Select((c, i) => (c, i)).Where(x => item.AcceptanceCriteria.Contains(x.c)).ToArray();
            var checks = planningChecks.Select((c, i) => (c, i)).Where(x => item.AcceptanceCriteria.Contains(x.c)).ToArray();
            if (setup != null && (item.AcceptanceCriteria.Any(setup.IsSetupCriterion) ||
                previous.Index.TaskConstraints?.GetValueOrDefault(item.ProposalKey)?.Contains(setup.SetupConstraint) == true)) setupOwner ??= tasks.Count;
            var extra = item.AcceptanceCriteria.Except(storyIndexes.Select(x => x.c)).Except(checks.Select(x => x.c))
                .Where(c => setup?.IsSetupCriterion(c) != true).ToArray();
            var interactive = (item.InteractionCriteria ?? []).Select(i => item.AcceptanceCriteria[i]).ToHashSet();
            var ordered = storyIndexes.Select(x => x.c).Concat(extra).Concat(checks.Select(x => x.c));
            var rules = previous.Index.TaskConstraints?.GetValueOrDefault(item.ProposalKey) ?? [];
            tasks.Add(new(item.Title, edited ? previous.Briefs[tasks.Count].Description : item.Description,
                item.WorkItemTypeKey, item.AccountableRoleKey, item.RequiredSpecializationKeys, item.PreferredSpecializationKeys,
                storyIndexes.Select(x => x.i).ToArray(), extra, item.BrowserVerification ?? "none",
                ordered.Select((c,i) => (c,i)).Where(x => interactive.Contains(x.c)).Select(x => x.i).ToArray(),
                item.DependencyProposalKeys.Where(keys.ContainsKey).Select(k => keys[k]).ToArray(),
                item.DependencyProposalKeys.Where(k => !keys.ContainsKey(k)).Select(k => priorKeys.TryGetValue(k, out var index) ? index :
                    throw new InvalidOperationException("A retained dependency is outside the current Story inputs.")).ToArray())
            {
                PlanningCheckIndexes = checks.Select(x => x.i).ToArray(),
                TechnicalConstraintIndexes = catalog.Select((c,i) => (c,i)).Where(x => rules.Contains(x.c)).Select(x => x.i).ToArray()
            });
        }
        return new(tasks, setupOwner);
    }

    private static ProgressiveStoryIndex RetainReviewedKeys(ProgressiveStoryIndex revised, ReviewedStory prior,
        IReadOnlyList<int> sources, GameProposedWorkItemV1 story, ProjectStack? setup)
    {
        var issued = prior.Index.Items.Select(t => t.ProposalKey).Concat(prior.Index.RetiredKeys ?? []).ToHashSet();
        var names = new Dictionary<string,string>();
        var used = new HashSet<int>();
        int sequence = prior.Index.Items.Count;
        for (var i = 0; i < revised.Items.Count; i++)
        {
            var key = prior.Index.Items[sources[i]].ProposalKey;
            if (!used.Add(sources[i]))
                do { key = $"{story.ProposalKey}.task-{++sequence}"; } while (!issued.Add(key));
            names.Add(revised.Items[i].ProposalKey, key);
        }
        var items = revised.Items.Select((item,i) => {
            var old = prior.Index.Items[sources[i]];
            var dependencies = item.DependencyProposalKeys.Select(k => names.GetValueOrDefault(k, k)).ToArray();
            if (prior.Corrections.ContainsKey(old.ProposalKey))
                return item with { ProposalKey = names[item.ProposalKey], DependencyProposalKeys = dependencies };
            var hasSetup = setup != null && old.AcceptanceCriteria.Any(setup.IsSetupCriterion);
            var additional = item.AcceptanceCriteria.Except(old.AcceptanceCriteria).Where(c => !hasSetup || c != setup!.SetupCriterion).ToArray();
            var criteria = old.AcceptanceCriteria.Concat(additional).ToArray();
            var observed = (item.InteractionCriteria ?? []).Select(n => item.AcceptanceCriteria[n]).ToHashSet();
            return old with { DependencyProposalKeys = dependencies, AcceptanceCriteria = criteria,
                InteractionCriteria = (old.InteractionCriteria ?? []).Concat(criteria.Select((c,n) => (c,n))
                    .Where(x => observed.Contains(x.c)).Select(x => x.n)).Distinct().Order().ToArray() };
        }).ToArray();
        string[] ConstraintsFor(int index)
        {
            var original = prior.Index.TaskConstraints?.GetValueOrDefault(prior.Index.Items[sources[index]].ProposalKey) ?? [];
            if (setup is null) return original;
            var updated = revised.TaskConstraints?.GetValueOrDefault(revised.Items[index].ProposalKey) ?? [];
            return updated.Contains(setup.SetupConstraint) ? original.Append(setup.SetupConstraint).Distinct().ToArray()
                : original.Where(rule => rule != setup.SetupConstraint).ToArray();
        }
        return revised with { Items = items, RetiredKeys = prior.Index.RetiredKeys,
            TaskConstraints = revised.Items.Select((t,i) => (t,i)).ToDictionary(x => items[x.i].ProposalKey,
                x => ConstraintsFor(x.i)),
            Coverage = revised.Coverage.Select(c => c with { ProposalKeys = c.ProposalKeys.Select(k => names[k]).ToArray() }).ToArray() };
    }

    private static bool CanReuseBrief(GameProposedWorkItemV1 current, GameProposedWorkItemV1 prior) =>
        current.Title == prior.Title && current.AccountableRoleKey == prior.AccountableRoleKey &&
        current.AcceptanceCriteria.SequenceEqual(prior.AcceptanceCriteria) &&
        current.DependencyProposalKeys.ToHashSet().SetEquals(prior.DependencyProposalKeys) &&
        (current.InteractionCriteria ?? []).SequenceEqual(prior.InteractionCriteria ?? []);
}
