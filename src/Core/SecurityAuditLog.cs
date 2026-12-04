using System;
using System.Collections.Generic;

namespace NexLink.Core
{
    public class AuditLogEntry
    {
        public string Time { get; set; }
        public string Level { get; set; } // info | warn | alert
        public string Event { get; set; }
        public string Detail { get; set; }
    }

    /// <summary>
    /// Thread-safe ring buffer of recent security, pairing, and remote control events.
    /// </summary>
    public class SecurityAuditLog
    {
        private readonly object _lock = new object();
        private readonly List<AuditLogEntry> _entries = new List<AuditLogEntry>();
        private const int MaxEntries = 60;

        public void Add(string level, string ev, string detail)
        {
            lock (_lock)
            {
                _entries.Insert(0, new AuditLogEntry
                {
                    Time = DateTime.Now.ToString("HH:mm:ss"),
                    Level = level ?? "info",
                    Event = ev ?? "",
                    Detail = detail ?? ""
                });
                if (_entries.Count > MaxEntries)
                {
                    _entries.RemoveRange(MaxEntries, _entries.Count - MaxEntries);
                }
            }
        }

        public List<AuditLogEntry> GetAll()
        {
            lock (_lock)
            {
                return new List<AuditLogEntry>(_entries);
            }
        }

        public void Clear()
        {
            lock (_lock)
            {
                _entries.Clear();
            }
        }
    }
}
