using CSweet.Agent.SDK;
using CSweet.Agent.SDK.VideoGame.Contracts;
using CSweet.WorkManagement.Contracts;

namespace CSweet.Agent.TechnicalDirector.VideoGame;

public sealed partial class SpecialistAgent
{
    private const string RepositorySetupPrefix = "Repository build prerequisite. ";
    private static bool NeedsWebBuild(GameProposedWorkItemV1 item) =>
        item.BrowserVerification is GameBrowserVerification.Canvas or GameBrowserVerification.Page &&
        RoleTaxonomy.CoreRoleKey(item.AccountableRoleKey) == "software-developer";

    // The task index is in dependency order. The first runnable implementation owns
    // the build proof. Standalone checks and documents can still be delivered first.
    internal static async Task<ProgressiveStoryIndex> BindRepositorySetupAsync(ProgressiveStoryIndex index,
        Guid project, AgentRuntimeContext context, CancellationToken token)
    {
        if (index.Items.FirstOrDefault(NeedsWebBuild) is not { } owner) return index;
        ProjectPipelineSnapshot snapshot;
        try { snapshot = await context.Platform.Pipelines.ReadAsync(project, token); }
        catch (PlatformCapabilityException error) when (error.Code is PlatformCapabilityErrorCode.Denied or PlatformCapabilityErrorCode.NotFound)
        { return index; }
        if (snapshot.WorkstreamId != project || snapshot.Readiness?.Status is "Ready" or "SourceOnly") return index;
        var active = snapshot.Definitions.Where(p => p.Status == "Active").ToArray();
        // A recipe selects the build mechanism. The first site still owns the runnable
        // setup that downstream consumers need. Carry that owner in repositorySetupTaskKey.
        const string useRecipe = "Use the selected project build recipe and supply its runnable site inputs. Verify the binding at dispatch.";
        var instruction = active switch
        {
            [{ Execution: not null, WebRoot: not null } site] =>
                $"Inspect the existing build. Supply or reuse {site.Execution.Path} for this site.",
            [{ Build: not null, WebRoot: not null }] => useRecipe,
            [] when snapshot.Definitions.Count == 0 && snapshot.PlannedBuild != null => useRecipe,
            [] => "Inspect the existing project and follow the build binding supplied at dispatch. If a repository declaration is required, provide or reuse it.",
            _ => null
        };
        if (instruction is null) return index;
        var constraints = new Dictionary<string, string[]>(index.TaskConstraints ?? new Dictionary<string, string[]>());
        constraints[owner.ProposalKey] = [.. constraints.GetValueOrDefault(owner.ProposalKey) ?? [],
            RepositorySetupPrefix + instruction + " Validate clean setup, checks, build and the launchable static-site output on the candidate."];
        return index with { TaskConstraints = constraints };
    }

    private static async Task<IReadOnlyList<string>> ReadProjectRequirementsAsync(
        Guid project, IEnumerable<string> existingCriteria, AgentRuntimeContext context, CancellationToken token)
    {
        try
        {
            var snapshot = await context.Platform.Pipelines.ReadAsync(project, token);
            if (snapshot.WorkstreamId != project) return [];
            var active = snapshot.Definitions.Where(p => p.Status == "Active").ToArray();
            var build = snapshot.Definitions.Count == 0 ? snapshot.PlannedBuild :
                active.Length == 1 ? active[0].Build : null;
            if (build is null) return [];

            var catalog = await context.Platform.ReadEligibleToolchainsAsync(new(
                RecipeKey: build.RecipeKey, TargetKeys: [build.TargetKey], RequiredOperations: ["build"]), token);
            var recipe = catalog.Where(a => a.Definition.Id == build.ToolchainDefinitionId &&
                    a.Eligibility.DefinitionId == build.ToolchainDefinitionId &&
                    a.Eligibility.ProviderInstallationId == build.ProviderInstallationId)
                .SelectMany(a => a.Definition.Recipes).FirstOrDefault(r => r.Key == build.RecipeKey &&
                    r.TargetKeys.Contains(build.TargetKey) && r.Operations.Contains("build"));
            if (recipe?.ProjectRequirements is not { Count: > 0 } requirements) return [];
            // Preserve the source through review, task splits, retained drafts and board publication.
            var covered = existingCriteria.ToHashSet(StringComparer.Ordinal);
            return requirements.Where(r => !covered.Contains(r))
                .Select(r => $"[Selected build recipe {recipe.Key} for {build.TargetKey}] {r}")
                .Where(r => !covered.Contains(r)).ToArray();
        }
        catch (PlatformCapabilityException error) when (error.Code is PlatformCapabilityErrorCode.Denied or PlatformCapabilityErrorCode.NotFound)
        {
            // Planning can proceed without a visible pipeline. Never guess requirements from a framework name.
            return [];
        }
    }
}
