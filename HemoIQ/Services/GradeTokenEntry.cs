using System;
using System.Collections.Generic;
using System.Linq;
using HemoIQ.Models;

namespace HemoIQ.Services
{
    /// <summary>What a typed character did in keyboard grading mode.</summary>
    public enum GradeTokenOutcome
    {
        /// <summary>The character finished a grade: record <see cref="GradeTokenStep.Grade"/> and move on.</summary>
        Grade,
        /// <summary>The character started or continued a spelling that is not finished yet (e.g. "ne" of a lab's "neg").</summary>
        Pending,
        /// <summary>The character was the optional rest of the grade just recorded ("+" after 1, "T" after N): ignored.</summary>
        Swallowed,
        /// <summary>No grade on the lab's scale is spelled that way.</summary>
        Rejected,
    }

    public readonly record struct GradeTokenStep(GradeTokenOutcome Outcome, string? Grade = null);

    /// <summary>
    /// Keyboard grading mode (round 2 #40): reads typed grade tokens (0, w, w+, 1+ … 4+, MF, H, NT and the
    /// lab's synonyms) one character at a time. A grade is recorded as soon as the characters typed can only
    /// mean that grade, so "1" records 1+ and the "+" that follows is ignored; a lab synonym that shares its
    /// first letters with another grade waits until it is unambiguous (or Enter/Tab/Space finishes it).
    /// Grades off the lab's scale are not offered. Pure: the Reactions grid feeds it and moves the cell.
    /// </summary>
    public sealed class GradeTokenEntry
    {
        private readonly List<(string Spelling, string Grade)> _spellings;
        private string _buffer = string.Empty;
        private List<string> _tail = new();

        public GradeTokenEntry(GradeScale scale)
        {
            Scale = scale;
            var all = new List<(string, string)>();
            void Add(string spelling, string grade)
            {
                if (string.IsNullOrWhiteSpace(spelling) || !scale.Allows(grade)) return;
                var s = spelling.Trim().ToLowerInvariant();
                if (!all.Contains((s, grade))) all.Add((s, grade));
            }
            foreach (var g in ReactionGrade.All) Add(g, g);
            Add("w", ReactionGrade.Weak);
            Add("1", ReactionGrade.One);
            Add("2", ReactionGrade.Two);
            Add("3", ReactionGrade.Three);
            Add("4", ReactionGrade.Four);
            Add("m", ReactionGrade.MixedField);
            Add("n", ReactionGrade.NotTested);
            foreach (var (word, grade) in scale.Synonyms) Add(word, grade);
            _spellings = all;
        }

        public GradeScale Scale { get; }

        /// <summary>The unfinished characters typed so far (shown on the status line).</summary>
        public string Pending => _buffer;

        /// <summary>Forgets an unfinished spelling and the optional rest of the last grade (on moving to another cell with the mouse).</summary>
        public void Reset()
        {
            _buffer = string.Empty;
            _tail.Clear();
        }

        /// <summary>Feeds one typed character.</summary>
        public GradeTokenStep Feed(char typed)
        {
            var c = char.ToLowerInvariant(typed);
            if (_buffer.Length == 0 && _tail.Count > 0)
            {
                var rest = _tail.Where(t => t[0] == c).Select(t => t[1..]).ToList();
                if (rest.Count > 0)
                {
                    _tail = rest.Where(t => t.Length > 0).ToList();
                    return new(GradeTokenOutcome.Swallowed);
                }
                _tail.Clear();
            }

            var candidate = _buffer + c;
            var matches = _spellings.Where(s => s.Spelling.StartsWith(candidate, StringComparison.Ordinal)).ToList();
            if (matches.Count == 0)
            {
                if (_buffer.Length == 0) return new(GradeTokenOutcome.Rejected);
                // The unfinished spelling went nowhere: start again from this character.
                _buffer = string.Empty;
                var again = Feed(typed);
                return again.Outcome == GradeTokenOutcome.Rejected ? new(GradeTokenOutcome.Rejected) : again;
            }

            var grades = matches.Select(m => m.Grade).Distinct(StringComparer.Ordinal).ToList();
            if (grades.Count == 1)
            {
                // Only one grade starts this way: record it now; what is left of its spellings is optional.
                var grade = grades[0];
                _tail = matches.Select(m => m.Spelling[candidate.Length..]).Where(t => t.Length > 0).ToList();
                _buffer = string.Empty;
                return new(GradeTokenOutcome.Grade, grade);
            }
            _buffer = candidate;
            return new(GradeTokenOutcome.Pending);
        }

        /// <summary>Enter, Tab or Space: finishes an unfinished spelling that is already a whole word ("n" when "neg" also exists), else null.</summary>
        public string? Finish()
        {
            if (_buffer.Length == 0) return null;
            var exact = _spellings.FirstOrDefault(s => s.Spelling == _buffer);
            _buffer = string.Empty;
            _tail.Clear();
            return exact.Grade;
        }

        /// <summary>Backspace: removes the last unfinished character; false when there was none (the grid then goes back a cell).</summary>
        public bool Backspace()
        {
            _tail.Clear();
            if (_buffer.Length == 0) return false;
            _buffer = _buffer[..^1];
            return true;
        }

        // ── Moving through the grid ─────────────────────────────────────────

        /// <summary>The cell after (row, phase): the next phase on the row, else the first phase of the next row; null at the end.</summary>
        public static (int Row, string Phase)? Next(int row, string phase, IReadOnlyList<string> phases, int rowCount)
        {
            var i = IndexOf(phases, phase);
            if (i < 0 || row < 0) return null;
            if (i < phases.Count - 1) return (row, phases[i + 1]);
            return row < rowCount - 1 ? (row + 1, phases[0]) : null;
        }

        /// <summary>The cell before (row, phase): the previous phase on the row, else the last phase of the row above; null at the start.</summary>
        public static (int Row, string Phase)? Previous(int row, string phase, IReadOnlyList<string> phases)
        {
            var i = IndexOf(phases, phase);
            if (i < 0 || row < 0) return null;
            if (i > 0) return (row, phases[i - 1]);
            return row > 0 ? (row - 1, phases[^1]) : null;
        }

        private static int IndexOf(IReadOnlyList<string> phases, string phase)
        {
            for (var i = 0; i < phases.Count; i++)
                if (string.Equals(phases[i], phase, StringComparison.Ordinal)) return i;
            return -1;
        }
    }
}
