namespace HemoIQ.Services.Analysis;

/// <summary>
/// One step of the antibody identification pipeline. A stage reads the inputs and earlier
/// outputs on the <see cref="AnalysisContext"/>, adds its own outputs, and returns a short
/// summary for the stage trace. Stages run in the order of <see cref="AnalysisPipeline.Stages"/>.
/// </summary>
public interface IAnalysisStage
{
    /// <summary>Stable name shown in the stage trace and the architecture document.</summary>
    string Name { get; }

    /// <summary>Runs the stage and returns a one-line summary of its outputs.</summary>
    string Execute(AnalysisContext context);
}
