using System.Collections.Generic;

namespace Bloom.Core
{
    public sealed class NotebookEntry
    {
        public int Week;
        public int Importance;
        public string Kind = "";
        public string Text = "";
        public int EventSeq;
    }

    /// <summary>
    /// 手帳（20 8章）。イベントログから重要度の高い出来事を選び、AIオフのテンプレート文で書く。
    /// M4 では Text をAI生成文に差し替えるが、選ぶ出来事（事実）はこのログから変えない。
    /// </summary>
    public static class Notebook
    {
        public const int MinImportance = 5;
        public const int MaxEntries = 12;

        public static List<NotebookEntry> Build(RunState run)
        {
            var candidates = new List<GameEvent>();
            foreach (var e in run.Events)
                if (e.Importance >= MinImportance && e.Kind != "term_end") candidates.Add(e);

            // 重要度の高い順に12件を残し、週の順に並べる
            candidates.Sort((a, b) => a.Importance != b.Importance ? b.Importance.CompareTo(a.Importance) : a.Seq.CompareTo(b.Seq));
            if (candidates.Count > MaxEntries) candidates.RemoveRange(MaxEntries, candidates.Count - MaxEntries);
            candidates.Sort((a, b) => a.Seq.CompareTo(b.Seq));

            var list = new List<NotebookEntry>();
            foreach (var e in candidates)
                list.Add(new NotebookEntry { Week = e.Week, Importance = e.Importance, Kind = e.Kind, Text = Content.NotebookText(e), EventSeq = e.Seq });
            return list;
        }
    }
}
