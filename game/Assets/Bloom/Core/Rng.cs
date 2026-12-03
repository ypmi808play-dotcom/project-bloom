using System.Collections.Generic;

namespace Bloom.Core
{
    /// <summary>
    /// 決定的な乱数（SplitMix64）。状態はセーブに含める。
    /// System.Random は実装依存で再現性がないため使わない。
    /// </summary>
    public sealed class Rng
    {
        public ulong State;

        public Rng() { }
        public Rng(ulong seed) { State = seed; }

        public ulong NextULong()
        {
            unchecked
            {
                State += 0x9E3779B97F4A7C15UL;
                ulong z = State;
                z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                return z ^ (z >> 31);
            }
        }

        /// <summary>[0, max) の整数。</summary>
        public int Next(int max)
        {
            if (max <= 1) return 0;
            return (int)(NextULong() % (ulong)max);
        }

        /// <summary>[0, 1) の実数。</summary>
        public double NextDouble()
        {
            return (NextULong() >> 11) * (1.0 / 9007199254740992.0);
        }

        public bool Chance(double p) { return NextDouble() < p; }

        public void Shuffle<T>(IList<T> list)
        {
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = Next(i + 1);
                T t = list[i]; list[i] = list[j]; list[j] = t;
            }
        }

        public T Pick<T>(IList<T> list) { return list[Next(list.Count)]; }

        /// <summary>重み付き選択。weights の合計が 0 以下なら 0 を返す。</summary>
        public int PickWeighted(IList<double> weights)
        {
            double sum = 0;
            for (int i = 0; i < weights.Count; i++) sum += weights[i];
            if (sum <= 0) return 0;
            double r = NextDouble() * sum;
            for (int i = 0; i < weights.Count; i++)
            {
                r -= weights[i];
                if (r < 0) return i;
            }
            return weights.Count - 1;
        }
    }
}
