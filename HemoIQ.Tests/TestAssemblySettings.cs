// The application keeps process-wide static state: AppSettings.Current (rule-out counts,
// thresholds, ACS list), AccessControl.CurrentLogin, SessionAccess.Current and
// AppDataPaths.RootOverride. Tests change these, and the analyzer reads them, so two test
// classes running at the same time can see each other's settings. That made
// WarehouseAntigenTests.AnalyzeSpecimen_HomozygousDoaNegativeRulesOut fail intermittently
// while LabUxFeatureTests had DefaultMinRuleoutCount set to 3. Run test classes one at a
// time so every result depends only on its own test.
[assembly: Xunit.CollectionBehavior(DisableTestParallelization = true)]
