using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Bloom.Core;

namespace Bloom.Sim
{
    /// <summary>バランスシミュレータ（M3-4）。25 7章の指標を出す。</summary>
    public static class SimRunner
    {
        public sealed class Summary
        {
            public Policy Policy;
            public int Runs;
            public double AuditionPassRate;
            public double AvgAudition, AvgLive, AvgTermScore, AvgCards, AvgTrust;
            public int[] RankCounts = new int[4];
            public List<int> LiveScores = new List<int>();
            public List<int> AuditionScores = new List<int>();
            public double PerfectRate, StageZeroRate, AvgCardsPerTurn;
            public double AvgThoughts, AvgPromisesKept, AvgPromisesBroken;
        }

        public static Summary Run(GameData data, Policy policy, int runs, ulong seed0)
        {
            var sum = new Summary { Policy = policy, Runs = runs };
            int passed = 0;
            int studios = 0, perfect = 0, stage0 = 0;
            long totalCards = 0, totalTurns = 0;
            double aud = 0, live = 0, term = 0, cards = 0, trust = 0, thoughts = 0, kept = 0, broken = 0;
            for (int i = 0; i < runs; i++)
            {
                var s = AutoPlayer.PlayRun(data, seed0 + (ulong)i, policy);
                if (s.AuditionScore >= data.Balance.AuditionPass) passed++;
                aud += s.AuditionScore; live += s.LiveScore; term += s.TermScore; cards += s.CardsPlayed; trust += s.Idol.Trust;
                sum.RankCounts[(int)s.FinalRank]++;
                sum.LiveScores.Add(s.LiveScore);
                sum.AuditionScores.Add(s.AuditionScore);
                thoughts += s.Thoughts.Count;
                totalCards += s.CardsPlayed; totalTurns += s.BattleTurns;
                foreach (var e in s.Events)
                    if (e.Kind == "studio") { studios++; if (e.Get("stage") == "3") perfect++; if (e.Get("stage") == "0") stage0++; }
                kept += s.Events.Count(e => e.Kind == "promise_kept");
                broken += s.Events.Count(e => e.Kind == "promise_broken");
            }
            sum.AuditionPassRate = (double)passed / runs;
            sum.AvgAudition = aud / runs; sum.AvgLive = live / runs; sum.AvgTermScore = term / runs;
            sum.AvgCards = cards / runs; sum.AvgTrust = trust / runs;
            sum.AvgThoughts = thoughts / runs; sum.AvgPromisesKept = kept / runs; sum.AvgPromisesBroken = broken / runs;
            sum.AvgCardsPerTurn = totalTurns > 0 ? (double)totalCards / totalTurns : 0;
            sum.PerfectRate = studios > 0 ? (double)perfect / studios : 0;
            sum.StageZeroRate = studios > 0 ? (double)stage0 / studios : 0;
            sum.LiveScores.Sort();
            sum.AuditionScores.Sort();
            return sum;
        }

        static string Pct(double v) { return (v * 100).ToString("0.0", CultureInfo.InvariantCulture) + "%"; }
        static string F(double v) { return v.ToString("0.0", CultureInfo.InvariantCulture); }

        static int Percentile(List<int> sorted, double p)
        {
            if (sorted.Count == 0) return 0;
            int idx = (int)Math.Round((sorted.Count - 1) * p);
            return sorted[idx];
        }

        /// <summary>結果を Markdown で返す（コンソール表示と保存に使う）。</summary>
        public static string Report(GameData data, int runs, ulong seed, IList<Summary> sums)
        {
            var sb = new StringBuilder();
            sb.AppendLine("# バランスシミュレーション結果");
            sb.AppendLine();
            sb.AppendLine("- 実行: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + "　ラン数: " + runs + "／方策　開始シード: " + seed);
            sb.AppendLine("- 数値はすべて仮（25_MVP_CONTENT_AND_RULES）。方策は AutoPlayer の簡単な規則で、上手な人のプレイではない。");
            sb.AppendLine();
            sb.AppendLine("| 方策 | 審査合格率 | 審査 平均 | 審査 p10/p50/p90 | ライブ 平均 | ライブ p10/p50/p90 | 芽 | 蕾 | 咲 | 満開 | 学期スコア 平均 | 信頼 平均 | 使用メニュー数（1ターンあたり） | 想い | 約束 守/破 | 練習 Perfect／未達 |");
            sb.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|");
            foreach (var s in sums)
            {
                sb.Append("| ").Append(s.Policy).Append(" | ").Append(Pct(s.AuditionPassRate)).Append(" | ").Append(F(s.AvgAudition))
                  .Append(" | ").Append(Percentile(s.AuditionScores, 0.1)).Append(" / ").Append(Percentile(s.AuditionScores, 0.5)).Append(" / ").Append(Percentile(s.AuditionScores, 0.9))
                  .Append(" | ").Append(F(s.AvgLive)).Append(" | ")
                  .Append(Percentile(s.LiveScores, 0.1)).Append(" / ").Append(Percentile(s.LiveScores, 0.5)).Append(" / ").Append(Percentile(s.LiveScores, 0.9));
                for (int r = 0; r < 4; r++) sb.Append(" | ").Append(Pct((double)s.RankCounts[r] / s.Runs));
                sb.Append(" | ").Append(F(s.AvgTermScore)).Append(" | ").Append(F(s.AvgTrust)).Append(" | ").Append(F(s.AvgCards)).Append("（").Append(s.AvgCardsPerTurn.ToString("0.00", CultureInfo.InvariantCulture)).Append("）")
                  .Append(" | ").Append(F(s.AvgThoughts)).Append(" | ").Append(F(s.AvgPromisesKept)).Append(" / ").Append(F(s.AvgPromisesBroken))
                  .Append(" | ").Append(Pct(s.PerfectRate)).Append(" / ").Append(Pct(s.StageZeroRate)).AppendLine(" |");
            }

            var greedy = sums.FirstOrDefault(x => x.Policy == Policy.Greedy);
            var noflow = sums.FirstOrDefault(x => x.Policy == Policy.GreedyNoFlow);
            var random = sums.FirstOrDefault(x => x.Policy == Policy.Random);
            sb.AppendLine();
            sb.AppendLine("## 25 7章の目標との比較");
            sb.AppendLine();
            sb.AppendLine("| 指標 | 目標（仮） | 結果 | 判定 |");
            sb.AppendLine("|---|---|---|---|");
            if (random != null)
                sb.AppendLine("| ランダム方策の審査合格率 | 15% 以下 | " + Pct(random.AuditionPassRate) + " | " + (random.AuditionPassRate <= 0.15 ? "OK" : "高い") + " |");
            if (greedy != null)
            {
                sb.AppendLine("| 貪欲方策の審査合格率 | 60〜75% | " + Pct(greedy.AuditionPassRate) + " | " + Judge(greedy.AuditionPassRate, 0.60, 0.75) + " |");
                double bud = (double)greedy.RankCounts[1] / greedy.Runs, bloom = (double)greedy.RankCounts[2] / greedy.Runs, full = (double)greedy.RankCounts[3] / greedy.Runs;
                sb.AppendLine("| 貪欲方策のライブ評価: 蕾 | 50% | " + Pct(bud) + " | " + Judge(bud, 0.40, 0.60) + " |");
                sb.AppendLine("| 貪欲方策のライブ評価: 咲 | 35% | " + Pct(bloom) + " | " + Judge(bloom, 0.25, 0.45) + " |");
                sb.AppendLine("| 貪欲方策のライブ評価: 満開 | 5% 未満 | " + Pct(full) + " | " + (full < 0.05 ? "OK" : "NG") + " |");
                sb.AppendLine("| 1ターンあたりの使用メニュー数 | 3〜4 枚（D-011） | " + greedy.AvgCardsPerTurn.ToString("0.00", CultureInfo.InvariantCulture) + " | " + Judge(greedy.AvgCardsPerTurn, 3, 4) + " |");
                sb.AppendLine("| 1ランの使用メニュー数 | 参考（練習を選んだ週の数で変わる） | " + F(greedy.AvgCards) + " | — |");
            }
            if (greedy != null && noflow != null && noflow.AvgLive > 0)
            {
                double diff = greedy.AvgLive / noflow.AvgLive - 1;
                sb.AppendLine("| 流れを無視した方策との得点差（ライブ、貪欲） | 参考 | " + (diff >= 0 ? "+" : "") + Pct(diff) + " | — |");
            }
            var planner = sums.FirstOrDefault(x => x.Policy == Policy.Planner);
            var pnoflow = sums.FirstOrDefault(x => x.Policy == Policy.PlannerNoFlow);
            if (planner != null && pnoflow != null && pnoflow.AvgLive > 0)
            {
                double diff = planner.AvgLive / pnoflow.AvgLive - 1;
                sb.AppendLine("| 流れを無視した方策との得点差（ライブ、順番を全探索する方策） | +25% 以上 | " + (diff >= 0 ? "+" : "") + Pct(diff) + " | " + (diff >= 0.25 ? "OK" : "NG") + " |");
            }
            return sb.ToString();
        }

        static string Judge(double v, double lo, double hi) { return v < lo ? "低い" : (v > hi ? "高い" : "OK"); }

        public static int Execute(GameData data, Dictionary<string, string> opts)
        {
            string bal;
            if (opts.TryGetValue("bal", out bal)) ApplyBalance(data.Balance, bal);
            int runs = int.Parse(Get(opts, "runs", "2000"), CultureInfo.InvariantCulture);
            ulong seed = ulong.Parse(Get(opts, "seed", "1"), CultureInfo.InvariantCulture);
            string pol = Get(opts, "policy", "all");
            var policies = new List<Policy>();
            if (pol == "all") policies.AddRange(new[] { Policy.Random, Policy.Greedy, Policy.GreedyNoFlow, Policy.Planner, Policy.PlannerNoFlow });
            else policies.Add((Policy)Enum.Parse(typeof(Policy), pol, true));

            var sums = new List<Summary>();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            foreach (var p in policies) sums.Add(Run(data, p, runs, seed));
            string report = Report(data, runs, seed, sums);
            Console.WriteLine(report);
            Console.WriteLine("(" + sw.ElapsedMilliseconds + " ms)");
            string outPath;
            if (opts.TryGetValue("out", out outPath))
            {
                File.WriteAllText(outPath, report, new UTF8Encoding(false));
                Console.WriteLine("saved: " + outPath);
            }
            return 0;
        }

        /// <summary>"FlowStep=0.2;AuditionPass=400;StudioMainGain=4,8,14,22" の形で Balance を一時的に上書きする（調整用）。</summary>
        public static void ApplyBalance(Balance b, string spec)
        {
            foreach (var part in spec.Split(';'))
            {
                if (part.Trim().Length == 0) continue;
                var kv = part.Split('=');
                var f = typeof(Balance).GetField(kv[0].Trim());
                if (f == null) throw new ArgumentException("unknown balance field: " + kv[0]);
                string v = kv[1].Trim();
                if (f.FieldType == typeof(int)) f.SetValue(b, int.Parse(v, CultureInfo.InvariantCulture));
                else if (f.FieldType == typeof(double)) f.SetValue(b, double.Parse(v, CultureInfo.InvariantCulture));
                else if (f.FieldType == typeof(int[])) f.SetValue(b, Array.ConvertAll(v.Split(','), x => int.Parse(x, CultureInfo.InvariantCulture)));
                else throw new ArgumentException("unsupported field type: " + kv[0]);
            }
            Console.WriteLine("balance override: " + spec);
        }

        static string Get(Dictionary<string, string> o, string k, string def) { string v; return o.TryGetValue(k, out v) ? v : def; }
    }
}
