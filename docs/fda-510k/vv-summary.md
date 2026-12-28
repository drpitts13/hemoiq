# Verification and validation summary (starter)

## Level of concern / documentation

Planned as Enhanced documentation / IEC 62304 Class C because incorrect identification can contribute to transfusion harm. This repository contains starter evidence, not a complete premarket package.

## Automated verification

`dotnet test HemoIQ.slnx` (or the test project) covers:

- Identification engine golden cases (`AntibodyAnalysisTests`, `AcsEvaluationTests`, scenario tests)
- Input validation and injection (`ValidationStressTests`, `HipaaSecurityTests`)
- Reports and UX (`ReportAccuracyTests`, `LabUxFeatureTests`)
- 510(k) software controls (`Fda510kControlTests`)
- The 416-scenario antibody study (`AntibodyStudyTests`; per-scenario baseline `HemoIQ/Validation/Study/study-baseline.txt`: 309 correct, 86 partial, 21 missed, no false rule-outs), also run inside the installed program by the built-in self-test (`HemoIQ.exe --self-test`, `Validation/SelfTest.cs`)
- Proficiency-survey records kept apart from clinical data and audited (`ProficiencyTestingTests`)
- No patient fields in application log calls (`LogPrivacyGuardTests`)

Further verification outside the default test run (round 2):

- **UI automation** (`HemoIQ.UiTests`, `Category=UiAutomation`, FlaUI): the bench workflow through the real user interface (create a specimen, attach a panel, enter grades, analyse, confirm, supervisor review) against a throwaway database started with `--ui-test`. CI job `ui-tests`.
- **Installer smoke test**: install silently, run the installed program's self-test and validation report, uninstall, check nothing is left. CI job `installer-smoke` (docs/RELEASING.md).
- **Performance budgets** (`PerformanceBudgetTests`, `Category=Performance`): 3-panel analysis under 1 s, Worklist of 50,000 specimens under 2 s, search under 500 ms. Run on pushes to main.
- **Mutation testing** of `HemoIQ/Services/Analysis` (Stryker.NET, weekly workflow; docs/MUTATION_TESTING.md).

## IQ/OQ evidence from the installed program

`HemoIQ.exe --validation-report <folder>` (Tools > Validation Report) writes an evidence bundle for the laboratory's installation and operational qualification: the version and SHA-256 of every installed file compared with the release's `installed-files.json`, the release-manifest and signature check, the built-in self-test (embedded data, schema and audit chain, known-answer cases and the antibody study, run against an in-memory database), the environment and the laboratory database's schema version (read-only), with a summary.html for review and signature. It is evidence for the laboratory's protocol, not a substitute for it.

## Validation remaining (residual)

- Formal protocol executed in the intended laboratory environment (IQ/OQ/PQ); the validation report supplies IQ/OQ evidence, and PQ remains the laboratory's
- Independent review of the DHF
- Clinical / analytical performance study versus predicate or reference method
- Cybersecurity penetration assessment beyond unit tests
