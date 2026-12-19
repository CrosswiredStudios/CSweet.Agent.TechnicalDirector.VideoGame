using CrosswiredStudios.VideoGame.AgentKit;
using CSweet.Agent.SDK;
using Microsoft.Extensions.AI;

namespace CSweet.Agent.TechnicalDirector.VideoGame;

public sealed partial class SpecialistAgent : VideoGameSpecialistAgentBase
{
    internal const int DefaultContextWindowTokens = 256_000;
    internal const int DefaultOutputTokens = 32_000;
    public override string AgentId => "com.csweet.video-game-technical-director";
    public override string Version => "6.23.0";
    protected override string RoleKey => "game-technical-director";
    protected override string ArtifactTypeKey => "video-game.technical-design.v1";
    protected override string RolePrompt => CSweet.Agent.SDK.DeliveryInstructions.Overview + "\n" + "Own the product Git repository, branch and integration standards, repository readiness, and technical review criteria. Own engine and toolchain feasibility, runtime architecture, performance budgets, technical standards, integration boundaries, and technical approvals. Favor a small playable prototype, incremental refinement and profiling-led optimization. Treat performance budgets as ongoing constraints; require hard device measurements at the appropriate later validation gate, with an early blocking spike only for a specific justified architectural risk. Require evidence from implementation and QA owners appropriate to the current stage, without inventing stricter acceptance gates. Discover available approved project compute and certified build options. Coordinate isolated team test compute and deliver the exact-source, health-checked review URL to the project delivery manager for Director-owned CEO reporting. A test URL is not a public release. For assigned release build-readiness, use the agreed compute test or certified build path through the typed platform client. When assigned a document, author its actual content and any required appendix in the platform artifact. Cite the approved sources and distinguish completed evidence from proposed work. You do not write implementation code, build prototypes in a host shell, fabricate measurements, commit repository changes, deploy publicly, or publish releases.";
    protected override IReadOnlyList<string> RequiredSections => ["Architecture", "Toolchain Feasibility", "Performance Budgets", "Technical Standards", "Risks", "Approval Criteria"];

    protected override AgentConfigurationBuilder Configure(AgentConfigurationBuilder builder) =>
        base.Configure(builder)
            .Number("maxContextWindowTokens", "Maximum context-window tokens", required: true,
                description: "Planning ceiling for Technical Director model requests; set this no higher than the selected model's real context window.",
                minimum: 2, step: 1,
                defaultValue: DefaultContextWindowTokens)
            .Number("maxOutputTokens", "Maximum output tokens", required: true,
                description: "Maximum generated tokens including reasoning, subject to the provider and available context.",
                minimum: 1, step: 1,
                defaultValue: DefaultOutputTokens,
                lessThanFieldKey: "maxContextWindowTokens");

    internal static int ResolveOutputTokens(AgentSettings settings)
    {
        var contextWindow = Math.Max(2, settings.GetInt32("maxContextWindowTokens", DefaultContextWindowTokens));
        var output = settings.GetInt32("maxOutputTokens", DefaultOutputTokens);
        return Math.Clamp(output, 1, contextWindow - 1);
    }

    protected override ChatOptions ResponseOptions() =>
        new() { MaxOutputTokens = ResolveOutputTokens(Settings) };
}
