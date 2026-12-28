# Mutation testing (Stryker.NET)

Mutation testing (round 2, #49) changes the analysis engine in small ways (a `<` for a `<=`, a removed
condition, a negated `if`) and runs the unit tests against each changed copy. A change the tests notice is
*killed*; one they do not notice *survives*, which shows a rule the tests would not catch if it went wrong.
The mutation score is killed / (killed + survived).

## What is set up

- **Tool**: `dotnet-stryker` 5.2.0 in the local tool manifest `.config/dotnet-tools.json`
  (`dotnet tool restore` installs it). A development tool only; never part of the build or the installer.
- **Configuration**: `stryker-config.json` at the repository root.
  - Mutates `HemoIQ/Services/Analysis/**/*.cs` (the analysis pipeline and its stages) and nothing else.
  - Runs the HemoIQ.Tests unit tests with the filter
    `Category!=Network&Category!=SqlServer&Category!=UiAutomation&Category!=Performance&Category!=Study`
    (the 406-case study and the other slow categories are left out; the known-answer and stage tests stay in).
  - `coverage-analysis: perTest`, so each mutant runs only the tests that reach it.
  - Reports: HTML, JSON, Markdown and progress. Thresholds high 80, low 60, break 0 (the score never fails
    the run; it is a measure to watch, not a gate).
- **Workflow**: `.github/workflows/mutation.yml`, weekly (Sunday 03:41 UTC) and on demand
  (Actions > Mutation testing > Run workflow). It is not part of the pull-request CI. The Markdown summary goes
  in the job summary and the HTML report is kept as the `mutation-report` artifact.

## Running it locally

```powershell
dotnet tool restore
cd HemoIQ.Tests
dotnet stryker --config-file ../stryker-config.json --output ../StrykerOutput
```

It takes a long time (each of several thousand mutants is compiled and tested). Run it in the background, and
open `StrykerOutput/reports/mutation-report.html` when it finishes.

## Status and first score

The first local run (28 December 2026, Stryker.NET 5.2.0, .NET SDK 10.0.403) produced **no score**. Stryker could not
analyse `HemoIQ.csproj`: its simulated build (Buildalyzer design-time build) of the WPF application project
reports *no source files identified*, so Stryker stops with "Failed to analyze project builds". This is a known
limit of Stryker with WPF (`UseWPF`, markup-compiled) projects; the test project itself analyses correctly.

To get a score, either:

1. **Move the analysis engine into a class library** (recommended): `HemoIQ/Services/Analysis` and the models
   it uses into a plain `net8.0` library (for example `HemoIQ.Analysis`) referenced by the app and the tests.
   The library builds without WPF, Stryker can mutate it, and the engine's independence from the user interface
   becomes a compile-time fact. Then set `"project": "HemoIQ.Analysis.csproj"` in `stryker-config.json`.
2. Or try a later Stryker.NET release that analyses WPF projects, and update the version in
   `.config/dotnet-tools.json`.

Until then the weekly workflow will fail at the analysis step with the same message, which is the expected
signal that the score is not yet available. Record each score here with the date and Stryker version, and
investigate surviving mutants in the analysis stages listed in `docs/fda-510k/architecture.md`.

| Date | Stryker.NET | Mutants | Killed | Survived | Timeout | No coverage | Score |
|---|---|---|---|---|---|---|---|
| 2026-12-28 | 5.2.0 | n/a | n/a | n/a | n/a | n/a | not available (WPF project analysis failed) |
