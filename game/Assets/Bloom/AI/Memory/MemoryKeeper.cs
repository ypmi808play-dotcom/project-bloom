using System;
using System.Collections.Generic;
using System.Linq;
using Bloom.Core;

namespace Bloom.AI.Memory
{
    /// <summary>
    /// 記憶の作成・上限・振り返り・面談の言葉の保存（すべて規則。AI を使わない）。
    /// ホストは行動のあとに Sync を呼ぶ（何度呼んでも同じ結果になる）。
    /// </summary>
    public static class MemoryKeeper
    {
        /// <summary>1人・1ランあたりの記憶の上限。1学期（10週）の実測はおよそ 50 件（貪欲方策で 49 件）。2学期分強の余裕。学期をまたぐ圧縮は M5-1。</summary>
        public const int MaxMemoriesPerIdol = 120;
        /// <summary>上限を超えても消さない重要度（審査・ライブ・想い・印象的な出会いなど）。</summary>
        public const int ProtectedImportance = 8;
        public const int ReflectionMaxChars = 160;
        /// <summary>学期末の振り返り（30 ④）で触れる記憶の数と、その最低の重要度（手帳に載る重要度）。</summary>
        public const int TermReviewPicks = 3;

        /// <summary>まだ記憶にしていないイベントを取り込み、上限を守り、終わった週の振り返りを書く。</summary>
        /// <param name="termWeeks">学期の週数（Balance.Weeks）。最後の週の振り返りは学期全体の振り返りになる（M4-6、30 ④）。</param>
        public static int Sync(RunState run, RunMemoryStore store, int termWeeks = 10)
        {
            if (run == null || store == null) return 0;
            string idol = MemoryRules.IdolIdOf(run);
            if (idol.Length == 0) return 0;
            var book = store.Book;
            int added = 0;
            int maxSeq = book.LastEventSeq;
            foreach (var e in run.Events)
            {
                if (e.Seq <= book.LastEventSeq) continue;
                if (e.Seq > maxSeq) maxSeq = e.Seq;
                if (!MemoryRules.IsMemorable(e)) continue;
                string summary = MemoryRules.TemplateSummary(e);
                if (summary.Length == 0) continue;
                var m = new MemoryRecord
                {
                    Id = "m" + e.Seq.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    IdolId = idol,
                    EventSeq = e.Seq,
                    Week = e.Week,
                    Kind = e.Kind,
                    Importance = e.Importance,
                    Emotion = MemoryRules.Emotion(e),
                    Summary = summary,
                    SummarySource = "template",
                    Keywords = MemoryRules.Keywords(e),
                };
                string err;
                if (store.TryAdd(m, out err)) added++;
            }
            book.LastEventSeq = maxSeq;
            EnforceCapacity(store, idol);

            // 終わった週（今の週より前、または学期終了後は全週）の振り返り
            int lastDoneWeek = run.Phase == Phase.Finished || run.Phase == Phase.TermEnd ? run.Week : run.Week - 1;
            for (int w = 1; w <= lastDoneWeek; w++)
                if (w == termWeeks) WriteTermReview(store, idol, w);
                else WriteReflection(store, idol, w);

            // 作り直したときも同じ並びになるよう、出来事の順・週の順に保つ（セーブの一致に必要）
            book.Memories.Sort((a, b) => a.EventSeq != b.EventSeq ? a.EventSeq.CompareTo(b.EventSeq) : string.CompareOrdinal(a.IdolId, b.IdolId));
            book.Reflections.Sort((a, b) => a.Week != b.Week ? a.Week.CompareTo(b.Week) : string.CompareOrdinal(a.IdolId, b.IdolId));
            return added;
        }

        /// <summary>上限を超えたら、重要度の低い順・古い順に消す。重要度 8 以上と約束の記憶は消さない。</summary>
        public static int EnforceCapacity(RunMemoryStore store, string idol)
        {
            var all = store.Memories(idol);
            int over = all.Count - MaxMemoriesPerIdol;
            if (over <= 0) return 0;
            var victims = all
                .Where(m => m.Importance < ProtectedImportance && !m.Kind.StartsWith("promise", StringComparison.Ordinal))
                .OrderBy(m => m.Importance).ThenBy(m => m.EventSeq)
                .Take(over).ToList();
            foreach (var v in victims) store.Remove(idol, v.Id);
            return victims.Count;
        }

        /// <summary>その週の記憶から振り返り（S-02 の元）を書く。記憶がなければ書かない。</summary>
        public static ReflectionRecord WriteReflection(RunMemoryStore store, string idol, int week)
        {
            if (store.Reflections(idol).Any(r => r.Week == week)) return null;
            var picks = store.Memories(idol)
                .Where(m => m.Week == week && m.Importance >= 3)
                .OrderByDescending(m => m.Importance).ThenBy(m => m.EventSeq)
                .Take(2).ToList();
            if (picks.Count == 0) return null;
            string text = "第" + week.ToString(System.Globalization.CultureInfo.InvariantCulture) + "週のノートを読み返す。" + picks[0].Summary;
            if (picks.Count > 1 && text.Length + picks[1].Summary.Length <= ReflectionMaxChars) text += picks[1].Summary;
            else if (picks.Count > 1) picks.RemoveAt(1);
            if (text.Length > ReflectionMaxChars) text = text.Substring(0, ReflectionMaxChars);
            var r = new ReflectionRecord
            {
                Id = "r" + week.ToString(System.Globalization.CultureInfo.InvariantCulture),
                IdolId = idol,
                Week = week,
                SourceMemoryIds = picks.Select(m => m.Id).ToList(),
                Text = text,
                TextSource = "template",
            };
            string err;
            return store.TryAddReflection(r, out err) ? r : null;
        }

        /// <summary>
        /// 学期末の振り返り（30 ④「この学期のノートを最初から読み返す。手帳の記憶のうち重要度の高い3つに触れる」）。
        /// 第 week 週の振り返りとして保存する。学期の終わりそのもの（term_end）は選ばない。
        /// </summary>
        public static ReflectionRecord WriteTermReview(RunMemoryStore store, string idol, int week)
        {
            if (store.Reflections(idol).Any(r => r.Week == week)) return null;
            var picks = store.Memories(idol)
                .Where(m => m.Week <= week && m.Importance >= Notebook.MinImportance && m.Kind != "term_end")
                .OrderByDescending(m => m.Importance).ThenBy(m => m.EventSeq)
                .Take(TermReviewPicks)
                .OrderBy(m => m.EventSeq).ToList();
            if (picks.Count == 0) return WriteReflection(store, idol, week);
            string text = "この学期のノートを、最初から読み返す。";
            var used = new List<MemoryRecord>();
            foreach (var m in picks)
            {
                if (text.Length + m.Summary.Length > ReflectionMaxChars) continue;
                text += m.Summary;
                used.Add(m);
            }
            if (used.Count == 0) return WriteReflection(store, idol, week);
            var r = new ReflectionRecord
            {
                Id = "r" + week.ToString(System.Globalization.CultureInfo.InvariantCulture),
                IdolId = idol,
                Week = week,
                SourceMemoryIds = used.Select(m => m.Id).ToList(),
                Text = text,
                TextSource = "template",
            };
            string err;
            return store.TryAddReflection(r, out err) ? r : null;
        }

        /// <summary>
        /// 面談のプレイヤーの言葉を、直前の面談の記憶に添える（「覚えていてくれる」の素材）。
        /// 保存するのは、意図が確定し（Apply／確認UIで確定）、トーン違反でない言葉だけ。入力フィルタ（個人情報の伏せ字）を通した文を残す。
        /// 呼ぶのは Game.AnswerWithIntent の直後。
        /// </summary>
        public static bool AttachQuote(RunState run, RunMemoryStore store, string playerText, IntentDecision decision)
        {
            if (run == null || store == null || decision == null) return false;
            if (decision.Kind != DecisionKind.Apply && decision.Kind != DecisionKind.Clarify) return false;
            if (decision.Tone != ToneViolation.None) return false;
            var input = InputFilter.Check(playerText);
            if (!input.Ok || input.ForceMeta) return false;

            Sync(run, store);
            var last = run.Events.LastOrDefault(e => e.Kind == "conversation_turn");
            if (last == null) return false;
            string idol = MemoryRules.IdolIdOf(run);
            var m = store.Memories(idol).FirstOrDefault(x => x.EventSeq == last.Seq);
            if (m == null) return false;
            string err;
            return store.TrySetQuote(idol, m.Id, input.Text, out err);
        }
    }
}
