using System;
using System.Collections.Generic;
using CivSim.Core.Rng;

namespace CivSim.Core.Cohorts
{
    /// <summary>
    /// How many members of a cohort (or slice) hold each idea (M6): a small list sorted by idea id. Beliefs are
    /// exclusive (a person holds at most one, so belief counts sum to at most the cohort's count); customs are
    /// independent marginals, like trait counts. Every population operation (take, absorb, carve) moves counts
    /// exactly, so ideas are conserved the same way people are.
    /// </summary>
    public sealed class IdeaSet
    {
        private readonly List<int> _ids = new List<int>();
        private readonly List<long> _counts = new List<long>();
        private readonly List<bool> _belief = new List<bool>();

        public int Count { get { return _ids.Count; } }
        public int IdAt(int i) { return _ids[i]; }
        public long CountAt(int i) { return _counts[i]; }
        public bool IsBeliefAt(int i) { return _belief[i]; }

        public long Get(int id)
        {
            int i = _ids.BinarySearch(id);
            return i >= 0 ? _counts[i] : 0;
        }

        /// <summary>Add (or with a negative k remove) holders; entries that reach zero are dropped.</summary>
        public void Add(int id, bool belief, long k)
        {
            if (k == 0) return;
            int i = _ids.BinarySearch(id);
            if (i < 0)
            {
                if (k < 0) return;
                i = ~i;
                _ids.Insert(i, id); _counts.Insert(i, k); _belief.Insert(i, belief);
                return;
            }
            long v = _counts[i] + k;
            if (v <= 0) { _ids.RemoveAt(i); _counts.RemoveAt(i); _belief.RemoveAt(i); }
            else _counts[i] = v;
        }

        public long BeliefTotal()
        {
            long n = 0;
            for (int i = 0; i < _ids.Count; i++) if (_belief[i]) n += _counts[i];
            return n;
        }

        public void Clear() { _ids.Clear(); _counts.Clear(); _belief.Clear(); }

        public IdeaSet Clone()
        {
            var s = new IdeaSet();
            s._ids.AddRange(_ids); s._counts.AddRange(_counts); s._belief.AddRange(_belief);
            return s;
        }

        public void Merge(IdeaSet o)
        {
            if (o == null) return;
            for (int i = 0; i < o._ids.Count; i++) Add(o._ids[i], o._belief[i], o._counts[i]);
        }

        public void Subtract(IdeaSet o)
        {
            if (o == null) return;
            for (int i = 0; i < o._ids.Count; i++) Add(o._ids[i], o._belief[i], -o._counts[i]);
        }

        /// <summary>The holders among k of n people, removed from this set and returned (see Portion).</summary>
        public IdeaSet TakeShare(long k, long n, Pcg32 rng)
        {
            var s = Portion(k, n, rng);
            Subtract(s);
            return s;
        }

        /// <summary>The holders among k of this set's n people, without removing them: a proportional share by stochastic
        /// rounding (one draw per idea), adjusted so both sides stay consistent: neither the k nor the n - k people hold
        /// more of an idea, or more beliefs, than there are of them.</summary>
        public IdeaSet Portion(long k, long n, Pcg32 rng)
        {
            var s = new IdeaSet();
            if (_ids.Count == 0 || k <= 0 || n <= 0) return s;
            if (k > n) k = n;
            long rest = n - k;
            double f = (double)k / n;
            var take = new long[_ids.Count];
            long beliefs = 0, beliefsHeld = 0;
            for (int i = 0; i < _ids.Count; i++)
            {
                double x = _counts[i] * f, fl = Math.Floor(x);
                long m = (long)fl + (rng.NextDouble() < x - fl ? 1 : 0);
                long c = Math.Min(_counts[i], n);
                m = Math.Max(Math.Max(0, c - rest), Math.Min(m, Math.Min(c, k)));
                take[i] = m;
                if (_belief[i]) { beliefs += m; beliefsHeld += c; }
            }
            // Beliefs: at most k in the share and at most n - k left behind.
            long tooMany = beliefs - k, tooFew = (beliefsHeld - beliefs) - rest;
            for (int i = _ids.Count - 1; i >= 0 && tooMany > 0; i--)
            {
                if (!_belief[i]) continue;
                long floor = Math.Max(0, Math.Min(_counts[i], n) - rest);
                long d = Math.Min(tooMany, take[i] - floor);
                if (d > 0) { take[i] -= d; tooMany -= d; }
            }
            for (int i = 0; i < _ids.Count && tooFew > 0; i++)
            {
                if (!_belief[i]) continue;
                long room = Math.Min(Math.Min(_counts[i], n), k) - take[i];
                long d = Math.Min(tooFew, room);
                if (d > 0) { take[i] += d; tooFew -= d; }
            }
            for (int i = 0; i < _ids.Count; i++)
                if (take[i] > 0) { s._ids.Add(_ids[i]); s._counts.Add(take[i]); s._belief.Add(_belief[i]); }
            return s;
        }

        /// <summary>Keep counts consistent with a population of n: each at most n, beliefs summing to at most n.</summary>
        public void Clamp(long n)
        {
            for (int i = _ids.Count - 1; i >= 0; i--) if (_counts[i] > n) _counts[i] = n;
            long over = BeliefTotal() - n;
            for (int i = _ids.Count - 1; i >= 0 && over > 0; i--)
            {
                if (!_belief[i]) continue;
                long d = Math.Min(over, _counts[i]);
                _counts[i] -= d; over -= d;
            }
            for (int i = _ids.Count - 1; i >= 0; i--) if (_counts[i] <= 0) { _ids.RemoveAt(i); _counts.RemoveAt(i); _belief.RemoveAt(i); }
        }
    }
}
