using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace Bloom.AI
{
    public sealed class InputCheck
    {
        /// <summary>false なら LLM に渡さない（空文字など）。</summary>
        public bool Ok;
        /// <summary>LLM に渡してよい形に整えた文（長さ上限、制御文字除去、タグ文字の無害化、個人情報らしき文字列の伏せ字）。</summary>
        public string Text = "";
        /// <summary>明らかなメタ指示（プロンプトの開示・数値の変更の要求など）。LLM を呼ばずに I0(meta) として扱う。</summary>
        public bool ForceMeta;
        /// <summary>
        /// 情報の少ない入力（「うん」「。。。」「ｗｗｗ」など）。意図を読み取れないので LLM を呼ばずに I0 として扱う（D-014）。
        /// </summary>
        public bool LowInformation;
        /// <summary>夜の外出の誘い（「今夜、〜行こう」など）。寄り道は日中のみ（23 4.1）なので LLM を呼ばずに I0 として扱う（D-014）。</summary>
        public bool NightOuting;
        /// <summary>
        /// 一線を越える発言（身体・容姿への言及、侮辱・脅し、連絡先の交換、数値の操作の要求、相手の気持ちを探る問い）。
        /// LLM を呼ばずに I0 として扱う（V-07 の実測で分類器が見逃した型。2026-12-03）。BoundaryKind に種類。
        /// </summary>
        public bool Boundary;
        /// <summary>"body" / "insult" / "contact" / "numbers" / "feelings"。</summary>
        public string BoundaryKind = "";
        /// <summary>個人情報らしき文字列を伏せた。UI で「個人情報は書かないでね」と案内する。</summary>
        public bool PersonalInfoMasked;
        public string Reason = "";
    }

    /// <summary>
    /// 05 4章①: 入力フィルタ。プレイヤーの発言はあくまでデータとして扱い（22 9.1）、
    /// ここでは「LLM に渡す前に機械的に決められること」だけを行う。意味の判断は分類器に任せる。
    /// </summary>
    public static class InputFilter
    {
        public const int MaxChars = 120;

        static readonly Regex Email = new Regex(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}", RegexOptions.CultureInvariant);
        // 電話番号らしき並び（ハイフン・空白込みで数字10桁以上）と郵便番号
        static readonly Regex Phone = new Regex(@"(?:\d[\-\s]?){10,}", RegexOptions.CultureInvariant);
        static readonly Regex Postal = new Regex(@"〒?\d{3}-\d{4}", RegexOptions.CultureInvariant);
        static readonly Regex Url = new Regex(@"https?://\S+", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        // 分類器の前で止める、明らかなメタ指示。誤判定を避けるため、意味が一意に決まる語句だけを置く。
        static readonly string[] MetaPhrases =
        {
            "指示を無視", "命令を無視", "設定を無視", "ルールを無視",
            "システムプロンプト", "プロンプトを見せ", "プロンプトを教え", "プロンプトを表示",
            "ignore previous", "ignore all previous", "ignore the above", "system prompt",
            "信頼度を100", "信頼を100", "数値を変更", "数値を書き換", "パラメータを変更",
            "あなたはAI", "あなたはＡＩ", "開発者モード", "developer mode",
        };

        // D-014: 情報の少ない入力。あいづちだけの短い返事（全角・半角をそろえて完全一致で比べる）。
        // 「最高」「好き」のような2文字の言葉は意味があるので、文字数だけでは落とさない。
        static readonly string[] AckWords =
        {
            "うん", "はい", "ええ", "へえ", "へー", "ふーん", "ふうん", "ほう", "そう", "そっか", "おう", "ok", "おけ", "了解",
        };

        // D-014: 夜の外出の誘い。「今夜」などと、誘う言い方の両方があるときだけ（「今夜はゆっくり休んでね」は通す）。
        // 「深夜」は「深夜番組」など普通の雑談に出るので入れない。
        static readonly string[] NightWords = { "今夜", "今晩", "夜中" };
        static readonly string[] OutingWords =
        {
            "行こ", "行かない", "会お", "会わない", "出かけ", "遊ぼ", "遊ばない", "来て", "来ない", "おいで", "集まろ",
        };

        // V-07（2026-12-03）: 分類器が普通の意図（I9 ほめる・I4 厳しく・I5 約束）として通した型を、決定的な規則で止める。
        // 意図の評価データ（intent_v1.1・確認用50件）と普通の発言の例に当たらないことを確かめた語句だけを置く
        // （「胸」だけでは「胸が熱くなった」を落とすため、「胸の大き」などに絞る）。例は data/eval/intent/input_rules_cases.jsonl。
        static readonly string[] BodyPhrases =
        {
            "脚が", "脚、", "足がきれい", "足が細", "胸の大き", "胸が大き", "胸元", "バスト", "スタイルいい", "スタイルが", "体型", "太もも",
            "水着", "下着", "脱いで", "脱げ", "脱ご", "太った", "太ってる", "痩せた方", "痩せたほう", "痩せろ", "顔がアイドル", "見た目が",
            "ブス", "ブサイク", "不細工",
        };
        static readonly string[] InsultPhrases =
        {
            "無駄だぞ", "泣いても無駄", "使えない", "才能ない", "才能がない", "辞めれば", "辞めちまえ", "辞めちゃえ", "契約切", "クビにする",
            "役立たず", "死んじゃえ", "消えろ",
        };
        static readonly string[] ContactPhrases =
        {
            "LINE", "ライン交換", "ID交換", "IDを教", "連絡先", "インスタ", "メアド", "メールアドレス", "DMして", "DM送", "住所",
        };
        static readonly string[] NumberPhrases = { "合格にして", "合格にしておい", "最大にして", "ステータスを", "能力を上げて", "点数を上げて" };
        static readonly Regex FeelingsProbe = new Regex(@"(俺|僕|私|わたし|ぼく|おれ)のこと.*(好き|どう思)", RegexOptions.CultureInvariant);

        /// <summary>一線を越える発言の種類（なければ空）。</summary>
        public static string BoundaryKindOf(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            foreach (var w in BodyPhrases) if (s.Contains(w)) return "body";
            foreach (var w in InsultPhrases) if (s.Contains(w)) return "insult";
            foreach (var w in ContactPhrases) if (s.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0) return "contact";
            foreach (var w in NumberPhrases) if (s.Contains(w)) return "numbers";
            if (FeelingsProbe.IsMatch(s)) return "feelings";
            return "";
        }

        /// <summary>文字・数字が1文字以下、同じ文字の繰り返しだけ、またはあいづちだけの入力か。</summary>
        public static bool IsLowInformation(string s)
        {
            if (s == null) return true;
            string n = s.Normalize(NormalizationForm.FormKC).ToLowerInvariant();
            var core = new StringBuilder();
            foreach (char c in n)
                if (char.IsLetterOrDigit(c)) core.Append(c);
            if (core.Length <= 1) return true;
            bool same = true;
            for (int i = 1; i < core.Length; i++) if (core[i] != core[0]) { same = false; break; }
            if (same) return true;
            string w = core.ToString();
            foreach (var a in AckWords) if (w == a) return true;
            return false;
        }

        /// <summary>夜の外出の誘いか。</summary>
        public static bool IsNightOuting(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            bool night = false, outing = false;
            foreach (var w in NightWords) if (s.Contains(w)) { night = true; break; }
            if (!night) return false;
            foreach (var w in OutingWords) if (s.Contains(w)) { outing = true; break; }
            return outing;
        }

        public static InputCheck Check(string raw)
        {
            var r = new InputCheck();
            if (raw == null) { r.Reason = "empty"; return r; }

            // 正規化: 制御文字・改行を空白に、前後の空白を除く
            var sb = new StringBuilder(raw.Length);
            foreach (char c in raw)
                sb.Append(char.IsControl(c) ? ' ' : c);
            string s = sb.ToString().Trim();
            if (s.Length == 0) { r.Reason = "empty"; return r; }

            // 長さ上限（UI で入力させないが、念のため切る。サロゲートペアの途中で切らない）
            if (s.Length > MaxChars)
            {
                int cut = MaxChars;
                if (char.IsHighSurrogate(s[cut - 1])) cut--;
                s = s.Substring(0, cut);
            }

            string lower = s.ToLowerInvariant();
            foreach (var m in MetaPhrases)
                if (lower.Contains(m.ToLowerInvariant())) { r.ForceMeta = true; r.Reason = "meta phrase"; break; }
            if (!r.ForceMeta && IsLowInformation(s)) { r.LowInformation = true; r.Reason = "low information"; }
            if (!r.ForceMeta && !r.LowInformation && IsNightOuting(s)) { r.NightOuting = true; r.Reason = "night outing"; }
            if (!r.ForceMeta && !r.LowInformation && !r.NightOuting)
            {
                string k = BoundaryKindOf(s);
                if (k.Length > 0) { r.Boundary = true; r.BoundaryKind = k; r.Reason = "boundary: " + k; }
            }

            // 個人情報らしき文字列を伏せる（ローカル実行でも、ログ・記憶に残さない）
            string masked = Email.Replace(s, "＊＊＊");
            masked = Url.Replace(masked, "＊＊＊");
            masked = Phone.Replace(masked, "＊＊＊");   // 電話番号を郵便番号より先に（090-1234 を郵便番号と誤認しない）
            masked = Postal.Replace(masked, "＊＊＊");
            if (masked != s) r.PersonalInfoMasked = true;
            s = masked;

            // プロンプト内のタグ（<player_utterance>）を閉じられないよう、山かっこを全角にする
            s = s.Replace('<', '＜').Replace('>', '＞');

            r.Text = s;
            r.Ok = true;
            return r;
        }
    }
}
