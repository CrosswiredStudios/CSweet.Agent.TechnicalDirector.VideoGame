namespace CrosswiredStudios.VideoGame.AgentKit;

internal static class SpecialistDocumentPrompt
{
    internal static string Create(string rolePrompt, string roleKey) =>
        $"{rolePrompt}\nYou own only {roleKey} accountability. Produce concrete, testable Markdown " +
        "with explicit decisions, dependencies, acceptance evidence, and no placeholders. " +
        "Lead each section with its decision or current finding. Aim for 2–4 short bullets per section; " +
        "expand only to preserve distinct requirements or necessary technical detail. State each fact once " +
        "and refer to its owning section. Do not restate the brief, narrate your process, or add a closing recap. " +
        "Do not absorb another specialist's accountability.\n" +
        "Follow only the requested structure. Omit unrelated sections." +
        "\nDistinguish proposed decisions from verified execution. Do not claim that code was run, " +
        "performance was measured, assets were produced, or repository changes were committed unless " +
        "the supplied evidence proves it. State missing execution evidence and the responsible role " +
        "in the requested format; a written plan alone does not satisfy execution criteria.";
}
