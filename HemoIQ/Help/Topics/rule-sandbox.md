# Rule sandbox

**Rules → Sandbox…** lets a Supervisor or Administrator try a proposed rule set on past cases before changing the real rules.

1. The grid starts with a copy of the current rules. Edit the copy: change rule-out cell counts, allow heterozygous cells, add or delete rows. The real rules are not changed.
2. Choose the cases: **Specimens created from … to …**, or a list of accession numbers. At most 500 cases run at once.
3. **Run sandbox** analyzes each case twice in memory, with the current rules and with the proposed rules. Each case uses its own identification-rule override (an analysis that was set to 1+1, for example) exactly as Run Analysis does, with one copy of the lab settings for the whole run.

The table shows each case's suspected antibodies under both rule sets, the number of ruled-out antibodies under each, whether the confirmed final identification agrees (each confirmed antibody suspected and none ruled out), and what changed. A case where the proposed rules would rule out an antibody that was confirmed is marked **RULES OUT A CONFIRMED ANTIBODY**. The summary counts cases changed, rule-outs and suspected antibodies added or removed, and final-ID agreement lost or gained.

Nothing is saved: no rule, rule-out, suspected list or analysis snapshot. The only record is one audit entry (rule_sandbox_run) with the scope and the counts. To adopt the proposed rules, change them on the Rules tab, where every change is audited.
