using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Bloom.AI.Memory;
using Bloom.Core;

namespace Bloom.Sim
{
    /// <summary>
    /// V-06（05 V-06、50 M4-3）: 30週分の記憶から、質問に関係する記憶が上位5件に入る率（目安 80%以上）。
    /// 1学期（10週）×3 を、週と出来事番号をずらして1冊の記憶にまとめ、第30週の時点で検索する。
    /// 方策を変えた3学期で、寄り道の場所・仕事・想い・約束がばらけるようにする。決定的（AI を使わない）。
    /// </summary>
    public static class RetrievalBench
    {
        public sealed class Query
        {
            public string Id = "", Text = "", Match = "", Style = "";
            public List<string> Kinds = new List<string>();
        }

        public sealed class QueryResult
        {
            public Query Q;
            public int Trials, Hits, NoRelevant;
            public List<string> MissTop = new List<string>();
        }

        public sealed class Result
        {
            public List<QueryResult> Queries = new List<QueryResult>();
            public int Books;
            public double AvgMemories;
            public int Evaluated { get { return Queries.Sum(q => q.Trials); } }
            public int Hits { get { return Queries.Sum(q => q.Hits); } }
            public double Rate { get { return Evaluated == 0 ? 0 : (double)Hits / Evaluated; } }
            public double RateOf(string style)
            {
                var qs = Queries.Where(q => q.Q.Style == style).ToList();
                int n = qs.Sum(q => q.Trials);
                return n == 0 ? 0 : (double)qs.Sum(q => q.Hits) / n;
            }
        }

        /// <summary>検索の対象にするだけの記憶（検査をしない。ベンチ専用）。</summary>
        sealed class ListStore : IMemoryStore
        {
            public readonly List<MemoryRecord> List = new List<MemoryRecord>();
            public IReadOnlyList<MemoryRecord> Memories(string idolId) { return List; }
            public IReadOnlyList<ReflectionRecord> Reflections(string idolId) { return new List<ReflectionRecord>(); }
            public bool TryAdd(MemoryRecord m, out string error) { error = null; List.Add(m); return true; }
            public bool TryAddReflection(ReflectionRecord r, out string error) { error = "n/a"; return false; }
            public bool TrySetSummary(string i, string m, string t, string s, out string error) { error = "n/a"; return false; }
            public bool TrySetReflectionText(string i, string r, string t, string s, out string error) { error = "n/a"; return false; }
            public bool TrySetQuote(string i, string m, string q, out string error) { error = "n/a"; return false; }
            public bool Remove(string i, string m) { return false; }
            public int RemoveAllQuotes(string i) { return 0; }
        }

        public static List<Query> Load(string path)
        {
            var list = new List<Query>();
            foreach (var line in File.ReadAllLines(path, Encoding.UTF8))
            {
                if (line.Trim().Length == 0) continue;
                using (var doc = JsonDocument.Parse(line))
                {
                    var r = doc.RootElement;
                    var q = new Query
                    {
                        Id = r.GetProperty("id").GetString(),
                        Text = r.GetProperty("query").GetString(),
                        Match = r.TryGetProperty("match", out var m) ? m.GetString() : "",
                        Style = r.TryGetProperty("style", out var s) ? s.GetString() : "keyword",
                    };
                    foreach (var k in r.GetProperty("kinds").EnumerateArray()) q.Kinds.Add(k.GetString());
                    list.Add(q);
                }
            }
            return list;
        }

        static RunState PlayTerm(GameData data, ulong seed, Policy policy)
        {
            var g = Game.NewRun(data, seed);
            var store = new RunMemoryStore(g.S).WithKnownEntities(MemoryRules.KnownEntities(data));
            var auto = new AutoPlayer(g, policy, seed);
            int guard = 0;
            while (g.S.Phase != Phase.Finished)
            {
                if (++guard > 100000) throw new Exception("did not finish");
                auto.Step();
            }
            MemoryKeeper.Sync(g.S, store, data.Balance.Weeks);
            return g.S;
        }

        /// <summary>3学期分の記憶を1冊にまとめる（週は +10・+20、出来事番号も重ならないようにずらす）。</summary>
        static ListStore Book(GameData data, ulong baseSeed)
        {
            var store = new ListStore();
            var policies = new[] { Policy.Greedy, Policy.Random, Policy.Planner };
            for (int k = 0; k < 3; k++)
            {
                var s = PlayTerm(data, baseSeed * 7 + (ulong)k, policies[k]);
                foreach (var m in s.Memory.Memories)
                {
                    store.List.Add(new MemoryRecord
                    {
                        Id = "t" + k + "_" + m.Id, IdolId = m.IdolId, EventSeq = m.EventSeq + 100000 * k, Week = m.Week + data.Balance.Weeks * k,
                        Kind = m.Kind, Importance = m.Importance, Emotion = m.Emotion, Summary = m.Summary, SummarySource = m.SummarySource,
                        Keywords = new List<string>(m.Keywords), Quote = m.Quote,
                    });
                }
            }
            return store;
        }

        static bool Relevant(Query q, MemoryRecord m)
        {
            if (!q.Kinds.Contains(m.Kind)) return false;
            if (string.IsNullOrEmpty(q.Match)) return true;
            return m.Summary.Contains(q.Match) || m.Keywords.Any(k => k.Contains(q.Match));
        }

        /// <param name="books">記憶の冊数（シードの組）。多いほど結果が安定する。</param>
        public static Result Evaluate(GameData data, List<Query> queries, int books = 10, int topK = 5)
        {
            var res = new Result { Books = books };
            foreach (var q in queries) res.Queries.Add(new QueryResult { Q = q });
            long memCount = 0;
            for (int b = 0; b < books; b++)
            {
                var store = Book(data, (ulong)(1000 + b));
                memCount += store.List.Count;
                int week = data.Balance.Weeks * 3;
                foreach (var qr in res.Queries)
                {
                    if (!store.List.Any(m => Relevant(qr.Q, m))) { qr.NoRelevant++; continue; }
                    qr.Trials++;
                    var top = MemoryRetriever.Search(store, "", qr.Q.Text, week, topK);
                    if (top.Any(t => Relevant(qr.Q, t.Memory))) qr.Hits++;
                    else if (qr.MissTop.Count < 1) qr.MissTop.Add(string.Join(", ", top.Select(t => t.Memory.Kind + "(第" + t.Memory.Week + "週)")));
                }
            }
            res.AvgMemories = (double)memCount / books;
            return res;
        }

        public static int Execute(GameData data, string root, Dictionary<string, string> opts)
        {
            string v;
            string path = opts.TryGetValue("eval", out v) && v != "1" ? v : Path.Combine(root, "data", "eval", "memory", "retrieval_v1.jsonl");
            int books = opts.TryGetValue("books", out v) ? int.Parse(v, CultureInfo.InvariantCulture) : 10;
            var queries = Load(path);
            var r = Evaluate(data, queries, books);
            var sb = new StringBuilder();
            sb.AppendLine("# V-06 記憶検索（キーワード＋新近性＋重要度、埋め込みなし）");
            sb.AppendLine();
            sb.AppendLine("- 評価: " + Path.GetFileName(path) + "（" + queries.Count + " 問）、記憶 " + books + " 冊（1冊 = 3学期・30週、平均 " + r.AvgMemories.ToString("0.0", CultureInfo.InvariantCulture) + " 件）、第30週の時点で上位5件");
            sb.AppendLine("- 目安（05 V-06）: 80% 以上");
            sb.AppendLine();
            sb.AppendLine("| 区分 | 上位5件に入った率 |");
            sb.AppendLine("|---|---|");
            sb.AppendLine("| 全体 | " + Pct(r.Rate) + "（" + r.Hits + " / " + r.Evaluated + "） |");
            sb.AppendLine("| 語が一致する質問（keyword） | " + Pct(r.RateOf("keyword")) + " |");
            sb.AppendLine("| 言い換えの質問（paraphrase） | " + Pct(r.RateOf("paraphrase")) + " |");
            sb.AppendLine();
            sb.AppendLine("## 質問ごと");
            sb.AppendLine();
            sb.AppendLine("| Id | 質問 | 区分 | 当たり / 対象 | 該当なしの冊 | 外れたときの上位5件（1例） |");
            sb.AppendLine("|---|---|---|---|---|---|");
            foreach (var q in r.Queries)
                sb.AppendLine("| " + q.Q.Id + " | " + q.Q.Text + " | " + q.Q.Style + " | " + q.Hits + " / " + q.Trials + " | " + q.NoRelevant + " | " + string.Join("", q.MissTop) + " |");
            string outPath = opts.TryGetValue("out", out v) && v != "1" ? v
                : Path.Combine(root, "tools", "llm_bench", "results", DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + "_retrieval.md");
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath)));
            File.WriteAllText(outPath, sb.ToString(), new UTF8Encoding(false));
            Console.WriteLine("V-06: " + Pct(r.Rate) + " (keyword " + Pct(r.RateOf("keyword")) + ", paraphrase " + Pct(r.RateOf("paraphrase")) + ")");
            Console.WriteLine("report: " + outPath);
            return 0;
        }

        static string Pct(double x) { return (100 * x).ToString("0.0", CultureInfo.InvariantCulture) + "%"; }
    }
}
