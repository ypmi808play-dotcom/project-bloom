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
