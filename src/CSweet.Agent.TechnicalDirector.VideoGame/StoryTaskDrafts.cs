using CSweet.Agent.SDK;
using CSweet.Agent.SDK.VideoGame.Contracts;

namespace CSweet.Agent.TechnicalDirector.VideoGame;

public sealed partial class SpecialistAgent
{
    internal static void ValidateEvidenceOwners(IReadOnlyList<GameProposedWorkItemV1> items, IReadOnlyList<string> runnableCriteria)
    {
        foreach (var criterion in runnableCriteria)
            if (!items.Any(i => i.AcceptanceCriteria.Contains(criterion) &&
                i.WorkItemTypeKey is VideoGameWorkItemTypeKeys.Task or VideoGameWorkItemTypeKeys.Bug &&
                (RoleTaxonomy.CoreRoleKey(i.AccountableRoleKey) == "software-developer" ||
                 i.BrowserVerification is GameBrowserVerification.Canvas or GameBrowserVerification.Page)))
                throw new InvalidOperationException("Assign this execution check to a task that implements or verifies runnable behavior: " + criterion);
    }

    internal sealed record StoryTaskDrafts(IReadOnlyList<StoryTaskDraft> Tasks, int? SetupTaskIndex = null);
    internal sealed record StoryTaskDraft(string Title, string Description, string WorkItemTypeKey, string AccountableRoleKey,
        IReadOnlyList<string> RequiredSpecializationKeys, IReadOnlyList<string> PreferredSpecializationKeys,
        IReadOnlyList<int> StoryCriterionIndexes, IReadOnlyList<string> AdditionalCriteria,
        string BrowserVerification, IReadOnlyList<int> InteractionCriteria,
        IReadOnlyList<int> EarlierTaskIndexes, IReadOnlyList<int> PriorTaskIndexes)
    {
        public IReadOnlyList<int> TechnicalConstraintIndexes { get; init; } = [];
        public IReadOnlyList<int> PlanningCheckIndexes { get; init; } = [];
    }

    internal static readonly string[] ExecutableGameTypes = [VideoGameWorkItemTypeKeys.Task, VideoGameWorkItemTypeKeys.Bug,
        VideoGameWorkItemTypeKeys.ResearchSpike, VideoGameWorkItemTypeKeys.CreativeReview];

    internal static ProjectStack? PendingRunnableSetup(ProjectStack? stack, bool? deliversRunnableBuild,
        IReadOnlyList<GameProposedWorkItemV1> prior, IReadOnlyDictionary<string, string[]>? constraints = null) =>
        stack != null && deliversRunnableBuild != false && !prior.Any(item => item.AccountableRoleKey == VideoGameRoleKeys.Engineer &&
            (item.AcceptanceCriteria.Any(stack.IsSetupCriterion) || constraints?.GetValueOrDefault(item.ProposalKey)?.Contains(stack.SetupConstraint) == true)) ? stack : null;

    internal static ProgressiveStoryIndex BindStoryTasks(StoryTaskDrafts draft, GameProposedWorkItemV1 story,
        IReadOnlyList<GameProposedWorkItemV1> prior, ProjectStack? setup = null, IReadOnlyList<string>? technicalConstraints = null,
        IReadOnlyList<string>? planningChecks = null, bool useReviewedSetupChecks = false,
        IReadOnlyCollection<string>? requiredChecks = null)
    {
        if (draft.Tasks is not { Count: > 0 and <= 200 }) throw new InvalidOperationException("Supply one to 200 executable tasks.");
        string Key(int ordinal) => $"{story.ProposalKey}.task-{ordinal + 1}";
        var items = new List<GameProposedWorkItemV1>();
        var constraints = new Dictionary<string, string[]>(StringComparer.Ordinal);
        var catalog = technicalConstraints ?? [];
        var checks = planningChecks ?? [];
        var assignedChecks = new List<int>();
        var owners = story.AcceptanceCriteria.Select(_ => new List<string>()).ToArray();
        foreach (var task in draft.Tasks)
        {
            var ordinal = items.Count;
            if (task is null || !ExecutableGameTypes.Contains(task.WorkItemTypeKey))
                throw new InvalidOperationException($"Task {ordinal} needs an executable workItemTypeKey.");
            if (task.AdditionalCriteria is null || task.AdditionalCriteria.Any(string.IsNullOrWhiteSpace) ||
                task.RequiredSpecializationKeys is null || task.PreferredSpecializationKeys is null)
                throw new InvalidOperationException($"Task {ordinal} needs specialization and additional criteria arrays with valid entries.");
            ValidateIndexes(task.TechnicalConstraintIndexes, catalog.Count, ordinal, "technicalConstraintIndexes");
            constraints[Key(ordinal)] = task.TechnicalConstraintIndexes.Select(i => catalog[i]).ToArray();
            ValidateIndexes(task.StoryCriterionIndexes, owners.Length, ordinal, "storyCriterionIndexes");
            ValidateIndexes(task.EarlierTaskIndexes, ordinal, ordinal, "earlierTaskIndexes");
            ValidateIndexes(task.PriorTaskIndexes, prior.Count, ordinal, "priorTaskIndexes");
            ValidateIndexes(task.PlanningCheckIndexes, checks.Count, ordinal, "planningCheckIndexes");
            assignedChecks.AddRange(task.PlanningCheckIndexes);
            var criteria = task.StoryCriterionIndexes.Select(i => story.AcceptanceCriteria[i]).Concat(task.AdditionalCriteria)
                .Concat(task.PlanningCheckIndexes.Select(i => checks[i])).ToArray();
            ValidateIndexes(task.InteractionCriteria, criteria.Length, ordinal, "interactionCriteria");
            foreach (var i in task.StoryCriterionIndexes) owners[i].Add(Key(ordinal));
            items.Add(new(Key(ordinal), task.WorkItemTypeKey, task.Title, task.Description, criteria, task.AccountableRoleKey,
                task.RequiredSpecializationKeys, task.PreferredSpecializationKeys, ["work.execution.run"],
                task.EarlierTaskIndexes.Select(Key).Concat(task.PriorTaskIndexes.Select(i => prior[i].ProposalKey)).ToArray())
                { ParentProposalKey = story.ProposalKey, BrowserVerification = task.BrowserVerification, InteractionCriteria = task.InteractionCriteria });
        }
        if (assignedChecks.Distinct().Count() != assignedChecks.Count ||
            checks.Where((check, i) => !assignedChecks.Contains(i) && (requiredChecks is null || requiredChecks.Contains(check))).Any())
            throw new InvalidOperationException("Assign each required planning check exactly once and each optional check at most once.");
        if (setup is not null)
        {
            var engineers = items.Select((item, index) => (item, index)).Where(x =>
                x.item.AccountableRoleKey == VideoGameRoleKeys.Engineer && x.item.WorkItemTypeKey == VideoGameWorkItemTypeKeys.Task).ToArray();
            var owner = draft.SetupTaskIndex ?? (engineers.Length == 1 ? engineers[0].index : -1);
            if (owner < 0 || owner >= items.Count || items[owner].AccountableRoleKey != VideoGameRoleKeys.Engineer)
                throw new InvalidOperationException("Select the zero-based index of the game-engineer deliverable for runnable project setup in setupTaskIndex.");
            var item = items[owner];
            constraints[item.ProposalKey] = constraints[item.ProposalKey].Append(setup.DecisionSummary).Distinct(StringComparer.Ordinal).ToArray();
            // Runnable setup is Code work. Its routing comes from the selected deliverable's purpose.
            if (useReviewedSetupChecks && item.AcceptanceCriteria.Count > 0)
                constraints[item.ProposalKey] = constraints[item.ProposalKey].Append(setup.SetupConstraint).Distinct(StringComparer.Ordinal).ToArray();
            else
                item = item with { AcceptanceCriteria = item.AcceptanceCriteria.Append(setup.SetupCriterion).Distinct(StringComparer.Ordinal).ToArray() };
            items[owner] = item with { WorkItemTypeKey = VideoGameWorkItemTypeKeys.Task };
        }
        return new(items, [new("description", items.Select(i => i.ProposalKey).ToArray()),
            .. owners.Select((keys, i) => new ScopeCoverage("criterion-" + i, keys))]) { TaskConstraints = constraints };

        static void ValidateIndexes(IReadOnlyList<int>? values, int count, int ordinal, string field)
        {
            if (values is null || values.Distinct().Count() != values.Count || values.Any(i => i < 0 || i >= count))
                throw new InvalidOperationException($"Task {ordinal}: {field} needs unique indexes in the supplied range (count {count}); use [] for none.");
        }
    }
}
