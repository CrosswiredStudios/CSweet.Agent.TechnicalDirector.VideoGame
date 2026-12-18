using CSweet.Agent.SDK;
using CSweet.WorkManagement.Contracts;

namespace CSweet.Agent.TechnicalDirector.VideoGame;

public sealed partial class SpecialistAgent
{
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
