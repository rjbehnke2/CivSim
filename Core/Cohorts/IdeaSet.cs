using System;
using CivSim.Core.Rng;

namespace CivSim.Core.Cohorts
{
    /// <summary>
    /// How many members of a cohort (or slice) hold each idea (M6): a small list sorted by idea id. Beliefs are
    /// exclusive (a person holds at most one, so belief counts sum to at most the cohort's count); customs are
    /// independent marginals, like trait counts. Every population operation (take, absorb, carve) moves counts
    /// exactly, so ideas are conserved the same way people are.
    /// </summary>
    /// <remarks>M16 performance: plain arrays with a length, shifted by hand (the sets hold a handful of entries, where
    /// List.Insert and RemoveAt cost more in calls than in moves); Merge and Subtract are linear passes; deaths and aging
    /// take shares without allocating. Every count held is positive, which those passes rely on.</remarks>
    public sealed class IdeaSet
    {
        private int[] _ids = Empty<int>.Array;
        private long[] _counts = Empty<long>.Array;
        private bool[] _belief = Empty<bool>.Array;
        private int _n;

        private static class Empty<T> { public static readonly T[] Array = new T[0]; }

        public int Count { get { return _n; } }
        public int IdAt(int i) { if ((uint)i >= (uint)_n) throw new ArgumentOutOfRangeException(nameof(i)); return _ids[i]; }
        public long CountAt(int i) { if ((uint)i >= (uint)_n) throw new ArgumentOutOfRangeException(nameof(i)); return _counts[i]; }
        public bool IsBeliefAt(int i) { if ((uint)i >= (uint)_n) throw new ArgumentOutOfRangeException(nameof(i)); return _belief[i]; }

        private int Find(int id)
        {
            int lo = 0, hi = _n - 1;
            var ids = _ids;
            while (lo <= hi)
            {
                int mid = (lo + hi) >> 1, v = ids[mid];
                if (v == id) return mid;
                if (v < id) lo = mid + 1; else hi = mid - 1;
            }
            return ~lo;
        }

        private void Reserve(int size)
        {
            if (size <= _ids.Length) return;
            int cap = Math.Max(4, Math.Max(size, _ids.Length * 2));
            Array.Resize(ref _ids, cap); Array.Resize(ref _counts, cap); Array.Resize(ref _belief, cap);
        }

        private void InsertAt(int i, int id, long k, bool belief)
        {
            Reserve(_n + 1);
            for (int j = _n; j > i; j--) { _ids[j] = _ids[j - 1]; _counts[j] = _counts[j - 1]; _belief[j] = _belief[j - 1]; }
            _ids[i] = id; _counts[i] = k; _belief[i] = belief; _n++;
        }

        private void RemoveAt(int i)
        {
            for (int j = i; j < _n - 1; j++) { _ids[j] = _ids[j + 1]; _counts[j] = _counts[j + 1]; _belief[j] = _belief[j + 1]; }
            Truncate(_n - 1);
        }

        /// <summary>Drop the entries from n on, zeroing the slots so the arrays depend only on the entries held and the
        /// capacity (snapshots write the whole arrays).</summary>
        private void Truncate(int n)
        {
            if (n >= _n) return;
            Array.Clear(_ids, n, _n - n); Array.Clear(_counts, n, _n - n); Array.Clear(_belief, n, _n - n);
            _n = n;
        }

        private void Append(int id, long k, bool belief)
        {
            Reserve(_n + 1);
            _ids[_n] = id; _counts[_n] = k; _belief[_n] = belief; _n++;
        }

        public long Get(int id)
        {
            int i = Find(id);
            return i >= 0 ? _counts[i] : 0;
        }

        /// <summary>Add (or with a negative k remove) holders; entries that reach zero are dropped.</summary>
        public void Add(int id, bool belief, long k)
        {
            if (k == 0) return;
            int i = Find(id);
            if (i < 0)
            {
                if (k < 0) return;
                InsertAt(~i, id, k, belief);
                return;
            }
            long v = _counts[i] + k;
            if (v <= 0) RemoveAt(i);
            else _counts[i] = v;
        }

        public long BeliefTotal()
        {
            long n = 0;
            for (int i = 0; i < _n; i++) if (_belief[i]) n += _counts[i];
            return n;
        }

        /// <summary>The believers of every belief but `id`, each belief's times its weight (by idea id), added up in id order.</summary>
        public double OtherBelievers(int id, double[] weight)
        {
            double sum = 0;
            var ids = _ids; var counts = _counts; var belief = _belief;
            for (int i = 0, n = _n; i < n; i++)
                if (belief[i] && ids[i] != id) sum += counts[i] * weight[ids[i]];
            return sum;
        }

        public void Clear() { Truncate(0); }

        public IdeaSet Clone()
        {
            var s = new IdeaSet();
            if (_n == 0) return s;
            s.Reserve(_n);
            Array.Copy(_ids, s._ids, _n); Array.Copy(_counts, s._counts, _n); Array.Copy(_belief, s._belief, _n);
            s._n = _n;
            return s;
        }

        // Merge and Subtract: one linear pass over both sorted lists instead of a binary search and an insert or removal
        // per entry. Same result as calling Add for each of o's entries in order: every count held is positive, so an
        // existing entry keeps its belief flag, a new one takes o's, and entries reaching zero go.
        public void Merge(IdeaSet o)
        {
            if (o == null || o._n == 0) return;
            if (ReferenceEquals(o, this)) { for (int i = 0; i < o._n; i++) Add(o._ids[i], o._belief[i], o._counts[i]); return; }
            int n = _n, m = o._n, extra = 0;
            var oi = o._ids;
            for (int i = 0, j = 0; j < m; )
            {
                if (i == n || oi[j] < _ids[i]) { extra++; j++; }
                else if (oi[j] == _ids[i]) { i++; j++; }
                else i++;
            }
            if (extra == 0)
            {
                for (int i = 0, j = 0; j < m; i++) if (_ids[i] == oi[j]) { _counts[i] += o._counts[j]; j++; }
                return;
            }
            Reserve(n + extra);
            // Fill from the back: a = this's last old entry, b = o's last entry, w = the slot written.
            for (int a = n - 1, b = m - 1, w = n + extra - 1; b >= 0; w--)
            {
                if (a >= 0 && _ids[a] > oi[b]) { _ids[w] = _ids[a]; _counts[w] = _counts[a]; _belief[w] = _belief[a]; a--; }
                else if (a >= 0 && _ids[a] == oi[b]) { _ids[w] = _ids[a]; _counts[w] = _counts[a] + o._counts[b]; _belief[w] = _belief[a]; a--; b--; }
                else { _ids[w] = oi[b]; _counts[w] = o._counts[b]; _belief[w] = o._belief[b]; b--; }
            }
            _n = n + extra;
        }

        public void Subtract(IdeaSet o)
        {
            if (o == null || o._n == 0) return;
            if (ReferenceEquals(o, this)) { for (int i = 0; i < o._n; i++) Add(o._ids[i], o._belief[i], -o._counts[i]); return; }
            int n = _n, m = o._n, w = 0, j = 0;
            var oi = o._ids;
            for (int i = 0; i < n; i++)
            {
                int id = _ids[i];
                long v = _counts[i];
                while (j < m && oi[j] < id) j++;
                if (j < m && oi[j] == id) { v -= o._counts[j]; j++; if (v <= 0) continue; }
                if (w != i) { _ids[w] = id; _belief[w] = _belief[i]; }
                _counts[w] = v; w++;
            }
            Truncate(w);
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
            var take = Shares(k, n, rng);
            if (take == null) return s;
            for (int i = 0; i < _n; i++)
                if (take[i] > 0) s.Append(_ids[i], take[i], _belief[i]);
            return s;
        }

        /// <summary>Portion written into <paramref name="into"/> (cleared first) instead of a new set: the same draws.</summary>
        public void PortionInto(long k, long n, Pcg32 rng, IdeaSet into)
        {
            into.Clear();
            var take = Shares(k, n, rng);
            if (take == null) return;
            for (int i = 0; i < _n; i++)
                if (take[i] > 0) into.Append(_ids[i], take[i], _belief[i]);
        }

        /// <summary>TakeShare without allocating: the same draws and counts, with the holders taken written into
        /// <paramref name="into"/> (cleared first) or discarded when it is null.</summary>
        public void TakeShareInto(long k, long n, Pcg32 rng, IdeaSet into)
        {
            into?.Clear();
            var take = Shares(k, n, rng);
            if (take == null) return;
            int count = _n, w = 0;
            for (int i = 0; i < count; i++)
            {
                long m = take[i];
                if (m > 0 && into != null) into.Append(_ids[i], m, _belief[i]);
                long v = _counts[i] - m;
                if (m > 0 && v <= 0) continue;
                if (w != i) { _ids[w] = _ids[i]; _belief[w] = _belief[i]; }
                _counts[w] = v; w++;
            }
            Truncate(w);
        }

        [ThreadStatic] private static long[] _takeScratch;

        /// <summary>Portion's count per entry, in a scratch buffer valid until the next call on this thread; null when
        /// nothing is taken (and no draws are made).</summary>
        private long[] Shares(long k, long n, Pcg32 rng)
        {
            int cnt = _n;
            if (cnt == 0 || k <= 0 || n <= 0) return null;
            if (k > n) k = n;
            long rest = n - k;
            double f = (double)k / n;
            var take = _takeScratch;
            if (take == null || take.Length < cnt) take = _takeScratch = new long[Math.Max(16, cnt * 2)];
            long beliefs = 0, beliefsHeld = 0;
            for (int i = 0; i < cnt; i++)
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
            for (int i = cnt - 1; i >= 0 && tooMany > 0; i--)
            {
                if (!_belief[i]) continue;
                long floor = Math.Max(0, Math.Min(_counts[i], n) - rest);
                long d = Math.Min(tooMany, take[i] - floor);
                if (d > 0) { take[i] -= d; tooMany -= d; }
            }
            for (int i = 0; i < cnt && tooFew > 0; i++)
            {
                if (!_belief[i]) continue;
                long room = Math.Min(Math.Min(_counts[i], n), k) - take[i];
                long d = Math.Min(tooFew, room);
                if (d > 0) { take[i] += d; tooFew -= d; }
            }
            return take;
        }

        /// <summary>Keep counts consistent with a population of n: each at most n, beliefs summing to at most n.</summary>
        public void Clamp(long n)
        {
            for (int i = _n - 1; i >= 0; i--) if (_counts[i] > n) _counts[i] = n;
            long over = BeliefTotal() - n;
            for (int i = _n - 1; i >= 0 && over > 0; i--)
            {
                if (!_belief[i]) continue;
                long d = Math.Min(over, _counts[i]);
                _counts[i] -= d; over -= d;
            }
            int w = 0;
            for (int i = 0; i < _n; i++)
            {
                if (_counts[i] <= 0) continue;
                if (w != i) { _ids[w] = _ids[i]; _counts[w] = _counts[i]; _belief[w] = _belief[i]; }
                w++;
            }
            Truncate(w);
        }
    }
}
