using System;
using System.Collections.Generic;
using Bloom.Core;

namespace Bloom.AI.Memory
{
    /// <summary>
    /// イベント → 記憶 の規則（決定的。AI を使わない＝AIオフでも同じ記憶ができる）。
    /// どの出来事を記憶にするか・感情・検索語・定型文をここで決める。
    /// </summary>
    public static class MemoryRules
    {
        public const int SummaryMaxChars = 80;
        public const int QuoteMaxChars = InputFilter.MaxChars;
        public const int MaxKeywords = 12;
        public const int KeywordMaxChars = 40;

        /// <summary>記憶にする出来事の種類と、検索の基本語。ここにない種類（週の開始・計画・カードの出し入れなど）は記憶にしない。</summary>
        static readonly Dictionary<string, string[]> KindKeywords = new Dictionary<string, string[]>
        {
            { "first_meeting", new[] { "初めて", "最初", "出会" } },
            { "audition", new[] { "審査", "ステージ", "本番" } },
            { "live", new[] { "ライブ", "本番", "学期末" } },
            { "studio", new[] { "スタジオ", "練習", "レッスン" } },
            { "self_practice", new[] { "自主練", "練習" } },
            { "job", new[] { "仕事", "現場" } },
            { "side_trip", new[] { "寄り道" } },
            { "remedial", new[] { "補習", "勉強" } },
            { "cheer", new[] { "ひとこと", "本番前" } },
            { "conversation_turn", new[] { "面談", "ノート", "話" } },
            { "promise_made", new[] { "約束" } },
            { "promise_kept", new[] { "約束", "守" } },
            { "promise_broken", new[] { "約束", "破" } },
            { "thought_formed", new[] { "想い", "言葉", "ノート" } },
            { "thought_bloomed", new[] { "想い", "言葉", "咲" } },
            { "value_strain", new[] { "疲れ", "休み" } },
            { "term_end", new[] { "学期", "振り返" } },
        };

        /// <summary>この出来事を記憶にするか。</summary>
        public static bool IsMemorable(GameEvent e)
        {
            if (e == null || !KindKeywords.ContainsKey(e.Kind)) return false;
            switch (e.Kind)
            {
                case "studio": return e.Get("stage") == "3";              // 目標の最上段に届いた日だけ
                case "self_practice": return e.Get("failed") == "1";      // 失敗した日だけ
                default: return e.Importance >= 2;
            }
        }

        public static string Emotion(GameEvent e)
        {
            switch (e.Kind)
            {
                case "audition": return e.Get("passed") == "1" ? "happy" : "frustrated";
                case "live": case "studio": case "promise_kept": case "thought_bloomed": return "happy";
                case "promise_broken": case "self_practice": case "remedial": case "value_strain": return "frustrated";
                case "cheer": return "anxious";
                case "first_meeting": case "promise_made": case "thought_formed": case "conversation_turn": case "side_trip": return "warm";
                default: return "calm";
            }
        }

        static string IntentPhrase(string intentName)
        {
            Intent i;
            if (!Enum.TryParse(intentName, out i)) return "話を聞いてくれた";
            switch (i)
            {
                case Intent.I1Encourage: return "励ましてくれた";
                case Intent.I2Empathize: return "気持ちをわかってくれた";
                case Intent.I3Advise: return "やり方を教えてくれた";
                case Intent.I4Strict: return "厳しいことを言った";
                case Intent.I5Promise: return "約束の話をした";
                case Intent.I6Ask: return "わたしの考えを聞いてくれた";
                case Intent.I7Chat: return "他愛ない話をしてくれた";
                case Intent.I8Apologize: return "謝ってくれた";
                case Intent.I9Praise: return "うまくできたと言ってくれた";
                default: return "首をかしげるようなことを言った";
            }
        }

        static string TopicName(string topicName)
        {
            Topic t;
            return Enum.TryParse(topicName, out t) ? Names.Of(t) : "";
        }

        /// <summary>定型の要約（AIオフ・AI の文が不合格のとき）。数値は入れない（AI が数値を持ち出す手がかりにしない）。</summary>
        public static string TemplateSummary(GameEvent e)
        {
            switch (e.Kind)
            {
                case "conversation_turn":
                    return "週末ノートで「" + TopicName(e.Get("topic")) + "」の話をした。プロデューサーは" + IntentPhrase(e.Get("intent")) + "。";
                case "cheer": return "本番の前に、プロデューサーがひとこと声をかけてくれた。";
                case "self_practice": return "ひとりで練習した。思うようにいかなかった。";
                case "remedial": return "補習を受けた。歌の時間が減って、少し焦った。";
                case "value_strain": return "休みのない週が続いている。少し、息が苦しい。";
                case "term_end": return "学期が終わった。ノートのページが、思ったより埋まっていた。";
                default:
                    string s = Content.NotebookText(e);
                    return s == e.Kind ? "" : s;
            }
        }

        public static List<string> Keywords(GameEvent e)
        {
            var list = new List<string>();
            string[] baseWords;
            if (KindKeywords.TryGetValue(e.Kind, out baseWords)) list.AddRange(baseWords);
            foreach (var key in new[] { "place", "event", "name", "text" })
            {
                string v = e.Get(key);
                if (v.Length > 0 && v.Length <= KeywordMaxChars) list.Add(v);
            }
            if (e.Kind == "conversation_turn")
            {
                string t = TopicName(e.Get("topic"));
                if (t.Length > 0) list.Add(t);
            }
            var dedup = new List<string>();
            foreach (var w in list) if (!dedup.Contains(w)) dedup.Add(w);
            if (dedup.Count > MaxKeywords) dedup.RemoveRange(MaxKeywords, dedup.Count - MaxKeywords);
            return dedup;
        }

        /// <summary>このラン（セーブ）のアイドルの Id。run_start イベントに記録されている。</summary>
        public static string IdolIdOf(RunState run)
        {
            if (run == null) return "";
            foreach (var e in run.Events)
                if (e.Kind == "run_start") return e.Get("character");
            return "";
        }

        /// <summary>固有の名前（寄り道の場所・仕事の名前）。応答文の捏造の検査に使う。</summary>
        public static List<string> KnownEntities(GameData data)
        {
            var list = new List<string>();
            if (data == null) return list;
            foreach (var t in data.SideTrips.Values) if (t.Place.Length > 0 && !list.Contains(t.Place)) list.Add(t.Place);
            foreach (var j in data.Jobs.Values) if (j.Name.Length > 0 && !list.Contains(j.Name)) list.Add(j.Name);
            return list;
        }
    }
}
