using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using HemoIQ.Data;
using HemoIQ.Models;

namespace HemoIQ.Services
{
    /// <summary>A reagent panel of the training library: cells as Rh haplotypes plus the other antigens they carry.</summary>
    public sealed class TrainingPanelDefinition
    {
        [JsonPropertyName("key")] public string Key { get; set; } = string.Empty;
        [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
        [JsonPropertyName("lot")] public string Lot { get; set; } = string.Empty;
        [JsonPropertyName("cells")] public List<TrainingCellDefinition> Cells { get; set; } = new();
    }

    public sealed class TrainingCellDefinition
    {
        /// <summary>Two Rh haplotypes, e.g. "R1 r".</summary>
        [JsonPropertyName("rh")] public string Rh { get; set; } = string.Empty;
        /// <summary>Other antigens present; k, Kpb, Jsb and Lub are present unless written "-k".</summary>
        [JsonPropertyName("others")] public string Others { get; set; } = string.Empty;
    }

    /// <summary>An antibody in a training case and how it reacts.</summary>
    public sealed class TrainingAntibody
    {
        [JsonPropertyName("antigen")] public string Antigen { get; set; } = string.Empty;
        /// <summary>IgG (AHG only), IgG37 (37 °C and AHG), IgM (IS), IgMIgG (IS carrying to AHG).</summary>
        [JsonPropertyName("class")] public string Class { get; set; } = "IgG";
        /// <summary>Grade on homozygous (or any) antigen-positive cells.</summary>
        [JsonPropertyName("homo")] public string Homo { get; set; } = "2+";
        /// <summary>Grade on heterozygous cells (dosage); the homozygous grade when absent.</summary>
        [JsonPropertyName("het")] public string? Het { get; set; }
    }

    /// <summary>A known-answer case.</summary>
    public sealed class TrainingCase
    {
        [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;
        [JsonPropertyName("title")] public string Title { get; set; } = string.Empty;
        /// <summary>What the trainee is told (never the answer).</summary>
        [JsonPropertyName("scenario")] public string Scenario { get; set; } = string.Empty;
        [JsonPropertyName("panels")] public List<string> Panels { get; set; } = new();
        [JsonPropertyName("antibodies")] public List<TrainingAntibody> Antibodies { get; set; } = new();
        /// <summary>The known answer.</summary>
        [JsonPropertyName("expected")] public List<string> Expected { get; set; } = new();
        /// <summary>Why, shown after the case is scored.</summary>
        [JsonPropertyName("explanation")] public string Explanation { get; set; } = string.Empty;

        /// <summary>The accession the case gets in the training database.</summary>
        public string Accession => TrainingCaseLibrary.AccessionPrefix + Id;
    }

    /// <summary>
    /// The known-answer cases embedded in the application (HemoIQ/Training/TrainingCases.json), built
    /// from the antibody identification study scenarios. Synthetic data only.
    /// </summary>
    public sealed class TrainingCaseLibrary
    {
        public const string ResourceName = "HemoIQ.Training.TrainingCases.json";
        /// <summary>Every training accession starts with this; real accessions are never created in the training database.</summary>
        public const string AccessionPrefix = "TRN-";
        public const string MrnPrefix = "TRAINING-";

        [JsonPropertyName("version")] public int Version { get; set; }
        [JsonPropertyName("source")] public string Source { get; set; } = string.Empty;
        [JsonPropertyName("panels")] public List<TrainingPanelDefinition> Panels { get; set; } = new();
        [JsonPropertyName("cases")] public List<TrainingCase> Cases { get; set; } = new();

        public TrainingCase? Find(string id) => Cases.FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.Ordinal));

        public TrainingCase? ForAccession(string accession) =>
            Cases.FirstOrDefault(c => string.Equals(c.Accession, accession, StringComparison.Ordinal));

        /// <summary>Reads the embedded library.</summary>
        public static TrainingCaseLibrary LoadEmbedded()
        {
            using var stream = typeof(TrainingCaseLibrary).Assembly.GetManifestResourceStream(ResourceName)
                               ?? throw new InvalidOperationException($"The training case library ({ResourceName}) is missing from the application.");
            using var reader = new StreamReader(stream);
            return Parse(reader.ReadToEnd());
        }

        public static TrainingCaseLibrary Parse(string json)
        {
            var lib = JsonSerializer.Deserialize<TrainingCaseLibrary>(json)
                      ?? throw new InvalidOperationException("The training case library is empty.");
            foreach (var c in lib.Cases)
            {
                if (c.Panels.Any(p => lib.Panels.All(x => x.Key != p)))
                    throw new InvalidOperationException($"Training case {c.Id} uses an unknown panel.");
                if (c.Expected.Count == 0 || c.Expected.Any(e => PatientHistory.AntibodyKey(e) == null))
                    throw new InvalidOperationException($"Training case {c.Id} needs its expected antibodies.");
            }
            return lib;
        }
    }

    /// <summary>
    /// Creates the training cases in a training database: the panels, one specimen per case
    /// (accession TRN-…, MRN TRAINING-…) with the scenario in its notes, and the reaction grades the
    /// case's antibodies give. Refuses any database that is not a training workspace.
    /// </summary>
    public static class TrainingCaseBuilder
    {
        private static readonly string[] Ladder = { "0", "w+", "1+", "2+", "3+", "4+" };

        private static readonly Dictionary<string, string[]> Haplotype = new(StringComparer.Ordinal)
        {
            ["R1"] = new[] { "D", "C", "e" },
            ["R1w"] = new[] { "D", "C", "e", "Cw" },
            ["R2"] = new[] { "D", "c", "E" },
            ["R0"] = new[] { "D", "c", "e", "f" },
            ["R0V"] = new[] { "D", "c", "e", "f", "V" },
            ["Rz"] = new[] { "D", "C", "E" },
            ["r"] = new[] { "c", "e", "f" },
            ["rV"] = new[] { "c", "e", "f", "V" },
            ["r'"] = new[] { "C", "e" },
            ["r\""] = new[] { "c", "E" },
        };

        private static readonly string[] HighIncidenceDefaults = { "k", "Kpb", "Jsb", "Lub" };

        /// <summary>The + / − typing of one cell over the standard antigens.</summary>
        public static Dictionary<string, string> Antigens(TrainingCellDefinition cell)
        {
            var positive = new HashSet<string>(StringComparer.Ordinal);
            foreach (var hap in cell.Rh.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                positive.UnionWith(Haplotype.TryGetValue(hap, out var ags) ? ags
                    : throw new InvalidOperationException($"Unknown Rh haplotype '{hap}'."));
            var tokens = cell.Others.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            foreach (var ag in HighIncidenceDefaults)
                if (!tokens.Contains("-" + ag, StringComparer.Ordinal)) positive.Add(ag);
            foreach (var t in tokens.Where(t => !t.StartsWith('-'))) positive.Add(t);
            foreach (var t in tokens.Where(t => t.StartsWith('-'))) positive.Remove(t[1..]);
            return AntigenConstants.Antigens.ToDictionary(ag => ag, ag => positive.Contains(ag) ? "+" : "-", StringComparer.Ordinal);
        }

        private static bool Homozygous(Dictionary<string, string> antigens, string antigen) =>
            !AntigenConstants.AntitheticalPairs.TryGetValue(antigen, out var partner)
            || !antigens.TryGetValue(partner, out var v) || v == "-";

        private static int Rank(string? grade) => Array.IndexOf(Ladder, grade ?? "0") is var i && i >= 0 ? i : 0;

        /// <summary>The IS, 37 °C, AHG and check-cell grades a cell gives with the case's antibodies (null antigens = autocontrol).</summary>
        public static (string IS, string C37, string AHG, string CC) React(Dictionary<string, string>? antigens, IEnumerable<TrainingAntibody> abs)
        {
            int isG = 0, c37G = 0, ahgG = 0;
            foreach (var ab in abs)
            {
                if (antigens == null || !antigens.TryGetValue(ab.Antigen, out var v) || v != "+") continue;
                var grade = Rank(ab.Het != null && !Homozygous(antigens, ab.Antigen) ? ab.Het : ab.Homo);
                if (grade <= 0) continue;
                switch (ab.Class)
                {
                    case "IgG37":
                        c37G = Math.Max(c37G, Math.Max(1, grade - 1));
                        ahgG = Math.Max(ahgG, grade);
                        break;
                    case "IgM":
                        isG = Math.Max(isG, grade);
                        c37G = Math.Max(c37G, Math.Max(0, grade - 2));
                        break;
                    case "IgMIgG":
                        ahgG = Math.Max(ahgG, Math.Max(1, grade - 1));
                        isG = Math.Max(isG, grade);
                        c37G = Math.Max(c37G, Math.Max(1, grade - 1));
                        break;
                    default:
                        ahgG = Math.Max(ahgG, grade);
                        break;
                }
            }
            return (Ladder[isG], Ladder[c37G], Ladder[ahgG], ahgG == 0 ? "2+" : "NT");
        }

        /// <summary>Creates the library's panels and cases in <paramref name="db"/>, which must be a training workspace.</summary>
        public static void Build(DatabaseService db, TrainingCaseLibrary library, IEnumerable<string>? caseIds = null)
        {
            if (!db.IsTrainingDatabase)
                throw new InvalidOperationException("Training cases are only created in the training workspace, never in the laboratory database.");
            var wanted = caseIds?.ToHashSet(StringComparer.Ordinal);
            var cases = library.Cases.Where(c => wanted == null || wanted.Contains(c.Id)).ToList();
            db.RunInTransaction(() =>
            {
                var expiration = DateTime.Today.AddDays(120).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
                var panelIds = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (var p in library.Panels.Where(p => cases.Any(c => c.Panels.Contains(p.Key))))
                {
                    var id = db.AddPanel(p.Name, p.Lot, "Training", p.Cells.Count, expiration, includeAc: true, startCell: 1);
                    var cells = db.GetPanelCells(id).Where(c => c.CellNumber != "AC").ToList();
                    for (int i = 0; i < p.Cells.Count; i++)
                    {
                        foreach (var (ag, value) in Antigens(p.Cells[i]))
                            db.UpdatePanelCellAntigen(cells[i].Id, ag, value);
                        db.UpdatePanelCellMetadata(cells[i].Id, $"{p.Key}{i + 1:00}", p.Cells[i].Rh.Replace(" ", ""), null);
                    }
                    panelIds[p.Key] = id;
                }
                var specimenExpiration = DateTime.Today.AddDays(7).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
                foreach (var c in cases)
                {
                    db.AddSpecimen(c.Accession, "plasma", specimenExpiration,
                        notes: $"TRAINING CASE {c.Id}: {c.Title}. {c.Scenario}", datResult: "Negative");
                    db.UpdateSpecimenMrn(c.Accession, TrainingCaseLibrary.MrnPrefix + c.Id);
                    foreach (var key in c.Panels)
                    {
                        var panel = library.Panels.First(p => p.Key == key);
                        var panelId = panelIds[key];
                        db.LinkSpecimenPanel(c.Accession, panelId);
                        var runId = db.AddPanelRun(c.Accession, panelId, CellTreatment.None, SerumTreatment.None, "Training");
                        foreach (var cell in db.GetPanelCells(panelId))
                        {
                            var antigens = cell.CellNumber == "AC" ? null : Antigens(panel.Cells[int.Parse(cell.CellNumber, System.Globalization.CultureInfo.InvariantCulture) - 1]);
                            var g = React(antigens, c.Antibodies);
                            db.SaveReaction(runId, cell.CellNumber, g.IS, g.C37, g.AHG, g.CC);
                        }
                    }
                }
            });
        }
    }
}
