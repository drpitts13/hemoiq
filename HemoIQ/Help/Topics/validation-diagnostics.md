# Validation report, self-test and diagnostics

## Validation report (IQ/OQ evidence)

**Tools > Validation Report…** (or `HemoIQ.exe --validation-report <folder>`) writes a new folder of installation and operational qualification evidence for the laboratory's validation file:

- **summary.html**: the readable summary with a review and signature table. Print it to PDF for the file.
- **evidence.json**: every section, machine-readable.
- **installed-files.csv**: the size and SHA-256 of every file in the program folder.
- **self-test.txt**: the built-in self-test.

The report checks:

- the program files against the installed-files list the release build puts in the program folder (missing, changed or extra files are reported; a developer build has no list);
- the release manifest and its signature, when `release-manifest.json` lies beside the program or is given with `--manifest <file>`;
- the built-in self-test (below);
- the environment (Windows, .NET, workstation);
- the laboratory database's schema version. The database is opened read-only, only to read that number; nothing in it is changed.

A report that fails names the failing check. It is evidence for the laboratory's review, which decides whether the installation is acceptable.

## Self-test

`HemoIQ.exe --self-test [file]` runs the built-in self-test without opening a window and exits with code 0 when it passes and 1 when it fails (the release pipeline runs it on the installed program). The self-test works in a scratch database in memory, never the laboratory's: it checks the embedded reference data, the database schema and audit chain, antigen case sensitivity, the grade ladder, known-answer cases from the antibody study, and the whole antibody study (449 scenarios, including batch 10's cases for false-negative rule-outs, masked combinations, rouleaux, passive anti-D, daratumumab and phenotyped adsorption) against the release baseline (the study gate's per-scenario baseline, embedded in the program). `--skip-study` leaves the study out (faster).

## Diagnostics bundle

**Help > Create Diagnostics Bundle…** saves a zip for support: the application logs, the settings with passwords, keys and connection strings removed, the database connection with the user name and password removed, the software, Windows and .NET versions and the database schema version. It never contains the database or any patient record.

## Application log

The log is written to the `logs` folder of the HemoIQ data folder, one file a day (a new file after 5 MB), keeping the last 30 files. Log entries never name a patient, MRN, accession number, date of birth or comment. **Log level** in Preferences sets how much is written: **Information** (the default), **Debug** (more detail, for support), **Warning** or **Error**. It is a setting of this workstation and is not transferred with the laboratory's preferences.
