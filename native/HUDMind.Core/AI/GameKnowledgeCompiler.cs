using HUDMind.Core.Models;

namespace HUDMind.Core.AI;

/// <summary>
/// Compiles concise, context-aware tactical rules, drills, and game playbooks from each profile's
/// knowledge base using <see cref="TacticalRagIndex"/> (BM25 + phase/role/rank tags) so the AI
/// receives surgical game expertise rather than generic boilerplate.
/// </summary>
public static class GameKnowledgeCompiler
{
    public static string CompileForPlay(
        GameProfile? profile,
        string? coachMode,
        string? phaseHint = null,
        int maxChars = 640,
        string? roleTag = null,
        string? skillTier = null,
        string? liveContext = null)
    {
        if (profile is null)
            return string.Empty;

        bool isTraining = string.Equals(coachMode, "training", StringComparison.OrdinalIgnoreCase) ||
                          string.Equals(phaseHint, "TRAINING", StringComparison.OrdinalIgnoreCase) ||
                          string.Equals(phaseHint, "FREEPLAY", StringComparison.OrdinalIgnoreCase);

        bool isSolo1v1 = !string.IsNullOrWhiteSpace(roleTag) &&
            roleTag.Contains("1v1", StringComparison.OrdinalIgnoreCase);

        string baseTerms = isTraining
            ? "entrenamiento training freeplay mecánicas aerial dribbling flick flip reset recovery crosshair burst drill"
            : string.Equals(phaseHint, "REPLAY_GOAL", StringComparison.OrdinalIgnoreCase)
                ? "replay gol causa raíz double commit backpost shadow defense boost kickoff ajuste"
                : string.Equals(phaseHint, "OVERTIME", StringComparison.OrdinalIgnoreCase)
                    ? "overtime muerte súbita cero overcommits defensa segura boost mini-pads último hombre"
                    : isSolo1v1
                        ? "1v1 duelo spacing shadow fake challenge posesión boost control flick"
                        : "predictivo anticipar rotación boost radar economía último hombre segundo palo timing";

        var rag = TacticalRagIndex.ForProfile(profile);
        var query = new TacticalRagQuery(
            QueryText: baseTerms,
            Phase: phaseHint,
            Role: roleTag,
            SkillTier: skillTier,
            CoachMode: coachMode,
            ExtraContext: liveContext);

        return rag.RetrieveBestContext(query, maxChars: maxChars, maxChunks: 3);
    }

    public static string CompileForQuestion(
        GameProfile? profile,
        string userQuestion,
        int maxChars = 900,
        string? roleTag = null,
        string? skillTier = null,
        string? phaseHint = null)
    {
        if (profile is null)
            return string.Empty;

        var rag = TacticalRagIndex.ForProfile(profile);
        var query = new TacticalRagQuery(
            QueryText: userQuestion,
            Phase: phaseHint,
            Role: roleTag,
            SkillTier: skillTier);

        return rag.RetrieveBestContext(query, maxChars: maxChars, maxChunks: 4);
    }

    public static string CompileForPostMatch(
        GameProfile? profile,
        string sessionDigest,
        string? roleTag = null,
        string? skillTier = null,
        int maxChars = 960)
    {
        if (profile is null)
            return string.Empty;

        var rag = TacticalRagIndex.ForProfile(profile);
        var query = new TacticalRagQuery(
            QueryText: $"post-match drill entrenamiento hábito mejora {sessionDigest}",
            Phase: "POST_MATCH",
            Role: roleTag,
            SkillTier: skillTier,
            ExtraContext: sessionDigest);

        return rag.RetrieveBestContext(query, maxChars: maxChars, maxChunks: 4);
    }
}
