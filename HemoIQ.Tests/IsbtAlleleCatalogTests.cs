using HemoIQ.Services;

namespace HemoIQ.Tests;

/// <summary>Item 22: the ISBT allele catalog as an embedded, validated data table.</summary>
public class IsbtAlleleCatalogTests
{
    [Fact]
    public void Catalog_Loads_WithVersionSourceAndNoProblems()
    {
        var catalog = IsbtAlleleCatalog.Default;
        Assert.True(catalog.Version >= 1);
        Assert.False(string.IsNullOrWhiteSpace(catalog.Source));
        Assert.Contains("ISBT", catalog.IsbtTableVersion);
        Assert.Empty(IsbtAlleleCatalog.Validate(EmbeddedData.ReadText("isbt-allele-catalog.json"), out _));
        Assert.Empty(EmbeddedDataValidation.Problems());
        foreach (var prefix in new[] { "RHD", "RHCE", "KEL", "FY", "JK", "GYPA", "GYPB", "DI", "DO", "CO", "LU" })
            Assert.NotNull(catalog.Gene(prefix));
    }

    [Fact]
    public void Validation_ReportsUnknownAntigensAndDuplicateAlleles()
    {
        const string json = """
            {"format":"hemoiq-isbt-allele-catalog","version":1,"isbtTableVersion":"t","source":"s",
             "genes":[{"prefix":"FY","system":"FY","antigens":["Fya","Fyb","Fyz"]}],
             "alleles":[{"allele":"FY*01","expressed":["Fya"],"category":"reference"},
                        {"allele":"FY*01","expressed":["Fya"],"category":"reference"},
                        {"allele":"FY*02","expressed":["fyb"],"category":"reference"},
                        {"allele":"XX*01","expressed":[],"category":"null"}]}
            """;
        var problems = IsbtAlleleCatalog.Validate(json, out var catalog);
        Assert.Null(catalog);
        Assert.Contains(problems, p => p.Contains("unknown antigen \"Fyz\"", StringComparison.Ordinal));
        Assert.Contains(problems, p => p.Contains("FY*01 is listed twice", StringComparison.Ordinal));
        // Antigen names are case-sensitive: fyb is not Fyb.
        Assert.Contains(problems, p => p.Contains("\"fyb\"", StringComparison.Ordinal));
        Assert.Contains(problems, p => p.Contains("XX*01 has no gene", StringComparison.Ordinal));
        Assert.Throws<InvalidDataException>(() => IsbtAlleleCatalog.Parse(json));
    }

    [Theory]
    [InlineData("FY", "FY*01", "FY*02N.01", "Fya+ Fyb-")]
    [InlineData("FY", "FY*02M.01", "FY*02", "Fya- Fyb+")]
    [InlineData("JK", "JK*02N.01", "JK*02N.01", "Jka- Jkb-")]
    [InlineData("KEL", "KEL*02", "KEL*02.06", "K- k+ Kpa- Kpb+ Jsa+ Jsb+")]
    [InlineData("KEL", "KEL*01.01", "KEL*02", "K+ k+ Kpa- Kpb+ Jsa- Jsb+")]
    [InlineData("RHCE", "RHCE*02", "RHCE*03", "C+ c+ E+ e+")]
    [InlineData("RHD", "RHD*01N.01", "RHD*08N.01", "D-")]
    [InlineData("GYPB", "GYPB*01N", "GYPB*01N", "S- s- U-")]
    [InlineData("DI", "DI*02", "DI*02", "Dia- Dib+")]
    [InlineData("CO", "CO*01.01", "CO*02", "Coa+ Cob+")]
    [InlineData("LU", "LU*02", "LU*02", "Lua- Lub+")]
    public void Predict_SampleOfEntries(string gene, string a1, string a2, string expected)
    {
        var p = IsbtAlleleCatalog.Default.Predict(gene, a1, a2);
        Assert.Empty(p.UnknownAlleles);
        Assert.Equal(expected, string.Join(" ", p.Antigens.Select(kv => kv.Key + kv.Value)));
    }

    [Fact]
    public void Predict_UnknownPartialAndSingleAlleles()
    {
        var catalog = IsbtAlleleCatalog.Default;
        var unknown = catalog.Predict("DO", "DO*01", "DO*99.99");
        Assert.Equal(new[] { "DO*99.99" }, unknown.UnknownAlleles);
        Assert.Empty(unknown.Antigens);
        // DEL predicts nothing for D.
        Assert.Empty(catalog.Predict("RHD", "RHD*01EL.01", "RHD*01N.01").Antigens);
        // One allele: only the antigens it encodes, no negatives.
        Assert.Equal("Fya+", string.Join(" ", catalog.Predict("FY", "FY*01", null).Antigens.Select(kv => kv.Key + kv.Value)));
        // Allele without the prefix.
        Assert.Equal("Jka+ Jkb+", string.Join(" ", catalog.Predict("JK", "01", "02").Antigens.Select(kv => kv.Key + kv.Value)));
    }

    /// <summary>
    /// Existing predictions are unchanged: the pattern rules run first and the catalog only adds antigens
    /// they did not predict. These are the genotype strings the earlier tests and seeds use.
    /// </summary>
    [Theory]
    [InlineData("RHCE*ce/ce")]
    [InlineData("FY*01/FY*02N.01")]
    [InlineData("FY*02N.01/FY*02N.01; JK*01/JK*02")]
    [InlineData("KEL*02/KEL*02")]
    [InlineData("JK*01N/JK*02N")]
    [InlineData("RHD*DAR; RHCE*ceAR")]
    [InlineData("GYPA*01/GYPA*02; GYPB*03/GYPB*04")]
    [InlineData("R1R2 Fy(a-b+)")]
    public void ExistingPredictions_AreUnchanged(string genotype)
    {
        var rulesOnly = PatientTypingParser.PredictFromGenotype(genotype, useCatalog: false);
        var withCatalog = PatientTypingParser.PredictFromGenotype(genotype);
        foreach (var (ag, value) in rulesOnly)
            Assert.Equal(value, withCatalog[ag]);
        // The parse used by the analysis gives the same predictions as the catalog-backed prediction.
        Assert.Equal(withCatalog, PatientTypingParser.Parse(null, null, null, genotype).PredictedAntigens);
    }

    [Fact]
    public void GenotypeField_GainsNewSystemsFromTheCatalog()
    {
        var predicted = PatientTypingParser.Parse(null, null, null, "DI*01/DI*02; DO*02/DO*02; KEL*02/KEL*02.03").PredictedAntigens;
        Assert.Equal("+", predicted["Dia"]);
        Assert.Equal("+", predicted["Dib"]);
        Assert.Equal("-", predicted["Doa"]);
        Assert.Equal("+", predicted["Dob"]);
        Assert.Equal("+", predicted["Kpa"]);
        Assert.Equal("+", predicted["Kpb"]);
        // KEL k came from the pattern rules and stays as they predicted it.
        Assert.Equal("+", predicted["k"]);
        Assert.Equal("-", predicted["K"]);
    }
}
