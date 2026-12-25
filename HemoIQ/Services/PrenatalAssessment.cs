using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using HemoIQ.Data;
using HemoIQ.Models;

namespace HemoIQ.Services
{
    /// <summary>How often an antibody is reported to cause hemolytic disease of the fetus and newborn.</summary>
    public enum HdfnRisk
    {
        NotAssociated,
        Mild,
        MildToSevere,
        Severe,
    }

    /// <summary>One row of the HDFN table.</summary>
    public sealed record HdfnRiskEntry(string Antigen, HdfnRisk Risk, string Note)
    {
        public string Label => HdfnRiskTable.Label(Risk);
    }

    /// <summary>
    /// Clinically significant antibodies for HDFN, by antigen. A summary of the published tables:
    /// AABB Technical Manual, 20th ed. (2020), chapter "Perinatal Issues in Transfusion Practice";
    /// and Klein HG, Anstee DJ, Mollison's Blood Transfusion in Clinical Medicine, 12th ed. (2014),
    /// chapter on haemolytic disease of the fetus and newborn. The laboratory's medical director
    /// should review it before use. An antibody not in the table is reported as "not in table".
    /// </summary>
    public static class HdfnRiskTable
    {
        public const string Source =
            "Source: AABB Technical Manual, 20th ed. (2020), Perinatal Issues in Transfusion Practice; " +
            "Klein & Anstee, Mollison's Blood Transfusion in Clinical Medicine, 12th ed. (2014), HDFN chapter. " +
            "Review with the laboratory medical director.";

        public static readonly IReadOnlyList<HdfnRiskEntry> Entries = new[]
        {
            new HdfnRiskEntry("D", HdfnRisk.Severe, "The most frequent cause of severe HDFN."),
            new HdfnRiskEntry("c", HdfnRisk.Severe, "Can cause severe HDFN; manage like anti-D."),
            new HdfnRiskEntry("K", HdfnRisk.Severe, "Suppresses fetal erythropoiesis as well as causing hemolysis; the titer predicts severity poorly, so labs use a lower critical titer."),
            new HdfnRiskEntry("E", HdfnRisk.MildToSevere, "Usually mild to moderate; occasionally severe."),
            new HdfnRiskEntry("C", HdfnRisk.MildToSevere, "Usually mild; more significant together with anti-D."),
            new HdfnRiskEntry("e", HdfnRisk.MildToSevere, "Uncommon; usually mild."),
            new HdfnRiskEntry("Cw", HdfnRisk.MildToSevere, "Rare; usually mild."),
            new HdfnRiskEntry("f", HdfnRisk.Mild, "Rare; usually mild."),
            new HdfnRiskEntry("V", HdfnRisk.Mild, "Rare; usually mild."),
            new HdfnRiskEntry("k", HdfnRisk.MildToSevere, "Rare (k− mothers are rare); can be severe."),
            new HdfnRiskEntry("Kpa", HdfnRisk.MildToSevere, "Rare; Kell-system antibody."),
            new HdfnRiskEntry("Kpb", HdfnRisk.MildToSevere, "Rare; Kell-system antibody."),
            new HdfnRiskEntry("Jsa", HdfnRisk.MildToSevere, "Rare; Kell-system antibody."),
            new HdfnRiskEntry("Jsb", HdfnRisk.MildToSevere, "Rare; Kell-system antibody."),
            new HdfnRiskEntry("Fya", HdfnRisk.MildToSevere, "Usually mild; severe cases are reported."),
            new HdfnRiskEntry("Fyb", HdfnRisk.Mild, "Rarely causes HDFN; usually mild."),
            new HdfnRiskEntry("Jka", HdfnRisk.MildToSevere, "Uncommon; usually mild."),
            new HdfnRiskEntry("Jkb", HdfnRisk.MildToSevere, "Uncommon; usually mild."),
            new HdfnRiskEntry("S", HdfnRisk.MildToSevere, "Uncommon; can be severe."),
            new HdfnRiskEntry("s", HdfnRisk.MildToSevere, "Uncommon; can be severe."),
            new HdfnRiskEntry("M", HdfnRisk.MildToSevere, "Usually IgM and harmless; IgG anti-M rarely causes severe HDFN."),
            new HdfnRiskEntry("N", HdfnRisk.Mild, "Rarely causes HDFN."),
            new HdfnRiskEntry("Lua", HdfnRisk.Mild, "Lutheran antigens are weak on fetal cells; mild at most."),
            new HdfnRiskEntry("Lub", HdfnRisk.Mild, "Lutheran antigens are weak on fetal cells; mild at most."),
            new HdfnRiskEntry("Lea", HdfnRisk.NotAssociated, "Lewis antibodies are usually IgM and Lewis antigens are poorly developed on fetal cells."),
            new HdfnRiskEntry("Leb", HdfnRisk.NotAssociated, "Lewis antibodies are usually IgM and Lewis antigens are poorly developed on fetal cells."),
            new HdfnRiskEntry("P1", HdfnRisk.NotAssociated, "Usually IgM; P1 is weak on fetal cells."),
            new HdfnRiskEntry("Xga", HdfnRisk.NotAssociated, "Not reported to cause HDFN."),
        };

        public static HdfnRiskEntry? For(string antibody) =>
            PatientHistory.AntibodyKey(antibody) is string key
                ? Entries.FirstOrDefault(e => string.Equals(e.Antigen, key[5..], StringComparison.Ordinal))
                : null;

        public static string Label(HdfnRisk risk) => risk switch
        {
            HdfnRisk.Severe => "severe HDFN reported",
            HdfnRisk.MildToSevere => "mild to severe HDFN reported",
            HdfnRisk.Mild => "mild HDFN at most",
            _ => "not associated with HDFN",
        };
    }

    /// <summary>A gestational age in completed weeks and days.</summary>
    public readonly record struct GestationalAge(int Weeks, int Days)
    {
        public int TotalDays => Weeks * 7 + Days;
        public override string ToString() => $"{Weeks.ToString(CultureInfo.InvariantCulture)}w{Days.ToString(CultureInfo.InvariantCulture)}d";
    }

    /// <summary>
    /// The prenatal / HDFN assessment of a specimen: per antibody, the HDFN risk from
    /// <see cref="HdfnRiskTable"/>, the father of baby's antigen status and the predicted chance that
    /// the fetus carries the antigen, the latest titer against the lab's critical titer, the lab's
    /// follow-up note, and a possible passive anti-D after RhIG. Decision support for trained
    /// staff, not a diagnosis; the laboratory and the obstetric provider decide management.
    /// </summary>
    public static class PrenatalAssessment
    {
        public const string Heading = "PRENATAL / HDFN ASSESSMENT (decision support, not a diagnosis)";

        /// <summary>Validates and normalizes a record before it is stored.</summary>
        public static PrenatalRecord Validate(PrenatalRecord r, DateTime today)
        {
            if (r.GestationalWeeks is int w && (w < 0 || w > 44))
                throw new ArgumentException("Gestational age weeks must be between 0 and 44.");
            if (r.GestationalDays is int d && (d < 0 || d > 6))
                throw new ArgumentException("Gestational age days must be between 0 and 6.");
            if (r.GestationalDays != null && r.GestationalWeeks == null)
                throw new ArgumentException("Enter the gestational age weeks as well as the days.");
            var edd = Date(r.EstimatedDeliveryDate, "Estimated delivery date", allowFuture: true, today);
            if (edd != null && DateTime.ParseExact(edd, "yyyy-MM-dd", CultureInfo.InvariantCulture) > today.AddDays(300))
                throw new ArgumentException("The estimated delivery date is more than 300 days away.");
            var rhigGiven = Models.RhigGiven.Normalize(r.RhigGiven);
            var rhigDate = Date(r.RhigDate, "RhIG date", allowFuture: false, today);
            if (rhigDate != null && rhigGiven == Models.RhigGiven.No)
                throw new ArgumentException("RhIG given is No but a RhIG date is entered. Clear the date or set RhIG given to Yes.");
            if (rhigDate != null) rhigGiven = Models.RhigGiven.Yes;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var partner = new List<PartnerAntigen>();
            foreach (var p in r.PartnerAntigens)
            {
                var antigen = (p.Antigen ?? string.Empty).Trim();
                if (antigen.Length == 0) continue;
                if (!AntigenConstants.AllKnownAntigens.Contains(antigen, StringComparer.Ordinal))
                    throw new ArgumentException($"Partner typing: '{antigen}' is not a recognized antigen.");
                if (!seen.Add(antigen))
                    throw new ArgumentException($"Partner typing: {antigen} is listed twice.");
                var status = p.Status == PartnerAntigenStatus.Negative ? PartnerAntigenStatus.Negative : PartnerAntigenStatus.Positive;
                partner.Add(new PartnerAntigen
                {
                    Antigen = antigen,
                    Status = status,
                    Zygosity = status == PartnerAntigenStatus.Negative ? PartnerZygosity.Unknown : PartnerZygosity.Normalize(p.Zygosity),
                });
            }
            var notes = string.IsNullOrWhiteSpace(r.Notes) ? null : r.Notes.Trim();
            if (notes is { Length: > 1000 }) throw new ArgumentException("Prenatal notes cannot be longer than 1000 characters.");
            return new PrenatalRecord
            {
                SpecimenId = r.SpecimenId,
                GestationalWeeks = r.GestationalWeeks,
                GestationalDays = r.GestationalWeeks == null ? null : r.GestationalDays ?? 0,
                EstimatedDeliveryDate = edd,
                RhigGiven = rhigGiven,
                RhigDate = rhigDate,
                PartnerAntigens = partner.OrderBy(p => AntigenOrder(p.Antigen)).ToList(),
                Notes = notes,
            };
        }

        private static int AntigenOrder(string antigen)
        {
            var i = AntigenConstants.AllKnownAntigens.ToList().IndexOf(antigen);
            return i < 0 ? int.MaxValue : i;
        }

        private static string? Date(string? text, string label, bool allowFuture, DateTime today)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            if (!DateTime.TryParse(text.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
                throw new ArgumentException($"{label} '{text}' is not a valid date.");
            if (!allowFuture && d.Date > today.Date) throw new ArgumentException($"{label} cannot be in the future.");
            return d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        /// <summary>The audit snapshot of a record (without who and when).</summary>
        public static string Snapshot(PrenatalRecord r) => JsonSerializer.Serialize(new
        {
            gestationalWeeks = r.GestationalWeeks,
            gestationalDays = r.GestationalDays,
            estimatedDeliveryDate = r.EstimatedDeliveryDate,
            rhigGiven = r.RhigGiven,
            rhigDate = r.RhigDate,
            partner = r.PartnerAntigens.Select(p => new { p.Antigen, p.Status, p.Zygosity }),
            notes = r.Notes,
        });

        public static string SerializePartner(IEnumerable<PartnerAntigen> partner) =>
            JsonSerializer.Serialize(partner.Select(p => new { antigen = p.Antigen, status = p.Status, zygosity = p.Zygosity }));

        public static List<PartnerAntigen> DeserializePartner(string? json)
        {
            var list = new List<PartnerAntigen>();
            if (string.IsNullOrWhiteSpace(json)) return list;
            try
            {
                using var doc = JsonDocument.Parse(json);
                foreach (var e in doc.RootElement.EnumerateArray())
                {
                    string? Get(string name) => e.TryGetProperty(name, out var v) ? v.GetString() : null;
                    var antigen = Get("antigen");
                    if (string.IsNullOrWhiteSpace(antigen)) continue;
                    list.Add(new PartnerAntigen
                    {
                        Antigen = antigen,
                        Status = Get("status") == PartnerAntigenStatus.Negative ? PartnerAntigenStatus.Negative : PartnerAntigenStatus.Positive,
                        Zygosity = PartnerZygosity.Normalize(Get("zygosity")),
                    });
                }
            }
            catch (JsonException)
            {
                // A damaged value shows as no partner typing; the audit log keeps what was entered.
            }
            return list;
        }

        /// <summary>
        /// Gestational age on <paramref name="onDate"/>: the recorded weeks and days (taken as of
        /// <paramref name="recordedOn"/>, the collection date) moved forward to <paramref name="onDate"/>,
        /// or, without them, 280 days minus the days to the EDD. Null when neither is recorded.
        /// </summary>
        public static GestationalAge? GestationalAgeOn(PrenatalRecord r, DateTime recordedOn, DateTime onDate)
        {
            int? total = null;
            if (r.GestationalWeeks is int w)
                total = w * 7 + (r.GestationalDays ?? 0) + (onDate.Date - recordedOn.Date).Days;
            else if (r.EstimatedDeliveryDate != null &&
                     DateTime.TryParseExact(r.EstimatedDeliveryDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var edd))
                total = 280 - (edd.Date - onDate.Date).Days;
            if (total is not int t || t < 0) return null;
            return new GestationalAge(t / 7, t % 7);
        }

        /// <summary>
        /// The chance that the fetus carries <paramref name="antigen"/>, from the father of baby's
        /// typing (assuming he is the biological father): negative 0%, homozygous 100%, heterozygous
        /// 50%, positive with zygosity unknown 50–100%. Null text when he was not typed for it.
        /// </summary>
        public static (string Text, int? MinPercent, int? MaxPercent) FetalAntigenProbability(string antigen, IEnumerable<PartnerAntigen> partner)
        {
            var p = partner.FirstOrDefault(x => string.Equals(x.Antigen, antigen, StringComparison.Ordinal));
            if (p == null) return ($"Father of baby not typed for {antigen}; the fetal {antigen} status cannot be predicted.", null, null);
            if (p.Status == PartnerAntigenStatus.Negative)
                return ($"Father of baby {antigen}−: the fetus is not expected to carry {antigen} (0%, if paternity is certain).", 0, 0);
            return p.Zygosity switch
            {
                PartnerZygosity.Homozygous => ($"Father of baby {antigen}+ homozygous: predicted fetal {antigen}+ probability 100%.", 100, 100),
                PartnerZygosity.Heterozygous => ($"Father of baby {antigen}+ heterozygous: predicted fetal {antigen}+ probability 50%.", 50, 50),
                _ => ($"Father of baby {antigen}+ (zygosity unknown): predicted fetal {antigen}+ probability 50–100%. " +
                      "Zygosity testing or fetal genotyping can refine this.", 50, 100),
            };
        }

        /// <summary>An antibody the assessment covers, and where it came from.</summary>
        public sealed record AssessedAntibody(string Antibody, string Basis);

        /// <summary>
        /// Antibodies to assess: the confirmed identification, else the analyzer's suspected list
        /// (labelled as such), plus antibodies confirmed on the patient's earlier specimens and any
        /// antibody with a recorded titer on this specimen.
        /// </summary>
        public static List<AssessedAntibody> AntibodiesFor(Specimen s, IEnumerable<string> suspected,
            IEnumerable<PriorConfirmedAntibody> prior, IEnumerable<TiterHistoryEntry> titers)
        {
            var list = new List<AssessedAntibody>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            void Add(string? ab, string basis)
            {
                if (PatientHistory.AntibodyKey(ab) is string key && seen.Add(key)) list.Add(new AssessedAntibody(key, basis));
            }
            if (s.HasFinalCall)
                foreach (var ab in FinalAntibodyParser.Split(s.FinalAntibodies)) Add(ab, "confirmed on this specimen");
            else
                foreach (var ab in suspected) Add(ab, "suspected by the analysis (not confirmed)");
            foreach (var t in titers.Where(t => t.Accession == s.AccessionNumber)) Add(t.Antibody, "titered on this specimen");
            foreach (var p in prior) Add(p.Antibody, $"confirmed earlier ({p.Accession}, {p.Date})");
            return list;
        }

        /// <summary>The assessment inputs, gathered so the text can be built and tested without a database.</summary>
        public sealed class Inputs
        {
            public Specimen Specimen { get; init; } = new();
            public PrenatalRecord Record { get; init; } = new();
            public IReadOnlyList<AssessedAntibody> Antibodies { get; init; } = Array.Empty<AssessedAntibody>();
            public IReadOnlyList<TiterHistoryEntry> Titers { get; init; } = Array.Empty<TiterHistoryEntry>();
            public int RhigPassiveWindowDays { get; init; } = 84;
            public string FollowUpBelowCritical { get; init; } = string.Empty;
            public string FollowUpAtCritical { get; init; } = string.Empty;
            public DateTime Today { get; init; } = DateTime.Today;
        }

        /// <summary>Possible passive anti-D: anti-D assessed, RhIG given within the window before collection.</summary>
        public static string? PassiveAntiD(Inputs i)
        {
            if (!i.Antibodies.Any(a => a.Antibody == "anti-D")) return null;
            var collected = CollectionDay(i.Specimen, i.Today);
            var rhigDate = i.Record.RhigDate ?? (i.Record.RhigGiven == Models.RhigGiven.No ? null : i.Specimen.RhigDate);
            var latest = i.Titers.Where(t => t.Antibody == "anti-D" && t.Accession == i.Specimen.AccessionNumber)
                .OrderBy(t => t.TestedOn, StringComparer.Ordinal).LastOrDefault();
            var lowTiter = latest != null && latest.Titer <= 4
                ? $" The anti-D titer is low ({latest.TiterDisplay}), which is typical of passive anti-D."
                : "";
            if (rhigDate == null)
            {
                return i.Record.RhigGiven == Models.RhigGiven.Yes
                    ? "POSSIBLE PASSIVE ANTI-D: RhIG was given (date not recorded). Record the RhIG date; passive anti-D " +
                      "cannot be told apart from immune anti-D serologically." + lowTiter
                    : null;
            }
            if (!DateTime.TryParseExact(rhigDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var rd))
                return null;
            var days = (collected - rd.Date).Days;
            if (days < 0 || days > i.RhigPassiveWindowDays) return null;
            return $"POSSIBLE PASSIVE ANTI-D: RhIG given {rhigDate}, {days.ToString(CultureInfo.InvariantCulture)} day(s) before collection " +
                   $"(within the lab's {i.RhigPassiveWindowDays.ToString(CultureInfo.InvariantCulture)}-day window)." + lowTiter +
                   " Passive and immune anti-D cannot be told apart serologically; review the RhIG history before reporting.";
        }

        private static DateTime CollectionDay(Specimen s, DateTime fallback) =>
            DateTime.TryParseExact(TiterHistory.CollectionDate(s), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
                ? d.Date : fallback.Date;

        /// <summary>The assessment lines (heading first).</summary>
        public static List<string> Build(Inputs i)
        {
            var lines = new List<string> { Heading };
            var collected = CollectionDay(i.Specimen, i.Today);
            var ga = GestationalAgeOn(i.Record, collected, collected);
            var gaToday = GestationalAgeOn(i.Record, collected, i.Today.Date);
            lines.Add(ga == null
                ? "Gestational age: not recorded (enter weeks + days or the EDD)."
                : $"Gestational age at collection: {ga}" +
                  (gaToday is GestationalAge t && t.TotalDays != ga.Value.TotalDays && i.Today.Date > collected ? $" (about {t} today)" : "") +
                  (i.Record.EstimatedDeliveryDate is string edd ? $"; EDD {edd}" : "") + ".");
            lines.Add("RhIG: " + (i.Record.RhigGiven switch
            {
                Models.RhigGiven.Yes => "given" + (i.Record.RhigDate is string rd ? $" {rd}" : " (date not recorded)"),
                Models.RhigGiven.No => "not given in this pregnancy",
                _ => i.Specimen.RhigDate is string sd ? $"specimen records RhIG {sd}" : "not recorded",
            }) + ".");
            lines.Add(i.Record.PartnerAntigens.Count == 0
                ? "Father of baby typing: not recorded."
                : "Father of baby typing: " + string.Join(", ", i.Record.PartnerAntigens.Select(p => p.Display)) + ".");

            if (PassiveAntiD(i) is string passive) lines.Add(passive);

            if (i.Antibodies.Count == 0)
            {
                lines.Add("No antibody is confirmed, suspected or titered on this specimen, and none was confirmed earlier for this MRN.");
            }
            var anyCritical = false;
            var anySignificant = false;
            foreach (var a in i.Antibodies)
            {
                var antigen = a.Antibody[5..];
                var risk = HdfnRiskTable.For(a.Antibody);
                var head = $"{a.Antibody} ({a.Basis}): " + (risk == null
                    ? "not in the HDFN table; consult the medical director or a reference laboratory."
                    : $"{risk.Label}. {risk.Note}");
                lines.Add(head);
                if (risk is { Risk: not HdfnRisk.NotAssociated }) anySignificant = true;
                lines.Add("  " + FetalAntigenProbability(antigen, i.Record.PartnerAntigens).Text);
                var latest = i.Titers.Where(t => t.Antibody == a.Antibody)
                    .OrderBy(t => t.CollectionDate, StringComparer.Ordinal).ThenBy(t => t.TestedOn, StringComparer.Ordinal).LastOrDefault();
                if (latest == null)
                    lines.Add("  No titer recorded for this antibody.");
                else
                {
                    var where = latest.Accession == i.Specimen.AccessionNumber ? "this specimen" : $"{latest.Accession}, {latest.CollectionDate}";
                    var vs = latest.CriticalTiter is int c
                        ? latest.Titer >= c
                            ? $"AT OR ABOVE the lab's critical titer of {c.ToString(CultureInfo.InvariantCulture)}"
                            : $"below the lab's critical titer of {c.ToString(CultureInfo.InvariantCulture)}"
                        : "no critical titer is set for this antibody";
                    lines.Add($"  Latest titer {latest.TiterDisplay} ({latest.Method}, {where}): {vs}." +
                              (latest.FourfoldRise && latest.Previous != null ? $" Fourfold or greater rise from {latest.Previous.TiterDisplay}." : ""));
                    if (latest.AtOrAboveCritical) anyCritical = true;
                }
            }
            var followUp = anyCritical ? i.FollowUpAtCritical : anySignificant ? i.FollowUpBelowCritical : "";
            if (!string.IsNullOrWhiteSpace(followUp))
                lines.Add("Suggested follow-up (lab setting): " + followUp.Trim());
            if (!string.IsNullOrWhiteSpace(i.Record.Notes)) lines.Add("Notes: " + i.Record.Notes);
            lines.Add(HdfnRiskTable.Source);
            lines.Add("Fetal antigen predictions assume the named partner is the biological father. " +
                      "This assessment supports, and does not replace, the judgement of the laboratory and the obstetric provider.");
            return lines;
        }

        /// <summary>Gathers the inputs for a specimen from the database and builds the assessment, or null without a prenatal record.</summary>
        public static List<string>? ForSpecimen(DatabaseService db, Specimen s, LabSettings settings)
        {
            var record = db.GetPrenatalRecord(s.AccessionNumber);
            if (record == null) return null;
            var titers = TiterHistory.ForPatient(db, s, CriticalTiterTable.From(settings.CriticalTiters));
            var prior = PatientHistory.ConfirmedAntibodies(PatientHistory.OtherSpecimens(db, s));
            var suspected = db.GetSpecimenAntibodies(s.AccessionNumber).Select(a => a.Antibody);
            return Build(new Inputs
            {
                Specimen = s,
                Record = record,
                Antibodies = AntibodiesFor(s, suspected, prior, titers),
                Titers = titers,
                RhigPassiveWindowDays = settings.RhigPassiveWindowDays,
                FollowUpBelowCritical = settings.PrenatalFollowUpBelowCritical,
                FollowUpAtCritical = settings.PrenatalFollowUpAtCritical,
            });
        }

        /// <summary>The assessment as report text, or empty when the specimen has no prenatal record.</summary>
        public static string ReportSection(DatabaseService db, Specimen s, LabSettings settings)
        {
            if (ForSpecimen(db, s, settings) is not { } lines) return string.Empty;
            var sb = new StringBuilder();
            sb.AppendLine(lines[0]);
            sb.AppendLine(new string('-', 40));
            foreach (var l in lines.Skip(1)) sb.AppendLine(l);
            return sb.ToString();
        }
    }
}
