using System;
using System.Collections.Generic;
using System.Linq;
using Bloom.Core;

namespace Bloom.AI.Memory
{
    /// <summary>
    /// 記憶の保存口（50 前提C）。MVP はセーブ内の JSON（RunMemoryStore）。段階1で SQLite に差し替えられるようにする。
    /// すべての操作はアイドルの Id を取り、ほかのアイドルの記憶とは混ざらない。
    /// AI に開かれているのは「既存の記憶の文を、検査に通った文に差し替える」ことだけ。
    /// 記憶を作る・消す・重要度を変えるのは規則（MemoryKeeper）だけが行う。
    /// </summary>
    public interface IMemoryStore
    {
        IReadOnlyList<MemoryRecord> Memories(string idolId);
        IReadOnlyList<ReflectionRecord> Reflections(string idolId);
        bool TryAdd(MemoryRecord m, out string error);
        bool TryAddReflection(ReflectionRecord r, out string error);
        bool TrySetSummary(string idolId, string memoryId, string text, string source, out string error);
        /// <summary>振り返りの文の差し替え（M4-6）。元の記憶（SourceMemoryIds）は変えられない。</summary>
        bool TrySetReflectionText(string idolId, string reflectionId, string text, string source, out string error);
        bool TrySetQuote(string idolId, string memoryId, string quote, out string error);
        bool Remove(string idolId, string memoryId);
        int RemoveAllQuotes(string idolId);
    }

    /// <summary>RunState.Memory（セーブ内 JSON）に保存する実装。追加のたびに実在のイベントと照合する。</summary>
    public sealed class RunMemoryStore : IMemoryStore
    {
        readonly RunState run;
        readonly OutputChecker checker;

        public RunMemoryStore(RunState run, OutputChecker checker = null)
        {
            this.run = run ?? throw new ArgumentNullException("run");
            if (run.Memory == null) run.Memory = new MemoryBook();
            this.checker = checker ?? new OutputChecker();
        }

        public MemoryBook Book { get { return run.Memory; } }

        public IReadOnlyList<MemoryRecord> Memories(string idolId)
        {
            return run.Memory.Memories.Where(m => m.IdolId == idolId).ToList();
        }

        public IReadOnlyList<ReflectionRecord> Reflections(string idolId)
        {
            return run.Memory.Reflections.Where(r => r.IdolId == idolId).ToList();
        }

        GameEvent FindEvent(int seq)
        {
            // Seq は 1 から連番で追加される。ふつうは位置で引けるが、念のため照合する。
            int i = seq - 1;
            if (i >= 0 && i < run.Events.Count && run.Events[i].Seq == seq) return run.Events[i];
            return run.Events.FirstOrDefault(e => e.Seq == seq);
        }

        MemoryRecord Find(string idolId, string id)
        {
            return run.Memory.Memories.FirstOrDefault(m => m.IdolId == idolId && m.Id == id);
        }

        /// <summary>このセーブのアイドルの記憶としてだけ追加できる（イベントはそのアイドルのランのもの）。</summary>
        string CheckIdol(string idolId)
        {
            string owner = MemoryRules.IdolIdOf(run);
            if (string.IsNullOrEmpty(idolId)) return "idol id empty";
            if (owner.Length == 0) return "run has no run_start";
            if (idolId != owner) return "idol mismatch: " + idolId + " != " + owner;
            return null;
        }

        /// <summary>記憶1件の検査（追加時とロード時の両方で使う）。null なら合格。</summary>
        public string Validate(MemoryRecord m)
        {
            if (m == null) return "null";
            string err = CheckIdol(m.IdolId);
            if (err != null) return err;
            if (string.IsNullOrEmpty(m.Id)) return "id empty";
            var e = FindEvent(m.EventSeq);
            if (e == null) return "event not found: " + m.EventSeq;
            if (e.Kind != m.Kind) return "kind mismatch";
            if (e.Week != m.Week) return "week mismatch";
            if (e.Importance != m.Importance) return "importance mismatch";
            if (!MemoryRules.IsMemorable(e)) return "event is not memorable";
            if (m.Summary == null || m.Summary.Length == 0 || m.Summary.Length > MemoryRules.SummaryMaxChars) return "summary length";
            if (m.SummarySource != "template" && m.SummarySource != "ai") return "summary source";
            if (m.SummarySource == "ai")
            {
                var problems = checker.Check(m.Summary, SummaryFacts(e));
                if (problems.Count > 0) return "ai summary rejected: " + problems[0];
            }
            else if (m.Summary != MemoryRules.TemplateSummary(e)) return "template summary altered";
            // 感情と検索語は規則で決まる。違っていれば改ざん（検索の順位を歪める）とみなす。
            if (m.Emotion != MemoryRules.Emotion(e)) return "emotion altered";
            if (m.Keywords == null || !m.Keywords.SequenceEqual(MemoryRules.Keywords(e))) return "keywords altered";
            if (m.Quote == null) return "quote null";
            if (m.Quote.Length > 0)
            {
                if (m.Kind != "conversation_turn") return "quote on non-conversation";
                if (m.Quote.Length > MemoryRules.QuoteMaxChars || m.Quote.IndexOf('<') >= 0 || m.Quote.IndexOf('>') >= 0) return "quote format";
            }
            return null;
        }

        /// <summary>AI が書いた要約の検査条件: 短く、数字を使わず、その出来事にない名前・約束に触れない。</summary>
        ReplyFacts SummaryFacts(GameEvent e)
        {
            var facts = new ReplyFacts
            {
                MaxChars = MemoryRules.SummaryMaxChars,
                MaxSentences = 3,
                PromiseInPlay = e.Kind.StartsWith("promise", StringComparison.Ordinal),
                ForbidDigits = true,
            };
            string ownText = string.Join(" ", e.Data.Values);
            foreach (var name in knownEntities)
                if (!ownText.Contains(name)) facts.ForbiddenMentions.Add(name);
            return facts;
        }

        List<string> knownEntities = new List<string>();

        /// <summary>捏造の検査に使う固有名（寄り道の場所・仕事）。GameData から渡す。</summary>
        public RunMemoryStore WithKnownEntities(IEnumerable<string> names)
        {
            knownEntities = names == null ? new List<string>() : names.ToList();
            return this;
        }

        public bool TryAdd(MemoryRecord m, out string error)
        {
            error = Validate(m);
            if (error != null) return false;
            if (run.Memory.Memories.Any(x => x.IdolId == m.IdolId && (x.Id == m.Id || x.EventSeq == m.EventSeq))) { error = "duplicate"; return false; }
            run.Memory.Memories.Add(m);
            return true;
        }

        public bool TryAddReflection(ReflectionRecord r, out string error)
        {
            error = ValidateReflection(r);
            if (error != null) return false;
            if (run.Memory.Reflections.Any(x => x.IdolId == r.IdolId && (x.Id == r.Id || x.Week == r.Week))) { error = "duplicate"; return false; }
            run.Memory.Reflections.Add(r);
            return true;
        }

        public string ValidateReflection(ReflectionRecord r)
        {
            if (r == null) return "null";
            string err = CheckIdol(r.IdolId);
            if (err != null) return err;
            if (string.IsNullOrEmpty(r.Id)) return "id empty";
            if (r.SourceMemoryIds == null || r.SourceMemoryIds.Count == 0) return "no source memories";
            foreach (var id in r.SourceMemoryIds)
            {
                var m = Find(r.IdolId, id);
                if (m == null) return "source memory not found: " + id;
                if (m.Week > r.Week) return "source memory from the future";
            }
            if (string.IsNullOrEmpty(r.Text) || r.Text.Length > 160) return "text length";
            if (r.TextSource != "template" && r.TextSource != "ai") return "text source";
            if (r.TextSource == "ai")
            {
                var facts = new ReplyFacts { MaxChars = 160, MaxSentences = 5, ForbidDigits = true };
                facts.PromiseInPlay = r.SourceMemoryIds.Any(id => Find(r.IdolId, id).Kind.StartsWith("promise", StringComparison.Ordinal));
                string sources = string.Join(" ", r.SourceMemoryIds.Select(id => Find(r.IdolId, id).Summary));
                foreach (var name in knownEntities) if (!sources.Contains(name)) facts.ForbiddenMentions.Add(name);
                var problems = checker.Check(r.Text, facts);
                if (problems.Count > 0) return "ai text rejected: " + problems[0];
            }
            return null;
        }

        /// <summary>要約の差し替え。AI の文は出力検査を通ったときだけ採用し、不合格なら元の文のまま。</summary>
        public bool TrySetSummary(string idolId, string memoryId, string text, string source, out string error)
        {
            var m = Find(idolId, memoryId);
            if (m == null) { error = "memory not found"; return false; }
            var copy = Clone(m);
            copy.Summary = (text ?? "").Trim();
            copy.SummarySource = source;
            error = Validate(copy);
            if (error != null) return false;
            m.Summary = copy.Summary;
            m.SummarySource = copy.SummarySource;
            return true;
        }

        /// <summary>振り返りの文の差し替え（M4-6）。AI の文は出力検査を通ったときだけ採用し、不合格なら元の文のまま。</summary>
        public bool TrySetReflectionText(string idolId, string reflectionId, string text, string source, out string error)
        {
            var r = run.Memory.Reflections.FirstOrDefault(x => x.IdolId == idolId && x.Id == reflectionId);
            if (r == null) { error = "reflection not found"; return false; }
            var copy = new ReflectionRecord
            {
                Id = r.Id, IdolId = r.IdolId, Week = r.Week,
                SourceMemoryIds = new List<string>(r.SourceMemoryIds), Text = (text ?? "").Trim(), TextSource = source,
            };
            error = ValidateReflection(copy);
            if (error != null) return false;
            r.Text = copy.Text;
            r.TextSource = copy.TextSource;
            return true;
        }

        public bool TrySetQuote(string idolId, string memoryId, string quote, out string error)
        {
            var m = Find(idolId, memoryId);
            if (m == null) { error = "memory not found"; return false; }
            var copy = Clone(m);
            copy.Quote = quote ?? "";
            error = Validate(copy);
            if (error != null) return false;
            m.Quote = copy.Quote;
            return true;
        }

        public bool Remove(string idolId, string memoryId)
        {
            var m = Find(idolId, memoryId);
            if (m == null) return false;
            run.Memory.Memories.Remove(m);
            // 振り返りの元が消えたら、その振り返りも消す（裏付けのない文を残さない）
            run.Memory.Reflections.RemoveAll(r => r.IdolId == idolId && r.SourceMemoryIds.Contains(memoryId));
            return true;
        }

        public int RemoveAllQuotes(string idolId)
        {
            int n = 0;
            foreach (var m in run.Memory.Memories)
                if (m.IdolId == idolId && m.Quote.Length > 0) { m.Quote = ""; n++; }
            return n;
        }

        /// <summary>
        /// ロード直後の検査。壊れた・改ざんされた・裏付けのない記録を取り除き、取り除いた理由を返す。
        /// 記憶は events から作り直せるため、取り除いたものは次の Sync で定型文として戻る（重要なもの）か、消えたままになる。
        /// </summary>
        public List<string> Sanitize()
        {
            var removed = new List<string>();
            var book = run.Memory;
            if (book.Memories == null) book.Memories = new List<MemoryRecord>();
            if (book.Reflections == null) book.Reflections = new List<ReflectionRecord>();

            var keep = new List<MemoryRecord>();
            var seenIds = new HashSet<string>();
            var seenSeqs = new HashSet<string>();
            foreach (var m in book.Memories)
            {
                string err = Validate(m);
                if (err == null && m != null && !seenIds.Add(m.IdolId + "\u0001" + m.Id)) err = "duplicate id";
                if (err == null && !seenSeqs.Add(m.IdolId + "\u0001" + m.EventSeq)) err = "duplicate event";
                if (err == null) keep.Add(m);
                else removed.Add((m == null ? "?" : m.Id) + ": " + err);
            }
            // 1件でも取り除いたら、取り込みをやり直す（events から定型文で作り直せるものは戻る）
            if (keep.Count != book.Memories.Count) book.LastEventSeq = 0;
            book.Memories = keep;

            var keepR = new List<ReflectionRecord>();
            var seenR = new HashSet<string>();
            foreach (var r in book.Reflections)
            {
                string err = ValidateReflection(r);
                if (err == null && !seenR.Add(r.IdolId + "\u0001" + r.Week)) err = "duplicate week";
                if (err == null) keepR.Add(r);
                else removed.Add("reflection " + (r == null ? "?" : r.Id) + ": " + err);
            }
            book.Reflections = keepR;

            int maxSeq = run.NextEventSeq - 1;
            if (book.LastEventSeq < 0 || book.LastEventSeq > maxSeq)
            {
                removed.Add("LastEventSeq reset: " + book.LastEventSeq);
                book.LastEventSeq = 0;
            }
            return removed;
        }

        static MemoryRecord Clone(MemoryRecord m)
        {
            return new MemoryRecord
            {
                Id = m.Id, IdolId = m.IdolId, EventSeq = m.EventSeq, Week = m.Week, Kind = m.Kind, Importance = m.Importance,
                Emotion = m.Emotion, Summary = m.Summary, SummarySource = m.SummarySource, Keywords = new List<string>(m.Keywords ?? new List<string>()),
                Quote = m.Quote,
            };
        }
    }
}
