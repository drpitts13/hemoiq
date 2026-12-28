using System;
using System.Collections.Generic;
using System.Linq;
using HemoIQ.Data;

namespace HemoIQ.Services
{
    /// <summary>What a set of changes from other workstations means for this one (#21).</summary>
    /// <param name="Specimens">Accessions that changed (specimen-level entries).</param>
    /// <param name="Panels">Panel ids (as text) that changed.</param>
    /// <param name="Patients">MRNs that changed.</param>
    /// <param name="RulesChanged">An analysis rule was added, changed or deleted.</param>
    /// <param name="UsersChanged">Users or role permissions changed (the session should be re-read).</param>
    /// <param name="OpenRecordWarning">A warning when a record open on this workstation changed, else null.</param>
    public sealed record LiveRefreshPlan(
        IReadOnlySet<string> Specimens, IReadOnlySet<string> Panels, IReadOnlySet<string> Patients,
        bool RulesChanged, bool UsersChanged, string? OpenRecordWarning)
    {
        public bool Any => Specimens.Count > 0 || Panels.Count > 0 || Patients.Count > 0 || RulesChanged || UsersChanged;
    }

    /// <summary>
    /// Live refresh on a shared SQL Server database (#21): the main window polls
    /// <see cref="DatabaseService.PollExternalChanges"/> every <see cref="Models.LabSettings.LiveRefreshSeconds"/>
    /// seconds and <see cref="Plan"/> turns the changes into what to refresh, and a warning when the record
    /// open on this workstation was changed. Open edits are never reloaded under the user: the save
    /// itself is refused by optimistic concurrency (#22), and the warning says so in advance.
    /// </summary>
    public static class LiveRefresh
    {
        public const int DefaultSeconds = 15;
        public const int MinSeconds = 5;
        public const int MaxSeconds = 600;

        /// <summary>Audited events that record something done without changing a record: they do not refresh or warn.</summary>
        public static readonly IReadOnlySet<string> NonChangeActions = new HashSet<string>(StringComparer.Ordinal)
        {
            "report_output", AuditChain.VerifyAuditAction, ConsistencyReport.AuditAction, "export_deidentified",
            "lis_message_sent", "lis_message_failed", "backup_completed", "backup_failed", ReauthenticationGate.FailedAuditAction,
            "rule_sandbox_run", "sign_in", "sign_in_failed", "sign_out",
        };

        /// <summary>0 (off), or the interval kept within <see cref="MinSeconds"/>..<see cref="MaxSeconds"/>.</summary>
        public static int ClampSeconds(int seconds) =>
            seconds <= 0 ? 0 : Math.Clamp(seconds, MinSeconds, MaxSeconds);

        /// <param name="openSpecimen">The accession open on this workstation (Specimens, Reactions or Analysis), if any.</param>
        /// <param name="openPanelId">The panel open on the Panels tab, if any.</param>
        public static LiveRefreshPlan Plan(IReadOnlyList<DatabaseChange> changes, string? openSpecimen, int? openPanelId)
        {
            ArgumentNullException.ThrowIfNull(changes);
            var specimens = new HashSet<string>(StringComparer.Ordinal);
            var panels = new HashSet<string>(StringComparer.Ordinal);
            var patients = new HashSet<string>(StringComparer.Ordinal);
            var rules = false;
            var users = false;
            changes = changes.Where(c => !NonChangeActions.Contains(c.Action)).ToList();
            foreach (var c in changes)
            {
                if (string.IsNullOrEmpty(c.EntityId) && c.EntityType is not ("rule" or "rules" or "user" or "role_permissions")) continue;
                switch (c.EntityType)
                {
                    case "specimen": specimens.Add(c.EntityId!); break;
                    case "panel": panels.Add(c.EntityId!); break;
                    case "patient": patients.Add(c.EntityId!); break;
                    case "rule": case "rules": rules = true; break;
                    case "user": case "role_permissions": users = true; break;
                }
            }

            string? warning = null;
            if (openSpecimen != null && specimens.Contains(openSpecimen))
            {
                var last = changes.Last(c => c.EntityType == "specimen" && c.EntityId == openSpecimen);
                warning = $"Specimen {openSpecimen} was changed at another workstation ({Describe(last.Action)} by {last.Operator} at {last.LocalTime}). " +
                          "Reopen it to see the change; a save based on what is on screen now will be refused.";
            }
            else if (openPanelId is int pid && panels.Contains(pid.ToString(System.Globalization.CultureInfo.InvariantCulture)))
            {
                var key = pid.ToString(System.Globalization.CultureInfo.InvariantCulture);
                var last = changes.Last(c => c.EntityType == "panel" && c.EntityId == key);
                warning = $"Panel #{key} was changed at another workstation ({Describe(last.Action)} by {last.Operator} at {last.LocalTime}). " +
                          "Reopen it to see the change; a save based on what is on screen now will be refused.";
            }
            return new LiveRefreshPlan(specimens, panels, patients, rules, users, warning);
        }

        /// <summary>An audit action in words ("confirm_final_call" becomes "confirm final call").</summary>
        public static string Describe(string action) => action.Replace('_', ' ');
    }
}
