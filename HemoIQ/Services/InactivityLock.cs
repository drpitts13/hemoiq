using System;

namespace HemoIQ.Services
{
    /// <summary>
    /// Decides when the session locks for inactivity (HIPAA workstation safeguard). The window
    /// reports keyboard and mouse activity; a timer asks <see cref="ShouldLock"/>. Zero minutes
    /// turns the lock off. While locked, patient data is hidden until the user unlocks; when the
    /// lab chooses it, Windows itself is locked too, so unlocking needs the Windows password.
    /// </summary>
    public sealed class InactivityLock
    {
        public const int MaxMinutes = 240;

        private DateTime _lastActivityUtc;

        public InactivityLock(DateTime nowUtc) => _lastActivityUtc = nowUtc;

        public bool IsLocked { get; private set; }

        public DateTime LastActivityUtc => _lastActivityUtc;

        /// <summary>Keyboard or mouse input. Ignored while locked, so input behind the lock screen cannot extend the session.</summary>
        public void Activity(DateTime nowUtc)
        {
            if (!IsLocked) _lastActivityUtc = nowUtc;
        }

        public bool ShouldLock(DateTime nowUtc, int minutes) =>
            !IsLocked && minutes > 0 && nowUtc - _lastActivityUtc >= TimeSpan.FromMinutes(Math.Min(minutes, MaxMinutes));

        public void Lock() => IsLocked = true;

        public void Unlock(DateTime nowUtc)
        {
            IsLocked = false;
            _lastActivityUtc = nowUtc;
        }
    }
}
