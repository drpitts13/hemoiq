using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using HemoIQ.Models;

namespace HemoIQ.Services
{
    /// <summary>One named ISBT allele and the antigens it encodes.</summary>
    public sealed class IsbtAllele
    {
        public string Name { get; init; } = string.Empty;
        /// <summary>Gene prefix of the allele name (RHD, RHCE, KEL, FY, JK, GYPA, GYPB, DI, DO, CO, LU).</summary>
        public string Prefix { get; init; } = string.Empty;
        public IReadOnlyList<string> Expressed { get; init; } = Array.Empty<string>();
        /// <summary>reference, weak, null, partial or del. Partial and DEL alleles do not predict their gene's antigens.</summary>
        public string Category { get; init; } = string.Empty;
        public string Note { get; init; } = string.Empty;

        public bool Predicts => Category is not ("partial" or "del");
    }

    /// <summary>A gene of the catalog and the antigens its alleles can encode.</summary>
    public sealed class IsbtGene
    {
        public string Prefix { get; init; } = string.Empty;
        public string System { get; init; } = string.Empty;
        public IReadOnlyList<string> Antigens { get; init; } = Array.Empty<string>();
    }

    /// <summary>Predicted antigens for one gene from an allele pair.</summary>
    public sealed class IsbtPrediction
    {
        public string Prefix { get; init; } = string.Empty;
        /// <summary>Antigen → "+" or "-"; empty when the alleles do not predict (unknown, partial or DEL).</summary>
        public Dictionary<string, string> Antigens { get; } = new(StringComparer.Ordinal);
        public List<string> UnknownAlleles { get; } = new();
        public List<IsbtAllele> Alleles { get; } = new();
    }

    /// <summary>
    /// The ISBT allele catalog: named alleles and their predicted phenotypes, read once from the embedded,
    /// versioned data table isbt-allele-catalog.json (with its ISBT table version and source). The table is
    /// validated when it loads: every antigen must be a known antigen of its gene and no allele may be listed
    /// twice. Used by the genotype field (after the existing pattern rules, filling only antigens they did not
    /// predict) and by the molecular report import. Predicted phenotypes are evidence, not a serologic type.
    /// </summary>
    public sealed class IsbtAlleleCatalog
    {
        private static readonly Lazy<IsbtAlleleCatalog> Loaded =
            new(() => Parse(EmbeddedData.ReadText("isbt-allele-catalog.json")));

        private static readonly Regex AlleleToken = new(
            @"\b([A-Z][A-Z0-9]{0,4})\s*\*\s*([0-9][A-Za-z0-9.]*)",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private readonly Dictionary<string, IsbtAllele> _alleles;
        private readonly Dictionary<string, IsbtGene> _genes;

        private IsbtAlleleCatalog(Dictionary<string, IsbtGene> genes, Dictionary<string, IsbtAllele> alleles,
            int version, string isbtTableVersion, string source)
        {
            _genes = genes;
            _alleles = alleles;
            Version = version;
            IsbtTableVersion = isbtTableVersion;
            Source = source;
        }

        public static IsbtAlleleCatalog Default => Loaded.Value;

        public int Version { get; }
        public string IsbtTableVersion { get; }
        public string Source { get; }
        public IReadOnlyCollection<IsbtAllele> Alleles => _alleles.Values;
        public IReadOnlyCollection<IsbtGene> Genes => _genes.Values;

        /// <summary>Normalizes an allele name for lookup: trims spaces, upper-cases the letters.</summary>
        public static string NormalizeName(string name) =>
            string.Concat(name.Where(ch => !char.IsWhiteSpace(ch))).ToUpperInvariant();

        public IsbtAllele? Find(string? name) =>
            string.IsNullOrWhiteSpace(name) ? null
            : _alleles.TryGetValue(NormalizeName(name), out var a) ? a : null;

        public IsbtGene? Gene(string prefix) =>
            _genes.TryGetValue(prefix.Trim().ToUpperInvariant(), out var g) ? g : null;

        /// <summary>
        /// Predicts one gene's antigens from its two alleles. Two known alleles predict "+" for every antigen
        /// either encodes and "-" for the gene's other antigens; one known allele (the other blank) predicts
        /// only the "+" antigens. An unknown allele, a partial or DEL allele predicts nothing for the gene.
        /// </summary>
        public IsbtPrediction Predict(string prefix, string? allele1, string? allele2)
        {
            var p = new IsbtPrediction { Prefix = prefix.Trim().ToUpperInvariant() };
            var gene = Gene(p.Prefix);
            var names = new[] { allele1, allele2 }.Where(a => !string.IsNullOrWhiteSpace(a)).Select(a => a!.Trim()).ToList();
            foreach (var name in names)
            {
                var full = name.Contains('*') ? name : p.Prefix + "*" + name;
                var allele = Find(full);
                if (allele == null || gene == null || !string.Equals(allele.Prefix, gene.Prefix, StringComparison.Ordinal))
                    p.UnknownAlleles.Add(full);
                else
                    p.Alleles.Add(allele);
            }
            if (gene == null || p.UnknownAlleles.Count > 0 || p.Alleles.Count == 0 || p.Alleles.Any(a => !a.Predicts))
                return p;
            var expressed = new HashSet<string>(p.Alleles.SelectMany(a => a.Expressed), StringComparer.Ordinal);
            foreach (var ag in gene.Antigens)
            {
                if (expressed.Contains(ag)) p.Antigens[ag] = "+";
                else if (p.Alleles.Count >= 2) p.Antigens[ag] = "-";
            }
            return p;
        }

        /// <summary>
        /// Fills predicted antigens from catalog alleles named in free-text genotype, only for antigens the
        /// pattern rules have not already predicted (existing predictions are never changed). Alleles are
        /// grouped by gene; more than two names for one gene predict nothing for it.
        /// </summary>
        public void FillPredictions(string? genotype, Dictionary<string, string> predicted)
        {
            if (string.IsNullOrWhiteSpace(genotype)) return;
            var byGene = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (Match m in AlleleToken.Matches(genotype))
            {
                var prefix = m.Groups[1].Value;
                if (!_genes.ContainsKey(prefix)) continue;
                if (!byGene.TryGetValue(prefix, out var list)) byGene[prefix] = list = new List<string>();
                list.Add(prefix + "*" + m.Groups[2].Value.TrimEnd('.'));
            }
            // Pairs written as "FY*01/02N.01" name the second allele without its prefix.
            foreach (Match m in Regex.Matches(genotype, @"\b([A-Z][A-Z0-9]{0,4})\s*\*\s*[0-9][A-Za-z0-9.]*\s*/\s*([0-9][A-Za-z0-9.]*)"))
            {
                var prefix = m.Groups[1].Value;
                if (byGene.TryGetValue(prefix, out var list)) list.Add(prefix + "*" + m.Groups[2].Value.TrimEnd('.'));
            }
            foreach (var (prefix, names) in byGene)
            {
                if (names.Count > 2) continue;
                var prediction = Predict(prefix, names[0], names.Count > 1 ? names[1] : null);
                foreach (var (ag, value) in prediction.Antigens)
                    predicted.TryAdd(ag, value);
            }
        }

        /// <summary>Parses and validates a catalog. Throws <see cref="InvalidDataException"/> listing every problem.</summary>
        public static IsbtAlleleCatalog Parse(string json)
        {
            var problems = Validate(json, out var catalog);
            if (problems.Count > 0)
                throw new InvalidDataException("The ISBT allele catalog is invalid: " + string.Join("; ", problems));
            return catalog!;
        }

        /// <summary>The problems in a catalog (unknown antigens, duplicate alleles, missing source); empty when valid.</summary>
        public static List<string> Validate(string json, out IsbtAlleleCatalog? catalog)
        {
            catalog = null;
            var problems = new List<string>();
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (!root.TryGetProperty("format", out var format) || format.GetString() != "hemoiq-isbt-allele-catalog")
                problems.Add("wrong format");
            var source = root.TryGetProperty("source", out var s) ? s.GetString() ?? "" : "";
            var tableVersion = root.TryGetProperty("isbtTableVersion", out var tv) ? tv.GetString() ?? "" : "";
            if (string.IsNullOrWhiteSpace(source)) problems.Add("no source");
            if (string.IsNullOrWhiteSpace(tableVersion)) problems.Add("no ISBT table version");
            var version = root.TryGetProperty("version", out var v) && v.TryGetInt32(out var vi) ? vi : 0;

            var genes = new Dictionary<string, IsbtGene>(StringComparer.Ordinal);
            foreach (var g in root.GetProperty("genes").EnumerateArray())
            {
                var prefix = g.GetProperty("prefix").GetString() ?? "";
                var antigens = g.GetProperty("antigens").EnumerateArray().Select(a => a.GetString() ?? "").ToList();
                foreach (var ag in antigens.Where(ag => !AntigenConstants.IsKnown(ag)))
                    problems.Add($"gene {prefix} lists unknown antigen \"{ag}\"");
                if (!genes.TryAdd(prefix, new IsbtGene { Prefix = prefix, System = g.GetProperty("system").GetString() ?? "", Antigens = antigens }))
                    problems.Add($"gene {prefix} is listed twice");
            }

            var alleles = new Dictionary<string, IsbtAllele>(StringComparer.Ordinal);
            foreach (var a in root.GetProperty("alleles").EnumerateArray())
            {
                var name = a.GetProperty("allele").GetString() ?? "";
                var star = name.IndexOf('*', StringComparison.Ordinal);
                var prefix = star > 0 ? name[..star] : "";
                var expressed = a.GetProperty("expressed").EnumerateArray().Select(x => x.GetString() ?? "").ToList();
                var category = a.TryGetProperty("category", out var c) ? c.GetString() ?? "" : "";
                if (!genes.TryGetValue(prefix, out var gene))
                {
                    problems.Add($"allele {name} has no gene in the catalog");
                    continue;
                }
                foreach (var ag in expressed.Where(ag => !gene.Antigens.Contains(ag, StringComparer.Ordinal)))
                    problems.Add($"allele {name} expresses \"{ag}\", which is not an antigen of {prefix}");
                if (category is not ("reference" or "weak" or "null" or "partial" or "del"))
                    problems.Add($"allele {name} has unknown category \"{category}\"");
                var allele = new IsbtAllele
                {
                    Name = name,
                    Prefix = prefix,
                    Expressed = expressed,
                    Category = category,
                    Note = a.TryGetProperty("note", out var n) ? n.GetString() ?? "" : "",
                };
                if (!alleles.TryAdd(NormalizeName(name), allele))
                    problems.Add($"allele {name} is listed twice");
            }
            if (problems.Count == 0)
                catalog = new IsbtAlleleCatalog(genes, alleles, version, tableVersion, source);
            return problems;
        }
    }
}
