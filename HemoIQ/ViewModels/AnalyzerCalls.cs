using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.ViewModels
{
    /// <summary>
    /// Calls into <see cref="AntibodyAnalyzer"/> from the screens. The analyzer keeps working state
    /// for the analysis in progress in instance fields, so one instance must never analyze on two
    /// threads at once; now that analysis runs in the background (Save &amp; Analyze, Run Analysis)
    /// while the UI thread may reload a previous analysis, every screen call goes through here and
    /// takes the analyzer's lock. The database has its own lock (<see cref="Data.DatabaseService"/>).
    /// </summary>
    internal static class AnalyzerCalls
    {
        public static AnalysisResult Analyze(AntibodyAnalyzer analyzer, string specimenId, bool updateDb = true)
        {
            lock (analyzer)
                return analyzer.AnalyzeSpecimen(specimenId, updateDb);
        }

        public static TResult Run<TResult>(AntibodyAnalyzer analyzer, System.Func<AntibodyAnalyzer, TResult> call)
        {
            lock (analyzer)
                return call(analyzer);
        }
    }
}
