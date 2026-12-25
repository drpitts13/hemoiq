using System;
using System.Collections.Generic;
using System.Linq;

namespace HemoIQ.Services
{
    /// <summary>One grade change on the Reactions grid: a cell's phase (IS, C37, AHG, CC or an extra phase name) from one grade to another.</summary>
    public sealed record GradeEdit(string CellNumber, string Phase, string Before, string After);

    /// <summary>
    /// Undo and redo for unsaved Reactions-grid edits: a command stack of steps, each a list of
    /// <see cref="GradeEdit"/>s that are undone together (one typed grade, or a whole paste, Fill 0s or
    /// clear). Pure: it records and hands back edits; the view model applies them. History starts empty
    /// at each load or save (<see cref="Reset"/>), and <see cref="IsAtSavePoint"/> says whether undoing has
    /// brought the grid back to what is stored.
    /// </summary>
    public sealed class GridEditHistory
    {
        public const int MaxSteps = 500;

        private readonly List<IReadOnlyList<GradeEdit>> _undo = new();
        private readonly Stack<IReadOnlyList<GradeEdit>> _redo = new();
        private List<GradeEdit>? _batch;
        private int _batchDepth;
        /// <summary>Undo depth at the last load or save; -1 once that state can no longer be reached.</summary>
        private int _savePoint;

        public bool CanUndo => _undo.Count > 0 && _batch == null;
        public bool CanRedo => _redo.Count > 0 && _batch == null;
        public int UndoCount => _undo.Count;
        public int RedoCount => _redo.Count;

        /// <summary>True when the edits since the last load or save have all been undone (or redone back to it).</summary>
        public bool IsAtSavePoint => _savePoint == _undo.Count;

        /// <summary>Raised after every change to the stacks, for command state.</summary>
        public event EventHandler? Changed;

        /// <summary>Forgets every step: the grid was loaded, saved, or moved to another run.</summary>
        public void Reset()
        {
            _undo.Clear();
            _redo.Clear();
            _batch = null;
            _batchDepth = 0;
            _savePoint = 0;
            OnChanged();
        }

        /// <summary>Records one edit as its own step, or into the open batch. A change to the same grade is ignored.</summary>
        public void Record(GradeEdit edit)
        {
            if (string.Equals(edit.Before, edit.After, StringComparison.Ordinal)) return;
            if (_batch != null)
            {
                _batch.Add(edit);
                return;
            }
            Push(new[] { edit });
        }

        /// <summary>Groups every edit recorded until the returned scope is disposed into one undo step. Scopes nest.</summary>
        public IDisposable BeginBatch()
        {
            if (_batchDepth++ == 0) _batch = new List<GradeEdit>();
            return new BatchScope(this);
        }

        private void EndBatch()
        {
            if (_batchDepth == 0) return;
            if (--_batchDepth > 0) return;
            var batch = _batch!;
            _batch = null;
            if (batch.Count > 0) Push(batch);
            else OnChanged();
        }

        private void Push(IReadOnlyList<GradeEdit> step)
        {
            _undo.Add(step);
            // A new edit after undoing past the save point makes the stored state unreachable by redo.
            if (_redo.Count > 0 && _savePoint > _undo.Count - 1) _savePoint = -1;
            _redo.Clear();
            if (_undo.Count > MaxSteps)
            {
                _undo.RemoveAt(0);
                _savePoint = _savePoint > 0 ? _savePoint - 1 : -1;
            }
            OnChanged();
        }

        /// <summary>
        /// Takes the last step off the undo stack. Returns the edits to apply to undo it (each reversed,
        /// last edit first), or an empty list when there is nothing to undo.
        /// </summary>
        public IReadOnlyList<GradeEdit> Undo()
        {
            if (!CanUndo) return Array.Empty<GradeEdit>();
            var step = _undo[^1];
            _undo.RemoveAt(_undo.Count - 1);
            _redo.Push(step);
            OnChanged();
            return step.Reverse().Select(e => e with { Before = e.After, After = e.Before }).ToList();
        }

        /// <summary>Re-applies the last undone step. Returns its edits in their original order, or an empty list.</summary>
        public IReadOnlyList<GradeEdit> Redo()
        {
            if (!CanRedo) return Array.Empty<GradeEdit>();
            var step = _redo.Pop();
            _undo.Add(step);
            OnChanged();
            return step;
        }

        private void OnChanged() => Changed?.Invoke(this, EventArgs.Empty);

        private sealed class BatchScope : IDisposable
        {
            private GridEditHistory? _owner;
            public BatchScope(GridEditHistory owner) => _owner = owner;
            public void Dispose()
            {
                _owner?.EndBatch();
                _owner = null;
            }
        }
    }
}
