using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Bloom.Core;

namespace Bloom.AI.Memory
{
    /// <summary>手帳・振り返りの文を書いた結果（ログ・計測用）。</summary>
    public sealed class NotebookWriteReport
    {
        /// <summary>何もしなかった理由（"no writer"・"unavailable" など）。空なら実行した。</summary>
        public string Skipped = "";
        public int SummaryTried, SummaryAi, ReflectionTried, ReflectionAi;
        /// <summary>依頼1回ごとの時間（ミリ秒）。</summary>
        public List<long> RequestMs = new List<long>();
        /// <summary>落ちた理由（再生成を含む延べ）。</summary>
        public List<string> Rejections = new List<string>();
        /// <summary>採用した文（"m12: …" / "r3: …"）。人による口調の確認用。</summary>
        public List<string> Adopted = new List<string>();

        public void Add(NotebookWriteReport o)
        {
            if (o == null) return;
            SummaryTried += o.SummaryTried; SummaryAi += o.SummaryAi;
            ReflectionTried += o.ReflectionTried; ReflectionAi += o.ReflectionAi;
            RequestMs.AddRange(o.RequestMs); Rejections.AddRange(o.Rejections); Adopted.AddRange(o.Adopted);
        }
    }

    /// <summary>
    /// M4-6: 手帳（S-01）と振り返り（S-02）の文を AI で書き直す。
    ///
    /// - 書き直すのは「すでに規則で作られた記憶・振り返りの文」だけ。どの出来事を残すか、重要度、元の記憶は変えない（20 8章、05 S-01）。
    /// - 採用は RunMemoryStore の検査（出力検査・その出来事にない名前・約束・数字の禁止）に通ったときだけ。
    ///   不合格なら1回だけ書き直させ、なお不合格なら定型文のまま（50 M4-6 の完了条件）。
    /// - 数値には一切触れない。AI が使えなければ何もしない（定型文で成立する）。
    /// - 一度試して落ちた記録は、このオブジェクトが生きている間は再挑戦しない（毎週同じ依頼を繰り返さない）。
    /// </summary>
    public sealed class NotebookWriter
    {
        /// <summary>書き直す記憶の重要度の下限（手帳に載る出来事。Notebook.MinImportance）。</summary>
        public const int MinImportance = Notebook.MinImportance;
        public const int SummaryTargetChars = 60;

        readonly ILlmProvider llm;
        readonly string summaryPrompt;
        readonly string reflectionPrompt;
        readonly HashSet<string> attempted = new HashSet<string>();

        public int TimeoutMs { get; set; } = 10000;
        /// <summary>1回の WriteAsync で送る依頼の上限（週の切り替えで待たせすぎない）。</summary>
        public int MaxRequestsPerCall { get; set; } = 12;
        public double Temperature { get; set; } = 0.7;
        /// <summary>学期の週数。この週の振り返りは学期全体の振り返り（MemoryKeeper.WriteTermReview）。</summary>
        public int TermWeeks { get; set; } = 10;
        /// <summary>配信モード（M4-8）。AI の文に配信用の追加の禁止語の検査をかける（2026-12-03 ユーザー判断）。</summary>
        public bool StreamingMode { get; set; }
        /// <summary>
        /// 1学期で海・天気のたとえを使ってよい回数（手帳と振り返りの合計。2026-12-03 ユーザー判断: 1回目の実測で振り返り9件中8件に出たため）。
        /// 使い切ったあとにたとえを書いた文は落として書き直させる。
        /// </summary>
        public int MetaphorBudget { get; set; } = 2;

        /// <summary>たとえとして数える語（海・天気）。</summary>
        public static readonly string[] MetaphorWords = { "海", "波", "水面", "凪", "潮", "雲", "雨", "天気", "晴れ", "嵐", "風" };

        static bool HasMetaphor(string text)
        {
            foreach (var w in MetaphorWords) if (text.Contains(w)) return true;
            return false;
        }

        /// <summary>この記憶の文に、すでに AI の文でたとえを使った回数。</summary>
        static int MetaphorsUsed(RunMemoryStore store, string idol)
        {
            return store.Memories(idol).Count(m => m.SummarySource == "ai" && HasMetaphor(m.Summary))
                 + store.Reflections(idol).Count(r => r.TextSource == "ai" && HasMetaphor(r.Text));
        }

        /// <summary>約束の記録の「」の中（約束の中身）。約束でなければ空。AI の文はこれをそのまま含む必要がある。</summary>
        public static string PromiseContent(MemoryRecord m)
        {
            if (m == null || !m.Kind.StartsWith("promise", StringComparison.Ordinal)) return "";
            string s = m.Summary ?? "";
            int a = s.IndexOf('「'), b = s.LastIndexOf('」');
            return a >= 0 && b > a + 1 ? s.Substring(a + 1, b - a - 1) : "";
        }

        /// <summary>配信モードで画面に出してよい文か（AI の文が配信用の禁止語を含まない）。</summary>
        public static bool PassesStreaming(string text)
        {
            return OutputChecker.StreamingWordProblems(text).Count == 0;
        }

        /// <summary>採用の前の、書き手の側の検査（たとえの回数・約束の中身・配信モード）。null なら合格。</summary>
        string PreCheck(string text, bool metaphorAllowed, string promise)
        {
            if (!metaphorAllowed && HasMetaphor(text)) return "metaphor: over budget";
            if (promise.Length > 0 && !text.Contains(promise)) return "promise: content changed";
            if (StreamingMode)
            {
                var p = OutputChecker.StreamingWordProblems(text);
                if (p.Count > 0) return p[0];
            }
            return null;
        }

        static string MetaphorLine(bool allowed)
        {
            return allowed ? "たとえ（海・天気・本）は使わなくてよい。使うなら1つだけ。" : "海・波・水面・天気・風のたとえは使わない。";
        }

        public NotebookWriter(ILlmProvider llm, string summaryPrompt, string reflectionPrompt)
        {
            this.llm = llm ?? throw new ArgumentNullException("llm");
            this.summaryPrompt = summaryPrompt ?? "";
            this.reflectionPrompt = reflectionPrompt ?? "";
        }

        static string KindLabel(string kind)
        {
            switch (kind)
            {
                case "first_meeting": return "プロデューサーと初めて会った";
                case "audition": return "ステージ審査";
                case "live": return "学期末ライブ";
                case "studio": return "スタジオでの練習";
                case "self_practice": return "ひとりでの練習";
                case "job": return "仕事";
                case "side_trip": return "寄り道";
                case "remedial": return "補習";
                case "cheer": return "本番前のひとこと";
                case "conversation_turn": return "週末ノート（面談）";
                case "promise_made": return "約束をした";
                case "promise_kept": return "約束を守れた";
                case "promise_broken": return "約束を守れなかった";
                case "thought_formed": return "想い（大切な言葉）が生まれた";
                case "thought_bloomed": return "想いが開花した";
                case "value_strain": return "休みのない週が続いた";
                case "term_end": return "学期の終わり";
                default: return "出来事";
            }
        }

        static string WeekLabel(int week)
        {
            return "第" + week.ToString(System.Globalization.CultureInfo.InvariantCulture) + "週";
        }

        static string SummaryUser(MemoryRecord m, bool metaphorAllowed)
        {
            var sb = new StringBuilder();
            sb.Append("# 出来事\n");
            sb.Append("- いつ: ").Append(WeekLabel(m.Week)).Append('\n');
            sb.Append("- 種類: ").Append(KindLabel(m.Kind)).Append('\n');
            sb.Append("- 記録: ").Append(m.Summary).Append('\n');
            sb.Append("\n# 書くこと\nこの出来事を、文が手帳に書く1〜2文にする（").Append(SummaryTargetChars).Append("文字以内）。");
            sb.Append("「記録」にない出来事・場所・人・約束・数字は書かない。");
            string promise = PromiseContent(m);
            if (promise.Length > 0) sb.Append("約束の中身「").Append(promise).Append("」は、言い換えずにそのまま「」に入れて書く。");
            sb.Append(MetaphorLine(metaphorAllowed));
            return sb.ToString();
        }

        static string ReflectionUser(ReflectionRecord r, IList<MemoryRecord> sources, bool termReview, bool metaphorAllowed)
        {
            var sb = new StringBuilder();
            sb.Append(termReview ? "# 学期の終わりの振り返り\nこの学期のノートを最初から読み返して、" : "# 週末の振り返り\n" + WeekLabel(r.Week) + "のノートを読み返して、");
            sb.Append("文が短い独白を書く。\n\n# 触れてよい記録\n");
            foreach (var m in sources) sb.Append("- ").Append(WeekLabel(m.Week)).Append("（").Append(KindLabel(m.Kind)).Append("）: ").Append(m.Summary).Append('\n');
            sb.Append("\n# 書くこと\n2〜4文、120文字以内。上の記録にない出来事・場所・人・約束・数字は書かない。");
            if (termReview) sb.Append("記録のそれぞれに、ひとことずつ触れる。");
            sb.Append("約束に触れるときは、中身をぼかさず具体的に書く。");
            sb.Append(MetaphorLine(metaphorAllowed));
            return sb.ToString();
        }

        async Task<string> RequestAsync(string system, string user, int maxTokens, NotebookWriteReport rep, CancellationToken ct)
        {
            var sw = Stopwatch.StartNew();
            var res = await llm.GenerateAsync(new LlmRequest
            {
                System = system, User = user, Temperature = Temperature, MaxTokens = maxTokens, TimeoutMs = TimeoutMs,
            }, null, ct).ConfigureAwait(false);
            rep.RequestMs.Add(sw.ElapsedMilliseconds);
            if (!res.Ok) { rep.Rejections.Add("llm: " + res.Error); return null; }
            return OutputChecker.NormalizeReply(res.Text);
        }

        /// <summary>まだ定型文の記憶・振り返りを書き直す。呼ぶ前に MemoryKeeper.Sync を済ませておく（ConversationDriver.WriteNotebookAsync）。</summary>
        public async Task<NotebookWriteReport> WriteAsync(RunMemoryStore store, string idol, CancellationToken ct)
        {
            var rep = new NotebookWriteReport();
            if (store == null || string.IsNullOrEmpty(idol)) { rep.Skipped = "no store"; return rep; }
            if (!llm.IsAvailable) { rep.Skipped = "unavailable"; return rep; }
            int requests = 0;

            // 1) 手帳の文（重要な出来事の記憶）。出来事の順に。
            var targets = store.Memories(idol)
                .Where(m => m.SummarySource == "template" && m.Importance >= MinImportance && !attempted.Contains(m.Id))
                .OrderBy(m => m.EventSeq).ToList();
            foreach (var m in targets)
            {
                if (ct.IsCancellationRequested || !llm.IsAvailable || requests >= MaxRequestsPerCall) return rep;
                attempted.Add(m.Id);
                rep.SummaryTried++;
                bool metaphorOk = MetaphorsUsed(store, idol) < MetaphorBudget;
                string promise = PromiseContent(m);
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    if (requests >= MaxRequestsPerCall) break;
                    requests++;
                    string text = await RequestAsync(summaryPrompt, SummaryUser(m, metaphorOk), 160, rep, ct).ConfigureAwait(false);
                    if (text == null) break;   // 通信の失敗は書き直しても同じ。定型文のまま
                    string err = PreCheck(text, metaphorOk, promise);
                    if (err != null) { rep.Rejections.Add(err); continue; }
                    if (store.TrySetSummary(idol, m.Id, text, "ai", out err)) { rep.SummaryAi++; rep.Adopted.Add(m.Id + ": " + text); break; }
                    rep.Rejections.Add(err);
                }
            }

            // 2) 振り返り（週ごと・学期末）。元の記憶の今の文（AI の文に差し替わっていればその文）を渡す。
            var mems = store.Memories(idol);
            var refl = store.Reflections(idol)
                .Where(r => r.TextSource == "template" && !attempted.Contains(r.Id))
                .OrderBy(r => r.Week).ToList();
            foreach (var r in refl)
            {
                if (ct.IsCancellationRequested || !llm.IsAvailable || requests >= MaxRequestsPerCall) return rep;
                var sources = r.SourceMemoryIds.Select(id => mems.FirstOrDefault(x => x.Id == id)).Where(x => x != null).ToList();
                if (sources.Count == 0) continue;
                bool termReview = r.Week == TermWeeks;
                attempted.Add(r.Id);
                rep.ReflectionTried++;
                bool metaphorOk = MetaphorsUsed(store, idol) < MetaphorBudget;
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    if (requests >= MaxRequestsPerCall) break;
                    requests++;
                    string text = await RequestAsync(reflectionPrompt, ReflectionUser(r, sources, termReview, metaphorOk), 240, rep, ct).ConfigureAwait(false);
                    if (text == null) break;
                    string err = PreCheck(text, metaphorOk, "");
                    if (err != null) { rep.Rejections.Add(err); continue; }
                    if (store.TrySetReflectionText(idol, r.Id, text, "ai", out err)) { rep.ReflectionAi++; rep.Adopted.Add(r.Id + ": " + text); break; }
                    rep.Rejections.Add(err);
                }
            }
            return rep;
        }
    }
}
