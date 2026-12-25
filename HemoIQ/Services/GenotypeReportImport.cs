using System;
using System.Collections.Generic;
using System.Linq;
using HemoIQ.Data;
using HemoIQ.Models;

namespace HemoIQ.Services
{
    /// <summary>One row of a molecular genotyping report as read from the file.</summary>
    public sealed class GenotypeReportRow
    {
        public int LineNumber { get; init; }
        public string SampleId { get; init; } = string.Empty;
        public string Gene { get; init; } = string.Empty;
        public string Allele1 { get; init; } = string.Empty;
        public string Allele2 { get; init; } = string.Empty;
        public string ReportedPhenotype { get; init; } = string.Empty;
    }

    /// <summary>The parsed report: rows, and problems that stop the import.</summary>
    public sealed class GenotypeReport
    {
        public List<GenotypeReportRow> Rows { get; } = new();
        public List<string> Errors { get; } = new();
        public IReadOnlyList<string> SampleIds =>
            Rows.Select(r => r.SampleId).Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>One gene in the preview: alleles, the catalog prediction, and what disagrees.</summary>
    public sealed class GenotypePreviewLine
    {
        public string Gene { get; init; } = string.Empty;
        public string Alleles { get; init; } = string.Empty;
        public string Predicted { get; init; } = string.Empty;
        public string Reported { get; init; } = string.Empty;
        public List<string> UnknownAlleles { get; } = new();
        public List<string> Conflicts { get; } = new();
        public string Status => UnknownAlleles.Count > 0 ? "Unknown allele"
            : Conflicts.Count > 0 ? "Conflict"
            : string.IsNullOrEmpty(Predicted) ? "No prediction"
            : "OK";
        public string Detail => string.Join(" ", UnknownAlleles.Select(a => $"{a} is not in the ISBT allele catalog.").Concat(Conflicts));
    }

    /// <summary>The preview for one sample matched to one patient. Nothing is written until confirmed.</summary>
    public sealed class GenotypeImportPreview
    {
        public string SampleId { get; init; } = string.Empty;
        public string Mrn { get; init; } = string.Empty;
        public string PatientDisplay { get; init; } = string.Empty;
        public bool PatientFound { get; init; }
        /// <summary>True when the sample id is the MRN itself; otherwise the user must confirm the match.</summary>
        public bool SampleIdIsMrn { get; init; }
        public List<GenotypePreviewLine> Lines { get; } = new();
        public List<string> Errors { get; } = new();
        public List<PatientGenotypeEntry> Entries { get; } = new();

        public int UnknownCount => Lines.Count(l => l.UnknownAlleles.Count > 0);
        public int ConflictCount => Lines.Count(l => l.Conflicts.Count > 0);
        public bool CanImport => Errors.Count == 0 && PatientFound && Entries.Count > 0;

        public string MatchSentence => SampleIdIsMrn
            ? $"Sample {SampleId} is MRN {Mrn} ({PatientDisplay})."
            : $"Sample {SampleId} is not the MRN. Confirm that it belongs to MRN {Mrn} ({PatientDisplay}) before importing.";
    }

    /// <summary>
    /// Molecular genotype report import: parse a CSV or TSV export (one row per sample and gene, with
    /// columns such as Sample ID, Gene or System, Allele 1 and Allele 2 or a Genotype string, and Predicted
    /// Phenotype, in the style of common bead-array exports), validate it, preview it for one sample matched
    /// to a patient by MRN (unknown alleles and conflicts with the recorded serologic phenotype), and, after
    /// explicit confirmation, store it in one audited transaction (<see cref="DatabaseService.SavePatientGenotype"/>).
    /// The predicted antigens come from the ISBT allele catalog; they are evidence, not a serologic type.
    /// </summary>
    public static class GenotypeReportImport
    {
        private static readonly string[] SampleHeaders = { "sample id", "sampleid", "sample", "sample name", "specimen", "specimen id", "id" };
        private static readonly string[] GeneHeaders = { "gene", "system", "blood group", "blood group system", "locus" };
        private static readonly string[] Allele1Headers = { "allele 1", "allele1", "allele_1", "allele a" };
        private static readonly string[] Allele2Headers = { "allele 2", "allele2", "allele_2", "allele b" };
        private static readonly string[] GenotypeHeaders = { "genotype", "alleles", "predicted genotype" };
        private static readonly string[] PhenotypeHeaders = { "predicted phenotype", "phenotype", "predicted" };

        /// <summary>System names some exports use instead of the gene prefix.</summary>
        private static readonly Dictionary<string, string> SystemAliases = new(StringComparer.OrdinalIgnoreCase)
        {
            ["DUFFY"] = "FY", ["ACKR1"] = "FY", ["KIDD"] = "JK", ["SLC14A1"] = "JK", ["KELL"] = "KEL",
            ["MN"] = "GYPA", ["SS"] = "GYPB", ["DIEGO"] = "DI", ["SLC4A1"] = "DI", ["DOMBROCK"] = "DO", ["ART4"] = "DO",
            ["COLTON"] = "CO", ["AQP1"] = "CO", ["LUTHERAN"] = "LU", ["BCAM"] = "LU",
        };

        public static GenotypeReport Parse(string text)
        {
            var report = new GenotypeReport();
            var lines = (text ?? string.Empty).Replace("\r\n", "\n").Split('\n');
            var headerIndex = Array.FindIndex(lines, l => !string.IsNullOrWhiteSpace(l));
            if (headerIndex < 0)
            {
                report.Errors.Add("The file is empty.");
                return report;
            }
            var delimiter = lines[headerIndex].Contains('\t') ? '\t' : ',';
            var header = SplitLine(lines[headerIndex], delimiter).Select(h => h.Trim().ToLowerInvariant()).ToList();
            int Col(string[] names) => header.FindIndex(h => names.Contains(h));
            int sample = Col(SampleHeaders), gene = Col(GeneHeaders), a1 = Col(Allele1Headers), a2 = Col(Allele2Headers),
                genotype = Col(GenotypeHeaders), phenotype = Col(PhenotypeHeaders);
            if (sample < 0) report.Errors.Add("No sample id column (for example \"Sample ID\").");
            if (gene < 0) report.Errors.Add("No gene or system column (for example \"Gene\").");
            if (a1 < 0 && genotype < 0) report.Errors.Add("No allele columns (\"Allele 1\", \"Allele 2\") or genotype column.");
            if (report.Errors.Count > 0) return report;

            for (var i = headerIndex + 1; i < lines.Length; i++)
            {
                if (string.IsNullOrWhiteSpace(lines[i])) continue;
                var f = SplitLine(lines[i], delimiter);
                string Get(int c) => c >= 0 && c < f.Count ? f[c].Trim() : string.Empty;
                var lineNo = i + 1;
                string allele1, allele2;
                if (a1 >= 0 && Get(a1).Length > 0)
                {
                    allele1 = Get(a1);
                    allele2 = Get(a2);
                }
                else
                {
                    var parts = Get(genotype).Split('/', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length is < 1 or > 2)
                    {
                        report.Errors.Add($"Line {lineNo}: the genotype \"{Get(genotype)}\" is not one allele or two alleles separated by /.");
                        continue;
                    }
                    allele1 = parts[0];
                    allele2 = parts.Length > 1 ? parts[1] : string.Empty;
                }
                var geneName = NormalizeGene(Get(gene), allele1);
                if (Get(sample).Length == 0) { report.Errors.Add($"Line {lineNo}: no sample id."); continue; }
                if (geneName.Length == 0) { report.Errors.Add($"Line {lineNo}: no gene."); continue; }
                if (allele1.Length == 0) { report.Errors.Add($"Line {lineNo}: no allele."); continue; }
                report.Rows.Add(new GenotypeReportRow
                {
                    LineNumber = lineNo,
                    SampleId = Get(sample),
                    Gene = geneName,
                    Allele1 = WithPrefix(geneName, allele1),
                    Allele2 = allele2.Length == 0 ? string.Empty : WithPrefix(geneName, allele2),
                    ReportedPhenotype = Get(phenotype),
                });
            }
            if (report.Rows.Count == 0 && report.Errors.Count == 0) report.Errors.Add("The file has no data rows.");
            return report;
        }

        /// <summary>
        /// The preview for one sample and one MRN: catalog predictions, unknown alleles, and conflicts with the
        /// recorded serologic phenotype (the newest specimen of the MRN that has one) and with the phenotype
        /// printed in the report. Reads the database; writes nothing.
        /// </summary>
        public static GenotypeImportPreview Preview(GenotypeReport report, string sampleId, string mrn, DatabaseService db,
            IsbtAlleleCatalog? catalog = null)
        {
            catalog ??= IsbtAlleleCatalog.Default;
            var key = PatientHistory.NormalizeMrn(mrn) ?? string.Empty;
            var patient = db.GetPatient(key);
            var specimens = key.Length == 0 ? new List<Specimen>() : db.GetSpecimensByMrn(key);
            var display = patient?.Display ?? (specimens.Count > 0 ? $"{specimens.Count} specimen(s), no patient record" : "not found");
            var preview = new GenotypeImportPreview
            {
                SampleId = sampleId,
                Mrn = key,
                PatientDisplay = display,
                PatientFound = patient != null || specimens.Count > 0,
                SampleIdIsMrn = string.Equals(PatientHistory.NormalizeMrn(sampleId), key, StringComparison.Ordinal),
            };
            preview.Errors.AddRange(report.Errors);
            if (key.Length == 0) preview.Errors.Add("Enter the patient's MRN.");
            else if (!preview.PatientFound) preview.Errors.Add($"No patient or specimen has MRN {key}.");

            var serology = specimens
                .Where(s => !string.IsNullOrWhiteSpace(s.Phenotype))
                .OrderByDescending(s => s.CreatedDate, StringComparer.Ordinal)
                .FirstOrDefault();
            var serologic = serology == null
                ? new Dictionary<string, string>(StringComparer.Ordinal)
                : PatientTypingParser.Parse(serology.Phenotype, null, null).Antigens;

            var rows = report.Rows.Where(r => string.Equals(r.SampleId, sampleId, StringComparison.Ordinal)).ToList();
            if (rows.Count == 0) preview.Errors.Add($"The file has no rows for sample {sampleId}.");
            foreach (var dup in rows.GroupBy(r => r.Gene, StringComparer.Ordinal).Where(g => g.Count() > 1))
                preview.Errors.Add($"Gene {dup.Key} is listed {dup.Count()} times for sample {sampleId} (lines {string.Join(", ", dup.Select(r => r.LineNumber))}).");

            foreach (var row in rows)
            {
                var prediction = catalog.Predict(row.Gene, row.Allele1, row.Allele2);
                var predicted = string.Join(" ", prediction.Antigens.Select(kv => kv.Key + kv.Value));
                var line = new GenotypePreviewLine
                {
                    Gene = row.Gene,
                    Alleles = string.IsNullOrEmpty(row.Allele2) ? row.Allele1 : $"{row.Allele1}/{row.Allele2}",
                    Predicted = predicted,
                    Reported = row.ReportedPhenotype,
                };
                if (catalog.Gene(row.Gene) == null)
                    preview.Errors.Add($"Line {row.LineNumber}: gene {row.Gene} is not in the ISBT allele catalog.");
                line.UnknownAlleles.AddRange(prediction.UnknownAlleles);
                foreach (var (ag, value) in prediction.Antigens)
                {
                    if (serologic.TryGetValue(ag, out var sero) && sero != value)
                        line.Conflicts.Add($"Serologic typing ({serology!.AccessionNumber}) is {ag}{sero} but the genotype predicts {ag}{value}.");
                    var reported = ReportedSign(row.ReportedPhenotype, ag);
                    if (reported != null && reported != value)
                        line.Conflicts.Add($"The report prints {ag}{reported} but the ISBT catalog predicts {ag}{value} for these alleles.");
                }
                preview.Lines.Add(line);
                preview.Entries.Add(new PatientGenotypeEntry
                {
                    Mrn = key,
                    Gene = row.Gene,
                    Allele1 = row.Allele1,
                    Allele2 = row.Allele2,
                    Predicted = predicted,
                    ReportedPhenotype = row.ReportedPhenotype,
                    SampleId = sampleId,
                });
            }
            return preview;
        }

        /// <summary>Stores a confirmed preview. Refuses a preview with errors, or an unconfirmed sample-to-MRN match.</summary>
        public static void Import(DatabaseService db, GenotypeImportPreview preview, string sourceFile, bool matchConfirmed)
        {
            if (!preview.CanImport)
                throw new InvalidOperationException("The report cannot be imported: " + string.Join(" ", preview.Errors));
            if (!matchConfirmed)
                throw new InvalidOperationException($"Confirm that sample {preview.SampleId} belongs to MRN {preview.Mrn} first.");
            db.SavePatientGenotype(preview.Mrn, preview.SampleId, sourceFile, preview.Entries);
        }

        /// <summary>The genotype text of the stored entries ("FY*01/FY*02N.01; JK*01/JK*02") for the typing parser.</summary>
        public static string GenotypeText(IEnumerable<PatientGenotypeEntry> entries) =>
            string.Join("; ", entries.Select(e => e.GenotypeText));

        /// <summary>
        /// The specimen's free-text genotype followed by the patient's imported genes; the specimen text
        /// unchanged when nothing was imported.
        /// </summary>
        public static string? CombinedGenotype(string? specimenGenotype, IReadOnlyList<PatientGenotypeEntry> imported)
        {
            if (imported.Count == 0) return specimenGenotype;
            var text = GenotypeText(imported);
            return string.IsNullOrWhiteSpace(specimenGenotype) ? text : specimenGenotype.Trim() + "; " + text;
        }

        private static string NormalizeGene(string gene, string allele)
        {
            var g = gene.Trim();
            if (SystemAliases.TryGetValue(g, out var alias)) return alias;
            var star = allele.IndexOf('*', StringComparison.Ordinal);
            if (g.Length == 0 && star > 0) return allele[..star].Trim().ToUpperInvariant();
            return g.ToUpperInvariant();
        }

        private static string WithPrefix(string gene, string allele) =>
            allele.Contains('*', StringComparison.Ordinal) ? allele.Trim() : gene + "*" + allele.Trim();

        /// <summary>"+" or "-" for the antigen in a printed phenotype such as "Fy(a+b-)" or "K- k+", or null.</summary>
        private static string? ReportedSign(string phenotype, string antigen)
        {
            if (string.IsNullOrWhiteSpace(phenotype)) return null;
            var parsed = PatientTypingParser.Parse(phenotype, null, null).Antigens;
            return parsed.TryGetValue(antigen, out var v) ? v : null;
        }

        private static List<string> SplitLine(string line, char delimiter)
        {
            var fields = new List<string>();
            var sb = new System.Text.StringBuilder();
            var quoted = false;
            for (var i = 0; i < line.Length; i++)
            {
                var ch = line[i];
                if (quoted)
                {
                    if (ch == '"' && i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }
                    else if (ch == '"') quoted = false;
                    else sb.Append(ch);
                }
                else if (ch == '"') quoted = true;
                else if (ch == delimiter) { fields.Add(sb.ToString()); sb.Clear(); }
                else sb.Append(ch);
            }
            fields.Add(sb.ToString());
            return fields;
        }
    }
}
