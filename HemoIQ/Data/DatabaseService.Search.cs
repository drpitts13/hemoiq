using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Data.Common;
using Microsoft.Data.Sqlite;
using HemoIQ.Data.Providers;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.Data
{
    /// <summary>Searching panel cells by antigen profile.</summary>
    public partial class DatabaseService
    {
        // ── Search ────────────────────────────────────────────────────────────

        public List<(Panel panel, PanelCell cell)> SearchCellsByProfile(
            Dictionary<string, string> antigenCriteria,
            string? positiveZygosity = null)
        {
            var whereClauses = new List<string>();
            int param = 0;
            var parameters = new List<(string name, string value)>();
            var requireHomo = string.Equals(positiveZygosity, AntigenConstants.ZygosityHomozygous,
                StringComparison.OrdinalIgnoreCase);
            var requireHet = string.Equals(positiveZygosity, AntigenConstants.ZygosityHeterozygous,
                StringComparison.OrdinalIgnoreCase);

            foreach (var kvp in antigenCriteria)
            {
                if (kvp.Value != "+" && kvp.Value != "-") continue;
                if (kvp.Value == "+")
                {
                    if (!TryAddAntigenPositiveClause(kvp.Key, whereClauses, parameters, ref param))
                        continue;
                }
                else if (!TryAddAntigenEqualsClause(kvp.Key, kvp.Value, whereClauses, parameters, ref param))
                {
                    continue;
                }
            }
            if (whereClauses.Count == 0) return new();

            var where = string.Join(" AND ", whereClauses);
            using var cmd = CreateCommand();
            cmd.CommandText = $@"
                SELECT p.*, pc.*
                FROM panel_cells pc
                JOIN panels p ON pc.panel_id = p.panel_id
                WHERE {where}
                ORDER BY p.name, pc.cell_number";
            foreach (var (name, value) in parameters)
                cmd.Parameters.AddWithValue(name, value);

            var results = new List<(Panel, PanelCell)>();
            var cells = new List<PanelCell>();
            using (var r = cmd.ExecuteReader())
            {
                while (r.Read())
                {
                    var panel = new Panel
                    {
                        PanelId = r.GetInt32(r.GetOrdinal("panel_id")),
                        Name = r.GetString(r.GetOrdinal("name")),
                        LotNumber = r.IsDBNull(r.GetOrdinal("lot_number")) ? null : r.GetString(r.GetOrdinal("lot_number")),
                        Vendor = r.IsDBNull(r.GetOrdinal("vendor")) ? null : r.GetString(r.GetOrdinal("vendor")),
                    };
                    var cell = ReadPanelCell(r);
                    results.Add((panel, cell));
                    cells.Add(cell);
                }
            }
            AttachExtraAntigens(cells);
            if (!requireHomo && !requireHet) return results;
            return results
                .Where(item => MatchesRequestedZygosity(item.Item2, antigenCriteria, requireHomo))
                .ToList();
        }

        private static bool MatchesRequestedZygosity(
            PanelCell cell,
            Dictionary<string, string> antigenCriteria,
            bool requireHomo)
        {
            foreach (var kvp in antigenCriteria)
            {
                if (kvp.Value != "+") continue;
                if (!AntigenConstants.AntitheticalPairs.ContainsKey(kvp.Key))
                    continue;
                if (requireHomo)
                {
                    if (!cell.IsHomozygousFor(kvp.Key)) return false;
                }
                else if (!cell.HasTypedAntigen(kvp.Key) ||
                         !AntigenConstants.AntitheticalPairs.TryGetValue(kvp.Key, out var partner) ||
                         !cell.HasTypedAntigen(partner) ||
                         cell.GetAntigen(partner) != "+")
                {
                    return false;
                }
            }
            return true;
        }

        private static bool TryAddAntigenPositiveClause(
            string antigen,
            List<string> whereClauses,
            List<(string name, string value)> parameters,
            ref int param)
        {
            if (AntigenConstants.IsStandard(antigen))
            {
                var pPlus = $"$v{param++}";
                var pHomo = $"$v{param++}";
                parameters.Add((pPlus, "+"));
                parameters.Add((pHomo, AntigenConstants.AntigenHomozygous));
                var col = AntigenMapper.GetColumn(antigen);
                whereClauses.Add($"pc.{col} IN ({pPlus}, {pHomo})");
                return true;
            }

            if (AntigenConstants.IsWarehouse(antigen))
            {
                var pPlus = $"$v{param++}";
                var pHomo = $"$v{param++}";
                var agName = $"$ag{param++}";
                parameters.Add((pPlus, "+"));
                parameters.Add((pHomo, AntigenConstants.AntigenHomozygous));
                parameters.Add((agName, antigen));
                whereClauses.Add($@"
                        EXISTS (
                            SELECT 1 FROM panel_cell_extra_antigens x
                            WHERE x.cell_id = pc.id
                              AND x.antigen_name = {agName}
                              AND x.value IN ({pPlus}, {pHomo})
                        )");
                return true;
            }

            return false;
        }

        private static bool TryAddAntigenEqualsClause(
            string antigen,
            string value,
            List<string> whereClauses,
            List<(string name, string value)> parameters,
            ref int param)
        {
            if (AntigenConstants.IsStandard(antigen))
            {
                var pName = $"$v{param++}";
                parameters.Add((pName, value));
                var col = AntigenMapper.GetColumn(antigen);
                whereClauses.Add($"pc.{col} = {pName}");
                return true;
            }

            if (AntigenConstants.IsWarehouse(antigen))
            {
                var pName = $"$v{param++}";
                var agName = $"$ag{param++}";
                parameters.Add((pName, value));
                parameters.Add((agName, antigen));
                whereClauses.Add($@"
                        EXISTS (
                            SELECT 1 FROM panel_cell_extra_antigens x
                            WHERE x.cell_id = pc.id
                              AND x.antigen_name = {agName}
                              AND x.value = {pName}
                        )");
                return true;
            }

            return false;
        }
    }
}
