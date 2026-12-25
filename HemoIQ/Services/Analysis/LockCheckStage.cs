using HemoIQ.Models;

namespace HemoIQ.Services.Analysis;

/// <summary>
/// Stage 13. A run that stores its result refuses a specimen locked by a confirmed
/// identification (<see cref="RecordLockedException"/>). A preview run (no update) continues.
/// </summary>
public sealed class LockCheckStage : IAnalysisStage
{
    public string Name => "LockCheck";

    public string Execute(AnalysisContext context)
    {
        if (!context.UpdateDb) return "preview run; lock not checked";
        if (context.Database.IsSpecimenLocked(context.SpecimenId))
            throw new RecordLockedException(context.SpecimenId);
        return "specimen not locked";
    }
}
