using System;
using System.Collections.Generic;
using HemoIQ.Services.Analysis;

namespace HemoIQ.Services
{
    /// <summary>
    /// Loads every embedded data table once at startup and reports the ones that fail validation
    /// (unknown antigens, duplicate entries, missing source). A failing table is logged; the feature that
    /// uses it then reports the error when it is opened. EmbeddedDataTests checks that all tables load.
    /// </summary>
    public static class EmbeddedDataValidation
    {
        public static List<string> Problems()
        {
            var problems = new List<string>();
            Check(problems, "antibody-priors.json", () => _ = AntibodyPriorTable.Default);
            Check(problems, "isbt-allele-catalog.json", () => _ = IsbtAlleleCatalog.Default);
            Check(problems, "antigen-frequencies.json", () => _ = AntigenFrequencyTable.Default);
            return problems;
        }

        private static void Check(List<string> problems, string name, Action load)
        {
            try { load(); }
            catch (Exception ex) when (ex is System.IO.InvalidDataException or System.Text.Json.JsonException
                                           or InvalidOperationException or KeyNotFoundException)
            {
                problems.Add($"Embedded data table {name} failed validation: {ex.Message}");
            }
        }
    }
}
