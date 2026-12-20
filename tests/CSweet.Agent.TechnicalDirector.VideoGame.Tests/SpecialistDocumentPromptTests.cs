using CrosswiredStudios.VideoGame.AgentKit;

namespace CSweet.Agent.TechnicalDirector.VideoGame.Tests;

public sealed class SpecialistDocumentPromptTests
{
    [Fact]
    public void AssignmentControlsStructureAndRetainsEvidenceBoundary()
    {
        var prompt = SpecialistDocumentPrompt.Create("Own engine feasibility.", "game-technical-director");
        Assert.DoesNotContain("## ", prompt);
        Assert.Contains("requested structure", prompt);
        Assert.Contains("game-technical-director accountability", prompt);
        Assert.Contains("unless the supplied evidence proves it", prompt);
        Assert.Contains("a written plan alone does not satisfy execution criteria", prompt);
    }
}
