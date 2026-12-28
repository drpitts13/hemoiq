using System;
using System.Collections.Generic;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.Data.Repositories
{
    /// <summary>
    /// Derived analysis output (suspected antibodies, rule-outs, snapshots) and whether a specimen's analysis is current.
    /// Implemented by <see cref="DatabaseService"/>; depend on this narrower interface when a class
    /// needs only this area.
    /// </summary>
    public interface IAnalysisRepository
    {
        void SetSpecimenLastAnalyzed(string specimenId);

        /// <summary>
        /// Why the specimen's last analysis is out of date, or null. See <see cref="Services.AnalysisCurrency"/>:
        /// grades saved after it, rules or Preferences changed after it (audit log), or this workstation's
        /// clinical Preferences differing from those saved with the analysis.
        /// </summary>
        string? AnalysisStaleText(string specimenId);

        /// <summary>
        /// True when an unconfirmed analysis was saved with clinical Preferences that differ from this
        /// workstation's current ones (for example another workstation's settings, or an unaudited change).
        /// </summary>
        bool SettingsDrifted(Specimen s);
        bool SettingsDrifted(Specimen s, LabSettings settings);

        bool IsSpecimenAnalysisStale(string specimenId);

        AnalysisStaleReason GetAnalysisStaleReason(string specimenId);

        Dictionary<string, string> GetLatestSnapshotSettingsBySpecimen();

        void AddSpecimenAntibody(string specimenId, string antibody, double probability);

        List<SpecimenAntibody> GetSpecimenAntibodies(string specimenId);

        void ClearSpecimenAntibodies(string specimenId);

        void AddSpecimenRuleout(string specimenId, string antibody, int count);

        List<SpecimenRuleout> GetSpecimenRuleouts(string specimenId);

        void ClearSpecimenRuleouts(string specimenId);

        void SaveAnalysisSnapshot(string specimenId, string softwareVersion, string settingsJson,
            string inputFingerprint, string? ruledOutJson, string? suspectedJson, string? acsJson,
            string? ruleEngineVersion = null, string? rulesJson = null, string? analyzedBy = null,
            string? absorptionJson = null, string? additionalTestingJson = null);

        /// <summary>All analysis runs for a specimen, oldest first (time, operator, engine version only).</summary>
        List<AnalysisSnapshot> GetAnalysisSnapshots(string specimenId);

        AnalysisSnapshot? GetLatestAnalysisSnapshot(string specimenId);
    }
}
