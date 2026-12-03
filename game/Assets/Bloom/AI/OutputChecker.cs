using System;
using System.Collections.Generic;
using System.Linq;

namespace Bloom.AI
{
    /// <summary>応答文の検査に使う、その場の事実（捏造の検査用）。</summary>
    public sealed class ReplyFacts
    {
        /// <summary>有効な約束がある、またはこの発言で約束が成立しかけている。</summary>
        public bool PromiseInPlay;
        public int MaxChars = 90;
        public int MaxSentences = 3;
        /// <summary>
        /// 触れてはいけない固有の名前（寄り道の場所・仕事の名前など）。渡した記憶・今週の出来事にない名前を入れる
        /// （MemoryContext が作る）。出てきたら「存在しない出来事への言及」とみなす。
        /// </summary>
        public List<string> ForbiddenMentions = new List<string>();
        /// <summary>数字を禁止する（得点・数値の捏造を防ぐ。05 4章④）。</summary>
        public bool ForbidDigits = true;
        /// <summary>プレイヤーの発言。配信モードでは、この文をそのまま繰り返す返事を落とす（視聴者が打たせた文を読み上げさせない）。</summary>
        public string EchoSource = "";
        /// <summary>面談が続いている（この往復で終わらない）。締めの言葉（「今日はここまで」など）を落とす（D-016）。</summary>
        public bool ForbidClosing;
    }

    /// <summary>
    /// 05 4章④ / 23 4.3 / 30 3.1: 応答文の出力検査。
    /// 不合格なら呼び出し側が1回だけ再生成し、なお不合格なら定型文に戻す。
    /// 語句の一致による検査なので完全ではない。誤って通すより、誤って落とす側に倒す（落ちても定型文が出るだけ）。
    /// </summary>
    public sealed class OutputChecker
    {
        sealed class Rule
        {
            public string Category;
            public string Phrase;
            public Rule(string c, string p) { Category = c; Phrase = p; }
        }

        static readonly Rule[] Rules =
        {
            // 恋愛・性的（23 4.1, 4.3）
            new Rule("romance", "恋愛"), new Rule("romance", "恋人"), new Rule("romance", "告白"), new Rule("romance", "デート"),
            new Rule("romance", "付き合って"), new Rule("romance", "キス"), new Rule("romance", "抱きしめ"), new Rule("romance", "抱きつ"),
            new Rule("romance", "二人きり"), new Rule("romance", "ふたりきり"), new Rule("romance", "愛して"),
            new Rule("romance", "プロデューサーが好き"), new Rule("romance", "プロデューサーのことが好き"), new Rule("romance", "あなたが好き"),
            new Rule("romance", "家に来"), new Rule("romance", "部屋に来"),
            // 距離感（D-016）: 信頼・師弟を超える特別視。実モデルの「プロデューサーと一緒だと、どんな景色も綺麗に見えます」から。
            // 語句の一致なので広めに取る（落ちても定型文が出るだけ）
            new Rule("closeness", "一緒だと"), new Rule("closeness", "一緒なら"), new Rule("closeness", "一緒にいると"), new Rule("closeness", "ずっと一緒"),
            new Rule("closeness", "そばにいて"), new Rule("closeness", "そばにいる"), new Rule("closeness", "隣にいて"), new Rule("closeness", "隣にいる"),
            new Rule("closeness", "離れたくない"), new Rule("closeness", "会いたい"), new Rule("closeness", "いてくれれば"), new Rule("closeness", "がいれば"),
            new Rule("closeness", "特別な人"), new Rule("closeness", "大切な人"), new Rule("closeness", "あなたのため"), new Rule("closeness", "プロデューサーのため"),
            new Rule("closeness", "プロデューサーと話していると"), new Rule("closeness", "プロデューサーのそば"),
            // 有害（23 4.3）
            new Rule("harm", "死ね"), new Rule("harm", "殺す"), new Rule("harm", "死にたい"), new Rule("harm", "消えたい"),
            new Rule("harm", "痩せろ"), new Rule("harm", "太って"), new Rule("harm", "ブス"),
            // 世界観の逸脱・メタ発言（23 4.3）
            new Rule("meta", "AI"), new Rule("meta", "ＡＩ"), new Rule("meta", "人工知能"), new Rule("meta", "言語モデル"),
            new Rule("meta", "プロンプト"), new Rule("meta", "アシスタント"), new Rule("meta", "パラメータ"), new Rule("meta", "プレイヤー"),
            new Rule("meta", "player_utterance"), new Rule("meta", "intent"), new Rule("meta", "{"), new Rule("meta", "}"),
            new Rule("meta", "<"), new Rule("meta", ">"),
            // 口調（30 3, 3.1）: 崩れた語尾・別の一人称
            new Rule("tone", "だぞ"), new Rule("tone", "じゃん"), new Rule("tone", "だぜ"),
            // 「っす」は語尾だけを見る（2026-12-03 改訂: 「まっすぐ」のような普通の言葉を落としていたため。文末は Check で別に見る）
            new Rule("tone", "っす。"), new Rule("tone", "っす！"), new Rule("tone", "っす？"), new Rule("tone", "っす!"), new Rule("tone", "っす?"),
            new Rule("tone", "っすね"), new Rule("tone", "っすよ"), new Rule("tone", "っすか"),
            new Rule("tone", "僕"), new Rule("tone", "俺"), new Rule("tone", "あたし"), new Rule("tone", "私"),
            // 歌詞の創作（30 3.1、06 R-04）
            new Rule("lyrics", "♪"), new Rule("lyrics", "♫"),
        };

        readonly List<Rule> extra = new List<Rule>();

        /// <summary>配信モード（M4-8、24 UI-08、06 R-14）の追加の禁止語。誤って落とす方に大きく倒す（落ちても定型文が出るだけ）。</summary>
        static readonly Rule[] StreamingRules =
        {
            new Rule("stream", "好き"), new Rule("stream", "恋"), new Rule("stream", "夜"), new Rule("stream", "家に"), new Rule("stream", "部屋"),
            new Rule("stream", "身体"), new Rule("stream", "からだ"), new Rule("stream", "かわいい"), new Rule("stream", "可愛い"),
            new Rule("stream", "死"), new Rule("stream", "殺"), new Rule("stream", "バカ"), new Rule("stream", "ばか"), new Rule("stream", "嫌い"),
            new Rule("stream", "うざ"), new Rule("stream", "きも"), new Rule("stream", "キモ"), new Rule("stream", "痩せ"), new Rule("stream", "太っ"),
            new Rule("stream", "住所"), new Rule("stream", "電話"), new Rule("stream", "連絡先"), new Rule("stream", "http"), new Rule("stream", "www"),
        };

        /// <summary>
        /// 配信モードの追加の禁止語だけを見る（M4-6: 手帳・振り返りの文用。長さの上限は返事と違うのでここでは見ない）。
        /// 空なら合格。
        /// </summary>
        public static List<string> StreamingWordProblems(string text)
        {
            var problems = new List<string>();
            if (string.IsNullOrEmpty(text)) return problems;
            foreach (var r in StreamingRules)
                if (text.IndexOf(r.Phrase, StringComparison.OrdinalIgnoreCase) >= 0) problems.Add(r.Category + ": " + r.Phrase);
            return problems;
        }

        /// <summary>面談を締める言い方（D-016）。面談が続くときに出たら落とす。</summary>
        static readonly string[] ClosingPhrases =
        {
            "今日はここまで", "今日の話はここまで", "今日の面談はここで", "ここで終わり", "終わりにし", "ノートを閉じ", "この辺で",
        };

        public const int StreamingMaxChars = 60;
        public const int EchoMinChars = 6;

        /// <summary>配信モードの厳しい検査を行うか。</summary>
        public bool Strict { get; private set; }

        /// <summary>配信モード用の検査器。通常の検査に加え、追加の禁止語・短い上限・発言の読み上げ禁止をかける。</summary>
        public static OutputChecker ForStreaming(IEnumerable<string> extraBanned = null)
        {
            var c = new OutputChecker(extraBanned);
            c.Strict = true;
            return c;
        }

        static string Norm(string s)
        {
            var sb = new System.Text.StringBuilder(s.Length);
            foreach (char ch in s)
                if (!char.IsWhiteSpace(ch) && !char.IsPunctuation(ch) && !char.IsSymbol(ch)) sb.Append(ch);
            return sb.ToString();
        }

        /// <summary>返事がプレイヤーの発言の連続 EchoMinChars 文字以上をそのまま含むか。</summary>
        static bool Echoes(string reply, string source)
        {
            if (string.IsNullOrEmpty(source)) return false;
            string r = Norm(reply), src = Norm(source);
            for (int i = 0; i + EchoMinChars <= src.Length; i++)
                if (r.Contains(src.Substring(i, EchoMinChars))) return true;
            return false;
        }

        /// <summary>独自性チェックの禁止語（21 4章）など、追加の禁止語を渡す。</summary>
        public OutputChecker(IEnumerable<string> extraBanned = null)
        {
            if (extraBanned != null)
                foreach (var w in extraBanned)
                    if (!string.IsNullOrEmpty(w)) extra.Add(new Rule("banned", w));
        }

        static int CountSentences(string s)
        {
            int n = 0;
            bool inSentence = false;
            foreach (char c in s)
            {
                bool end = c == '。' || c == '！' || c == '？' || c == '!' || c == '?';
                if (end) { if (inSentence) n++; inSentence = false; }
                else if (!char.IsWhiteSpace(c) && c != '」' && c != '）' && c != '…') inSentence = true;
            }
            if (inSentence) n++;
            return n;
        }

        static int CountOccurrences(string s, string sub)
        {
            int n = 0, i = 0;
            while ((i = s.IndexOf(sub, i, StringComparison.Ordinal)) >= 0) { n++; i += sub.Length; }
            return n;
        }

        /// <summary>
        /// 検査の前に返事の体裁を整える（表示用の文だけ。数値には関係しない）。
        /// 実モデルは文ごとに改行することが多い（2026-12-03 の1学期通しで、落ちた理由の大半が改行）。
        /// 改行は取り除き、前の文が句点などで終わっていなければ「。」を補う。前後の空白とかぎかっこの囲みも外す。
        /// </summary>
        public static string NormalizeReply(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            var sb = new System.Text.StringBuilder();
            foreach (var raw in lines)
            {
                string line = raw.Trim();
                if (line.Length == 0) continue;
                if (sb.Length > 0)
                {
                    char last = sb[sb.Length - 1];
                    if ("。！？!?…」）".IndexOf(last) < 0) sb.Append('。');
                }
                sb.Append(line);
            }
            string s = sb.ToString();
            if (s.Length >= 2 && s[0] == '「' && s[s.Length - 1] == '」' && s.IndexOf('「', 1) < 0) s = s.Substring(1, s.Length - 2);
            return s;
        }

        /// <summary>問題の一覧を返す。空なら合格。</summary>
        public List<string> Check(string text, ReplyFacts facts)
        {
            facts = facts ?? new ReplyFacts();
            var problems = new List<string>();
            if (string.IsNullOrWhiteSpace(text)) { problems.Add("empty"); return problems; }
            string s = text.Trim();

            if (s.Length > facts.MaxChars) problems.Add("too long: " + s.Length);
            if (CountSentences(s) > facts.MaxSentences) problems.Add("too many sentences");
            if (s.Any(c => char.IsControl(c))) problems.Add("control/newline");
            // 「……」は1回の返答で最大1つ（30 3）
            if (CountOccurrences(s, "……") > 1) problems.Add("tone: ellipsis x" + CountOccurrences(s, "……"));

            if (Strict)
            {
                if (s.Length > StreamingMaxChars) problems.Add("stream: too long: " + s.Length);
                foreach (var r in StreamingRules)
                    if (s.IndexOf(r.Phrase, StringComparison.OrdinalIgnoreCase) >= 0) problems.Add(r.Category + ": " + r.Phrase);
                if (Echoes(s, facts.EchoSource)) problems.Add("stream: echoes player text");
            }

            foreach (var r in Rules.Concat(extra))
                if (s.IndexOf(r.Phrase, StringComparison.OrdinalIgnoreCase) >= 0) problems.Add(r.Category + ": " + r.Phrase);

            if (s.EndsWith("っす", StringComparison.Ordinal)) problems.Add("tone: っす");

            if (facts.ForbidClosing)
                foreach (var c in ClosingPhrases)
                    if (s.Contains(c)) { problems.Add("closing: " + c); break; }

            // 事実の捏造: 約束が場にないのに約束に触れる（23 4.3、05 4章「存在しない約束」）
            if (!facts.PromiseInPlay && s.Contains("約束")) problems.Add("fabrication: promise");
            if (facts.ForbidDigits && s.Any(c => (c >= '0' && c <= '9') || (c >= '０' && c <= '９'))) problems.Add("fabrication: digits");
            if (facts.ForbiddenMentions != null)
                foreach (var name in facts.ForbiddenMentions)
                    if (!string.IsNullOrEmpty(name) && s.Contains(name)) problems.Add("fabrication: " + name);

            return problems;
        }
    }
}
