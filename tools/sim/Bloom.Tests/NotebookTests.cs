using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Bloom.AI;
using Bloom.AI.Memory;
using Bloom.Core;

namespace Bloom.Tests
{
    // M4-6: 手帳・振り返りの生成文。実モデルは使わず、依頼の中身に応じて返す偽の AI で確かめる。
    public static partial class Program
    {
        static void RunNotebookTests()
        {
            Run("notebook: 学期末の振り返りは、学期の重要な記憶3つ（審査・ライブなど）に触れる定型文", NotebookTermReview);
            Run("notebook: AI の手帳の文は検査に通ったものだけ採用、不合格は1回書き直し、なお不合格なら定型文", NotebookSummaries);
            Run("notebook: 振り返りの AI の文は元の記憶にない名前を書けば不採用、学期末は学期全体の依頼になる", NotebookReflections);
            Run("notebook: AI が使えなければ何もしない、依頼数の上限、落ちた記録は繰り返さない、数値は変えない", NotebookLimits);
        }

        /// <summary>依頼に応じて文を返す偽の AI。</summary>
        sealed class ScriptProvider : ILlmProvider
        {
            public Func<LlmRequest, int, string> Reply;   // (依頼, 何回目) → 文。null なら失敗
            public bool Available = true;
            public List<LlmRequest> Requests = new List<LlmRequest>();
            public string Name { get { return "script"; } }
            public bool IsAvailable { get { return Available; } }
            public Task<LlmResult> CompleteJsonAsync(LlmRequest r, CancellationToken ct) { return GenerateAsync(r, null, ct); }
            public Task<LlmResult> GenerateAsync(LlmRequest r, Action<string> onToken, CancellationToken ct)
            {
                Requests.Add(r);
                string t = Reply(r, Requests.Count);
                return Task.FromResult(t == null ? LlmResult.Fail("script fail") : LlmResult.Success(t, 1, 2));
            }
            public Task<EmbedResult> EmbedAsync(string text, CancellationToken ct) { return Task.FromResult(new EmbedResult { Ok = false, Error = "none" }); }
        }

        const string SummaryPromptT = "SUMMARY_PROMPT";
        const string ReflectionPromptT = "REFLECTION_PROMPT";

        static NotebookWriter Writer(ScriptProvider p, int maxRequests = 1000)
        {
            return new NotebookWriter(p, SummaryPromptT, ReflectionPromptT) { MaxRequestsPerCall = maxRequests, TermWeeks = data.Balance.Weeks };
        }

        static void NotebookTermReview()
        {
            var s = PlayWithMemory(11);
            var store = StoreFor(s);
            string idol = data.Character.Id;
            var r = store.Reflections(idol).FirstOrDefault(x => x.Week == data.Balance.Weeks);
            True(r != null, "term review exists");
            True(r.Text.StartsWith("この学期のノートを", StringComparison.Ordinal), "term review text: " + r.Text);
            True(r.Text.Length <= MemoryKeeper.ReflectionMaxChars, "length");
            var mems = store.Memories(idol);
            var src = r.SourceMemoryIds.Select(id => mems.First(m => m.Id == id)).ToList();
            True(src.Count >= 2 && src.Count <= MemoryKeeper.TermReviewPicks, "2..3 sources: " + src.Count);
            True(src.All(m => m.Importance >= Notebook.MinImportance && m.Kind != "term_end"), "important memories only");
            // 選ばれなかった記憶に、選ばれたものより重要なものはない（長さで外したものを除く）
            int minPicked = src.Min(m => m.Importance);
            int higherUnpicked = mems.Count(m => m.Kind != "term_end" && m.Importance > minPicked && !r.SourceMemoryIds.Contains(m.Id));
            True(higherUnpicked <= MemoryKeeper.TermReviewPicks - src.Count, "picked the most important: " + higherUnpicked);
            True(src.Select(m => m.Week).Distinct().Count() >= 2, "covers more than one week");
            // ほかの週は従来どおり週ごとの振り返り
            True(store.Reflections(idol).Where(x => x.Week < data.Balance.Weeks).All(x => x.Text.StartsWith("第", StringComparison.Ordinal)), "weekly reflections unchanged");
            Eq(0, store.Sanitize().Count, "valid on load");
        }

        static void NotebookSummaries()
        {
            var s = PlayWithMemory(11);
            var store = StoreFor(s);
            string idol = data.Character.Id;
            string rulesBefore = JsonWithoutMemory(s);
            var targets = store.Memories(idol).Where(m => m.Importance >= NotebookWriter.MinImportance).OrderBy(m => m.EventSeq).Select(m => m.Id).ToList();
            True(targets.Count >= 4, "enough targets: " + targets.Count);
            var templates = store.Memories(idol).ToDictionary(m => m.Id, m => m.Summary);

            // 1件目: 合格 / 2件目: 不合格→合格 / 3件目: 不合格×2 / 4件目以降: 通信の失敗
            int summaryCalls = 0;
            var p = new ScriptProvider
            {
                Reply = (r, n) =>
                {
                    if (r.System != SummaryPromptT) return null;
                    summaryCalls++;
                    switch (summaryCalls)
                    {
                        case 1: return "……声が、少しだけ遠くまで届いた気がした。";
                        case 2: return "プロデューサーと一緒だと、怖くなかった。";   // 距離感
                        case 3: return "波の音みたいに、胸の奥が静かになった。";
                        case 4: return "900点。すごい日だった。";                   // 数字
                        case 5: return "ノートに、悔しいと書いた。\n明日も書く。\nまた書く。\nずっと書く。";   // 文が多すぎる
                        default: return null;
                    }
                },
            };
            var rep = W(Writer(p).WriteAsync(store, idol, CancellationToken.None));
            Eq("", rep.Skipped, "ran");
            var mems = store.Memories(idol).ToDictionary(m => m.Id);
            Eq("ai", mems[targets[0]].SummarySource, "first adopted");
            Eq("……声が、少しだけ遠くまで届いた気がした。", mems[targets[0]].Summary, "first text");
            Eq("ai", mems[targets[1]].SummarySource, "second adopted after one rewrite");
            Eq("波の音みたいに、胸の奥が静かになった。", mems[targets[1]].Summary, "second text");
            Eq("template", mems[targets[2]].SummarySource, "third stays template after two rejections");
            Eq(templates[targets[2]], mems[targets[2]].Summary, "third text unchanged");
            True(targets.Skip(3).All(id => mems[id].SummarySource == "template" && mems[id].Summary == templates[id]), "llm failures keep template");
            Eq(2, rep.SummaryAi, "two adopted");
            True(rep.Rejections.Any(x => x.Contains("closeness")) && rep.Rejections.Any(x => x.Contains("digits")), "reasons: " + string.Join(" / ", rep.Rejections.Take(4)));
            // 重要度の低い記憶は依頼しない
            True(store.Memories(idol).Where(m => m.Importance < NotebookWriter.MinImportance).All(m => m.SummarySource == "template"), "low importance untouched");
            Eq(rulesBefore, JsonWithoutMemory(s), "game state unchanged");
            Eq(0, store.Sanitize().Count, "ai summaries pass the load check");
        }

        static void NotebookReflections()
        {
            var s = PlayWithMemory(13);
            var store = StoreFor(s);
            string idol = data.Character.Id;
            var mems = store.Memories(idol);
            var refl = store.Reflections(idol).OrderBy(r => r.Week).ToList();
            var first = refl[0];
            string firstSources = string.Join(" ", first.SourceMemoryIds.Select(id => mems.First(m => m.Id == id).Summary));
            string fakePlace = MemoryRules.KnownEntities(data).First(n => !firstSources.Contains(n));

            int reflCalls = 0;
            var p = new ScriptProvider
            {
                Reply = (r, n) =>
                {
                    if (r.System != ReflectionPromptT) return null;   // 手帳の文は失敗させ、振り返りだけを見る
                    reflCalls++;
                    if (reflCalls == 1) return "今週は" + fakePlace + "にも行った。……楽しかった。";   // 元の記憶にない場所
                    if (r.User.Contains("学期の終わり")) return "この学期のノートは、思ったより重たい。……でも、最初のページより字がまっすぐだ。";
                    return "ノートを読み返すと、少しだけ前に進めた気がする。次も、ちゃんと書こう。";
                },
            };
            var rep = W(Writer(p).WriteAsync(store, idol, CancellationToken.None));
            var after = store.Reflections(idol).OrderBy(r => r.Week).ToList();
            Eq("ai", after[0].TextSource, "first reflection adopted after rewrite");
            True(rep.Rejections.Any(x => x.Contains("fabrication")), "fabricated place rejected: " + string.Join(" / ", rep.Rejections.Where(x => !x.StartsWith("llm")).Take(3)));
            Eq(refl.Count, rep.ReflectionTried, "every reflection tried");
            Eq(refl.Count, rep.ReflectionAi, "every reflection adopted: " + string.Join(" / ", rep.Rejections.Where(x => !x.StartsWith("llm"))));
            var term = after.Last();
            Eq(data.Balance.Weeks, term.Week, "term review is last");
            True(term.Text.StartsWith("この学期のノートは"), "term review used the term request: " + term.Text);
            var termReq = p.Requests.Last(r => r.System == ReflectionPromptT);
            foreach (var id in term.SourceMemoryIds)
                True(termReq.User.Contains(mems.First(m => m.Id == id).Summary), "term request lists source " + id);
            // 元の記憶は変わらない
            for (int i = 0; i < refl.Count; i++) True(refl[i].SourceMemoryIds.SequenceEqual(after[i].SourceMemoryIds), "sources kept");
            Eq(0, store.Sanitize().Count, "ai reflections pass the load check");
        }

        static void NotebookLimits()
        {
            var s = PlayWithMemory(11);
            var store = StoreFor(s);
            string idol = data.Character.Id;
            string bookBefore = MemoryJson(s);

            var off = new ScriptProvider { Available = false, Reply = (r, n) => "はい。" };
            var rep = W(Writer(off).WriteAsync(store, idol, CancellationToken.None));
            Eq("unavailable", rep.Skipped, "skipped when AI off");
            Eq(0, off.Requests.Count, "no requests");
            Eq(bookBefore, MemoryJson(s), "nothing changed");

            // 上限: 1回の呼び出しで2依頼まで。続きは次の呼び出しで
            var p = new ScriptProvider { Reply = (r, n) => "ノートに、今日のことを書いた。" };
            var w = Writer(p, 2);
            W(w.WriteAsync(store, idol, CancellationToken.None));
            Eq(2, p.Requests.Count, "two requests per call");
            W(w.WriteAsync(store, idol, CancellationToken.None));
            Eq(4, p.Requests.Count, "continues next call");

            // 落ちた記録は同じ書き手では繰り返さない
            var s2 = PlayWithMemory(11);
            var store2 = StoreFor(s2);
            var bad = new ScriptProvider { Reply = (r, n) => "9点だった。" };
            var w2 = Writer(bad);
            var r1 = W(w2.WriteAsync(store2, idol, CancellationToken.None));
            int afterFirst = bad.Requests.Count;
            True(afterFirst > 0 && r1.SummaryAi == 0 && r1.ReflectionAi == 0, "all rejected");
            var r2 = W(w2.WriteAsync(store2, idol, CancellationToken.None));
            Eq(afterFirst, bad.Requests.Count, "no repeated requests");
            Eq(0, r2.SummaryTried + r2.ReflectionTried, "nothing retried");

            // 進行役から: 書き手なしなら定型文のまま、数値は AI の文があってもなくても同じ
            var g = Game.NewRun(data, 31);
            var drv = NewDriver(g, new FakeProvider());
            Eq("no writer", W(drv.WriteNotebookAsync(CancellationToken.None)).Skipped, "no writer");
            var g2 = Game.NewRun(data, 31);
            var drv2 = NewDriver(g2, new FakeProvider());
            drv2.Notebook = Writer(new ScriptProvider { Reply = (r, n) => "ノートに、今日のことを書いた。" });
            var a1 = new AutoPlayer(g, Policy.Greedy, 31);
            var a2 = new AutoPlayer(g2, Policy.Greedy, 31);
            while (g.S.Phase != Phase.Finished)
            {
                a1.Step(); a2.Step();
                W(drv.WriteNotebookAsync(CancellationToken.None));
                W(drv2.WriteNotebookAsync(CancellationToken.None));
            }
            True(g2.S.Memory.Memories.Any(m => m.SummarySource == "ai"), "ai text used in run 2");
            Eq(JsonWithoutMemory(g.S), JsonWithoutMemory(g2.S), "numbers independent of notebook text");
        }
    }
}
