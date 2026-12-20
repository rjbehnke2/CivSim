using System;
using System.Collections.Generic;

namespace CivSim.Core.Cohorts
{
    /// <summary>A notable event a cohort lived through (famine, plague, conquest...). Feeds formative history.</summary>
    public struct CohortEvent
    {
        /// <summary>World-unique event id, the same id space as PromotionRequest.CauseEventId (chronicle causal links).</summary>
        public ulong Id;
        /// <summary>Index into WorldDefs.Events.</summary>
        public int Type;
        /// <summary>Absolute season index (4 per year).</summary>
        public int Season;
        /// <summary>0..1. Exposure (fraction deeply marked) = Severity * def.Exposure.</summary>
        public double Severity;
        /// <summary>Who did it, when someone did (the conqueror, the taxing polity). -1 when not applicable.</summary>
        public int OtherParty;
    }

    /// <summary>
    /// Fixed-capacity ring buffer of a cohort's notable events, kept in recording order (oldest first).
    /// Record events in season order; formative filtering assumes it.
    /// </summary>
    public sealed class CohortHistory
    {
        public const int DefaultCapacity = 64;

        private readonly CohortEvent[] _items;
        private int _start, _count;

        public CohortHistory(int capacity = DefaultCapacity)
        {
            if (capacity < 1) throw new ArgumentOutOfRangeException("capacity");
            _items = new CohortEvent[capacity];
        }

        public int Capacity { get { return _items.Length; } }
        public int Count { get { return _count; } }

        /// <summary>i = 0 is the oldest event still held.</summary>
        public CohortEvent this[int i]
        {
            get
            {
                if (i < 0 || i >= _count) throw new ArgumentOutOfRangeException("i");
                return _items[(_start + i) % _items.Length];
            }
        }

        /// <summary>Append an event, overwriting the oldest when full.</summary>
        public void Record(CohortEvent e)
        {
            if (!(e.Severity >= 0 && e.Severity <= 1)) throw new ArgumentOutOfRangeException("e", "Severity must be in [0, 1].");
            if (_count > 0 && e.Season < this[_count - 1].Season)
                throw new ArgumentException("Events must be recorded in season order.");
            if (_count < _items.Length) { _items[(_start + _count) % _items.Length] = e; _count++; }
            else { _items[_start] = e; _start = (_start + 1) % _items.Length; }
        }

        public void Clear() { _start = 0; _count = 0; }

        /// <summary>Events in chronological order (a copy).</summary>
        public List<CohortEvent> ToList()
        {
            var l = new List<CohortEvent>(_count);
            for (int i = 0; i < _count; i++) l.Add(this[i]);
            return l;
        }
    }
}
