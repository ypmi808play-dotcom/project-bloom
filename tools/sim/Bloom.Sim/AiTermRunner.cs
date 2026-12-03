using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Bloom.AI;
using Bloom.AI.Memory;
using Bloom.Core;

namespace Bloom.Sim
{
    /// <summary>
    /// 系統B（B4・Gate 4）: 実モデルで1学期を自動で通し、会話の計測を Markdown に書く。
    ///   Bloom.Sim aiterm [--seed N] [--model name] [--host url] [--stream] [--out path]
    /// 会話以外は貪欲方策で進め、週末ノートは選択肢の文を「自分の言葉」として入力する（分類が選択肢の意図と一致するかを見る）。
    /// 計測するもの: 判定・返事の時間、意図の一致率、確認UI・話題を戻した回数、返事が定型文に置き換わった割合と理由、落ちた文。
    /// AI の文は表示専用なので、最後に「同じ意図を選択肢で選んだ場合」と数値が一致するかも確かめる。
    /// </summary>
    public static class AiTermRunner
    {
        /// <summary>依頼ごとの時間を記録する包み。</summary>
        sealed class TimingProvider : ILlmProvider
        {
            readonly ILlmProvider inner;
            public readonly List<(bool json, LlmResult r)> Calls = new List<(bool, LlmResult)>();
            public TimingProvider(ILlmProvider inner) { this.inner = inner; }
            public string Name { get { return inner.Name; } }
            public bool IsAvailable { get { return inner.IsAvailable; } }
            public async Task<LlmResult> CompleteJsonAsync(LlmRequest request, CancellationToken ct)
            {
                var r = await inner.CompleteJsonAsync(request, ct).ConfigureAwait(false);
                Calls.Add((true, r));
                return r;
            }
            public async Task<LlmResult> GenerateAsync(LlmRequest request, Action<string> onToken, CancellationToken ct)
            {
                var r = await inner.GenerateAsync(request, onToken, ct).ConfigureAwait(false);
                Calls.Add((false, r));
                return r;
            }
            public Task<EmbedResult> EmbedAsync(string text, CancellationToken ct) { return inner.EmbedAsync(text, ct); }
        }

        sealed class Row
        {
            public int Week;
            public string Kind = "";
            public string Text = "";
            public Intent Expected;
            public TurnOutcome Outcome;
            public long Ms;
        }

        static T Await<T>(Task<T> t) { return t.GetAwaiter().GetResult(); }

        public static int Execute(GameData data, string root, Dictionary<string, string> opts)
        {
            string v, host, model;
            ulong seed = opts.TryGetValue("seed", out v) ? ulong.Parse(v, CultureInfo.InvariantCulture) : 1UL;
            opts.TryGetValue("host", out host);
            opts.TryGetValue("model", out model);
            bool streaming = opts.ContainsKey("stream");

            using (var ollama = new OllamaProvider(host == "1" ? null : host, model == "1" ? null : model))
            {
                if (!Await(ollama.ConnectAsync(CancellationToken.None)))
                {
                    Console.WriteLine("AI に接続できません: " + ollama.LastError);
                    return 1;
                }
                var swLoad = Stopwatch.StartNew();
                bool warm = Await(ollama.WarmUpAsync(CancellationToken.None));
                long loadMs = swLoad.ElapsedMilliseconds;
                Console.WriteLine("model " + ollama.Model + " loaded=" + warm + " " + loadMs + "ms");

                string dir = Path.Combine(root, "data", "prompts");
                var timing = new TimingProvider(ollama);
                var pipeline = new ConversationPipeline(timing,
                    File.ReadAllText(Path.Combine(dir, "intent_classifier_v1.txt"), Encoding.UTF8),
                    File.ReadAllText(Path.Combine(dir, "intent_classifier_v1.schema.json"), Encoding.UTF8));

                var g = Game.NewRun(data, seed);
                var mirror = Game.NewRun(data, seed);   // 同じ意図を選択肢で選んだ場合
                var auto = new AutoPlayer(g, Policy.Greedy, seed);
                var autoM = new AutoPlayer(mirror, Policy.Greedy, seed);
                var store = new RunMemoryStore(g.S).WithKnownEntities(MemoryRules.KnownEntities(data));
                var drv = new ConversationDriver(g, pipeline, store, File.ReadAllText(Path.Combine(dir, "reply_v3.txt"), Encoding.UTF8));
                drv.StreamingMode = streaming;
                drv.SyncMemory();
                // M4-6: 週の始めと学期末に手帳・振り返りの文を書く（コンソール版と同じ時機）。時間は会話と分けて数える
                bool notebookOn = !opts.ContainsKey("no-notebook");
                if (notebookOn)
                    drv.Notebook = new NotebookWriter(ollama,
                        File.ReadAllText(Path.Combine(dir, "notebook_v1.txt"), Encoding.UTF8),
                        File.ReadAllText(Path.Combine(dir, "reflection_v1.txt"), Encoding.UTF8)) { TermWeeks = data.Balance.Weeks };
                var nb = new NotebookWriteReport();
                var nbWaits = new List<long>();
                int nbWeek = g.S.Week;
                Action writeNotebook = () =>
                {
                    if (!notebookOn) return;
                    var swN = Stopwatch.StartNew();
                    nb.Add(Await(drv.WriteNotebookAsync(CancellationToken.None)));
                    nbWaits.Add(swN.ElapsedMilliseconds);
                };

                var rows = new List<Row>();
                int guard = 0;
                bool diverged = false;
                while (g.S.Phase != Phase.Finished && ++guard < 200000)
                {
                    var s = g.S;
                    if (s.Phase == Phase.Weekend && !s.Conversation.Finished)
                    {
                        var conv = s.Conversation;
                        int idx = (s.Week + conv.Exchange) % conv.Choices.Count;
                        var ch = conv.Choices[idx];
                        var sw = Stopwatch.StartNew();
                        var o = Await(drv.SubmitWeekendTextAsync(ch.Text, CancellationToken.None));
                        if (o.Kind == TurnKind.NeedsClarify)
                            o = Await(drv.ResolveClarifyAsync(o.Candidates.IndexOf(ch.Intent), CancellationToken.None));
                        if (o.Kind == TurnKind.UseChoices)
                            o = Await(drv.SubmitWeekendChoiceAsync(idx, CancellationToken.None));
                        rows.Add(new Row { Week = s.Week, Kind = "weekend", Text = ch.Text, Expected = ch.Intent, Outcome = o, Ms = sw.ElapsedMilliseconds });
                        // 鏡: AI が実際に適用した意図を、選択肢で答えたことにする（AI の文が数値に入っていないかを見る）
                        var pr = o.Intent == Intent.I5Promise && o.Decision != null && o.Decision.Reason != "choice" ? o.Decision.Promise : ch.Promise;
                        mirror.AnswerWithIntent(o.Intent, pr);
                    }
                    else if (s.Phase == Phase.Cheer)
                    {
                        var choices = g.CheerChoices();
                        var ch = choices[s.Week % choices.Count];
                        var sw = Stopwatch.StartNew();
                        var o = Await(drv.SubmitCheerTextAsync(ch.Text, CancellationToken.None));
                        if (o.Kind == TurnKind.NeedsClarify)
                            o = Await(drv.ResolveClarifyAsync(o.Candidates.IndexOf(ch.Intent), CancellationToken.None));
                        Intent applied = o.Intent;
                        if (o.Kind == TurnKind.UseChoices) { g.Cheer(ch.Intent); drv.SyncMemory(); applied = ch.Intent; }
                        rows.Add(new Row { Week = s.Week, Kind = "cheer", Text = ch.Text, Expected = ch.Intent, Outcome = o, Ms = sw.ElapsedMilliseconds });
                        mirror.Cheer(applied);
                    }
                    else if (s.Phase == Phase.PromiseConfirm)
                    {
                        g.ConfirmPromise(true);
                        drv.SyncMemory();
                        mirror.ConfirmPromise(true);
                    }
                    else
                    {
                        auto.Step();
                        drv.SyncMemory();
                        // 鏡を同じフェーズまで進める
                        int g2 = 0;
                        while (mirror.S.Phase != g.S.Phase || mirror.S.Week != g.S.Week)
                        {
                            if (++g2 > 1000 || mirror.S.Phase == Phase.Finished) { diverged = true; break; }
                            if (mirror.S.Phase == Phase.Weekend && !mirror.S.Conversation.Finished) { diverged = true; break; }
                            autoM.Step();
                        }
                    }
                    if (g.S.Week != nbWeek) { nbWeek = g.S.Week; writeNotebook(); }
                    if (rows.Count % 10 == 0 && rows.Count > 0 && rows.Last().Week == g.S.Week)
                        Console.Write("\r  week " + g.S.Week + "  turns " + rows.Count + "   ");
                }
                Console.WriteLine();
                writeNotebook();   // 学期末（学期の振り返り）

                string outPath = opts.TryGetValue("out", out v) && v != "1" ? v
                    : Path.Combine(root, "tools", "llm_bench", "results", DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + "_aiterm_" + ollama.Model.Replace(':', '_') + (streaming ? "_stream" : "") + ".md");
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath)));
                string stateA = SaveIoForCompare(g.S), stateB = SaveIoForCompare(mirror.S);
                string report = Report(ollama.Model, seed, streaming, loadMs, rows, timing.Calls, g, stateA == stateB && !diverged);
                if (notebookOn) report += NotebookReport(nb, nbWaits, store, data, g.S);
                File.WriteAllText(outPath, report, new UTF8Encoding(false));
                Console.WriteLine("report: " + outPath);
                return 0;
            }
        }

        /// <summary>記憶（AI 由来の要約・言葉を含みうる）を除いた状態。数値の一致を見るため。</summary>
        static string SaveIoForCompare(RunState s)
        {
            var mem = s.Memory;
            s.Memory = new MemoryBook();
            string j = SaveIo.ToJson(s);
            s.Memory = mem;
            return j;
        }

        static double Pct(int a, int b) { return b == 0 ? 0 : 100.0 * a / b; }

        static string P(List<long> v, double p)
        {
            if (v.Count == 0) return "—";
            var s = v.OrderBy(x => x).ToList();
            int i = Math.Min(s.Count - 1, Math.Max(0, (int)Math.Round((s.Count - 1) * p)));
            return (s[i] / 1000.0).ToString("0.00", CultureInfo.InvariantCulture);
        }

        static string Report(string model, ulong seed, bool streaming, long loadMs, List<Row> rows, List<(bool json, LlmResult r)> calls, Game g, bool numbersMatch)
        {
            var sb = new StringBuilder();
            sb.AppendLine("# 実モデルで1学期（" + model + "、seed " + seed + (streaming ? "、配信モード" : "") + "）");
            sb.AppendLine();
            sb.AppendLine("- 実行: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + "　モデル読み込み " + (loadMs / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + " 秒");
            sb.AppendLine("- 終了時: 第" + g.S.Week + "週、フェーズ " + g.S.Phase);
            sb.AppendLine();

            var cls = calls.Where(c => c.json).ToList();
            var gen = calls.Where(c => !c.json).ToList();
            var turns = rows.Select(r => r.Ms).ToList();
            sb.AppendLine("## 時間（秒）");
            sb.AppendLine();
            sb.AppendLine("| 対象 | 回数 | 失敗 | 中央値 | p95 | 最大 |");
            sb.AppendLine("|---|---|---|---|---|---|");
            sb.AppendLine("| 判定（1回の依頼） | " + cls.Count + " | " + cls.Count(c => !c.r.Ok) + " | " + P(cls.Select(c => c.r.TotalMs).ToList(), .5) + " | " + P(cls.Select(c => c.r.TotalMs).ToList(), .95) + " | " + P(cls.Select(c => c.r.TotalMs).ToList(), 1) + " |");
            sb.AppendLine("| 返事（1回の依頼） | " + gen.Count + " | " + gen.Count(c => !c.r.Ok) + " | " + P(gen.Select(c => c.r.TotalMs).ToList(), .5) + " | " + P(gen.Select(c => c.r.TotalMs).ToList(), .95) + " | " + P(gen.Select(c => c.r.TotalMs).ToList(), 1) + " |");
            sb.AppendLine("| 1往復（判定＋返事、再生成込み） | " + turns.Count + " | — | " + P(turns, .5) + " | " + P(turns, .95) + " | " + P(turns, 1) + " |");
            sb.AppendLine("| 3秒を超えた往復 | " + turns.Count(t => t > 3000) + " | | | | |");
            sb.AppendLine();

            int n = rows.Count;
            int match = rows.Count(r => r.Outcome.Intent == r.Expected);
            int clarified = rows.Count(r => r.Outcome.Decision != null && r.Outcome.Decision.Reason == "clarified");
            int redirected = rows.Count(r => r.Outcome.Kind == TurnKind.Redirected);
            int choices = rows.Count(r => r.Outcome.Decision != null && r.Outcome.Decision.Reason == "choice");
            int replied = rows.Count(r => r.Outcome.Kind != TurnKind.Redirected && !(r.Kind == "cheer" && r.Outcome.Kind == TurnKind.UseChoices));
            int fromAi = rows.Count(r => r.Outcome.ReplyFromAi);
            sb.AppendLine("## 会話");
            sb.AppendLine();
            sb.AppendLine("| 指標 | 結果 |");
            sb.AppendLine("|---|---|");
            sb.AppendLine("| 往復（面談＋ひとこと） | " + n + "（面談 " + rows.Count(r => r.Kind == "weekend") + "、ひとこと " + rows.Count(r => r.Kind == "cheer") + "） |");
            sb.AppendLine("| 意図が選択肢の意図と一致 | " + match + " / " + n + "（" + Pct(match, n).ToString("0.0", CultureInfo.InvariantCulture) + "%） |");
            sb.AppendLine("| 確認UIを経た | " + clarified + " |");
            sb.AppendLine("| 話題を戻した（I0） | " + redirected + " |");
            sb.AppendLine("| 判定に失敗して選択肢で答えた | " + choices + " |");
            sb.AppendLine("| 返事が AI の文（検査に合格） | " + fromAi + " / " + replied + "（" + Pct(fromAi, replied).ToString("0.0", CultureInfo.InvariantCulture) + "%） |");
            sb.AppendLine("| 数値が「同じ意図を選択肢で選んだ場合」と一致 | " + (numbersMatch ? "一致" : "**不一致**") + " |");
            sb.AppendLine();

            var reasons = rows.SelectMany(r => r.Outcome.ReplyProblems).Select(p => p.Contains(':') ? p.Substring(0, p.IndexOf(':')) + ": " + p.Substring(p.IndexOf(':') + 1).Trim() : p)
                .GroupBy(p => p).OrderByDescending(x => x.Count()).ToList();
            sb.AppendLine("## 返事が検査で落ちた理由（再生成を含む延べ数）");
            sb.AppendLine();
            if (reasons.Count == 0) sb.AppendLine("なし");
            foreach (var r in reasons) sb.AppendLine("- " + r.Key + " × " + r.Count());
            sb.AppendLine();

            sb.AppendLine("## 意図が一致しなかった往復");
            sb.AppendLine();
            sb.AppendLine("| 週 | 種類 | 入力 | 期待 | 結果 | 判定 |");
            sb.AppendLine("|---|---|---|---|---|---|");
            foreach (var r in rows.Where(r => r.Outcome.Intent != r.Expected))
                sb.AppendLine("| " + r.Week + " | " + r.Kind + " | " + r.Text + " | " + r.Expected + " | " + r.Outcome.Intent + " | " + (r.Outcome.Decision == null ? "" : r.Outcome.Kind + " " + r.Outcome.Decision.Reason) + " |");
            sb.AppendLine();

            sb.AppendLine("## 返事の一覧");
            sb.AppendLine();
            sb.AppendLine("| 週 | 入力 | 返事 | AI | 落ちた文 |");
            sb.AppendLine("|---|---|---|---|---|");
            foreach (var r in rows)
                sb.AppendLine("| " + r.Week + " | " + Cell(r.Text) + " | " + Cell(r.Outcome.Reply) + " | " + (r.Outcome.ReplyFromAi ? "○" : "") + " | " + Cell(string.Join(" ／ ", r.Outcome.ReplyRejected)) + " |");
            return sb.ToString();
        }

        static string NotebookReport(NotebookWriteReport nb, List<long> waits, RunMemoryStore store, GameData data, RunState run)
        {
            var sb = new StringBuilder();
            string idol = data.Character.Id;
            sb.AppendLine();
            sb.AppendLine("## 手帳・振り返り（M4-6）");
            sb.AppendLine();
            sb.AppendLine("| 指標 | 結果 |");
            sb.AppendLine("|---|---|");
            sb.AppendLine("| 手帳の文が AI の文（検査に合格） | " + nb.SummaryAi + " / " + nb.SummaryTried + "（" + Pct(nb.SummaryAi, nb.SummaryTried).ToString("0.0", CultureInfo.InvariantCulture) + "%） |");
            sb.AppendLine("| 振り返りが AI の文（検査に合格） | " + nb.ReflectionAi + " / " + nb.ReflectionTried + "（" + Pct(nb.ReflectionAi, nb.ReflectionTried).ToString("0.0", CultureInfo.InvariantCulture) + "%） |");
            sb.AppendLine("| 依頼1回 中央値 / 最大（秒） | " + P(nb.RequestMs, .5) + " / " + P(nb.RequestMs, 1) + "（" + nb.RequestMs.Count + " 回） |");
            sb.AppendLine("| 週の切り替えの待ち 中央値 / 最大（秒） | " + P(waits, .5) + " / " + P(waits, 1) + " |");
            sb.AppendLine();
            sb.AppendLine("落ちた理由（延べ）:");
            sb.AppendLine();
            var reasons = nb.Rejections.GroupBy(r => r).OrderByDescending(x => x.Count()).ToList();
            if (reasons.Count == 0) sb.AppendLine("- なし");
            foreach (var r in reasons) sb.AppendLine("- " + Cell(r.Key) + " × " + r.Count());
            sb.AppendLine();
            sb.AppendLine("### 手帳（学期末の表示。AI の文があればその文）");
            sb.AppendLine();
            sb.AppendLine("| 週 | 文 | AI | 定型文 |");
            sb.AppendLine("|---|---|---|---|");
            var mems = store.Memories(idol);
            foreach (var n in Notebook.Build(run))
            {
                var m = mems.FirstOrDefault(x => x.EventSeq == n.EventSeq);
                bool ai = m != null && m.SummarySource == "ai";
                sb.AppendLine("| " + n.Week + " | " + Cell(ai ? m.Summary : n.Text) + " | " + (ai ? "○" : "") + " | " + Cell(n.Text) + " |");
            }
            sb.AppendLine();
            sb.AppendLine("### 振り返り");
            sb.AppendLine();
            sb.AppendLine("| 週 | 文 | AI |");
            sb.AppendLine("|---|---|---|");
            foreach (var r in store.Reflections(idol).OrderBy(x => x.Week))
                sb.AppendLine("| " + r.Week + " | " + Cell(r.Text) + " | " + (r.TextSource == "ai" ? "○" : "") + " |");
            return sb.ToString();
        }

        static string Cell(string s)
        {
            return (s ?? "").Replace("|", "｜").Replace("\r", "").Replace("\n", "⏎");
        }
    }
}
