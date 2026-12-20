using System;
using System.Windows.Threading;
using HemoIQ.Data;
using HemoIQ.Models;

namespace HemoIQ.ViewModels
{
    /// <summary>
    /// This workstation's editing hold on a panel, patient or rule, for as long as its editor is
    /// open. While it is held, other workstations can only view the record. The hold is renewed in
    /// the background and released on Dispose. See DatabaseService "Editing holds".
    /// </summary>
    public sealed class EditHold : IDisposable
    {
        private readonly DatabaseService _db;
        private readonly DispatcherTimer? _renew;
        private bool _released;

        public HeldRecord Kind { get; }
        public string Id { get; }

        /// <summary>True once the hold lapsed and another workstation took the record.</summary>
        public bool Lost { get; private set; }

        private EditHold(DatabaseService db, HeldRecord kind, string id)
        {
            _db = db;
            Kind = kind;
            Id = id;
            // No dispatcher outside the WPF app (tests): the hold then lasts EditHoldTimeout.
            if (System.Windows.Application.Current?.Dispatcher is { } dispatcher)
            {
                _renew = new DispatcherTimer(DatabaseService.EditHoldRenewInterval, DispatcherPriority.Background,
                    (_, _) => Renew(), dispatcher);
                _renew.Start();
            }
        }

        /// <summary>
        /// Takes the record for editing. Returns the hold, or null with <paramref name="holder"/> set
        /// when another workstation is editing it and it must be shown read-only.
        /// </summary>
        public static EditHold? Begin(DatabaseService db, HeldRecord kind, string id, out RecordHolder? holder)
        {
            holder = db.TryHoldForEditing(kind, id);
            return holder == null ? new EditHold(db, kind, id) : null;
        }

        private void Renew()
        {
            if (_released) return;
            try
            {
                if (!_db.RenewEditHold(Kind, Id)) Lost = true;
            }
            catch (Exception)
            {
                // A dropped connection: the next save reports it, and the hold lapses on its own.
            }
        }

        public void Dispose()
        {
            if (_released) return;
            _released = true;
            _renew?.Stop();
            try
            {
                _db.ReleaseEditHold(Kind, Id);
            }
            catch (Exception)
            {
                // The hold lapses after EditHoldTimeout.
            }
        }

        /// <summary>The notice shown on a record someone else is editing.</summary>
        public static string ReadOnlyNotice(string record, RecordHolder holder) =>
            $"Read-only: {record} is open for editing by {holder.Display}. " +
            "You can view it; to change it, close this and try again when they have finished.";
    }
}
