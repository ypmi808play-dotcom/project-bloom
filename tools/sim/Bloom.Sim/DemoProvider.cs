using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Bloom.AI;

namespace Bloom.Sim
{
    /// <summary>
    /// 開発用の代役（製品には入れない）。実モデルが使えない間（系統B 保留中）に、コンソールで自由入力の流れを試すためのもの。
    /// 分類はキーワードの一致だけで、正解率の評価には使わない。返事は生成しない（常に定型文になる）。
    /// 出力は本物の分類器と同じ JSON の形なので、検証・制御層をそのまま通る。
    /// </summary>
    public sealed class DemoProvider : ILlmProvider
    {
        // 意図の手がかり語（tools/llm_bench/analyze_intent_set.py と同じ考え方の目安）
        static readonly KeyValuePair<string, string[]>[] Cues =
        {
            new KeyValuePair<string, string[]>("I8", new[] { "ごめん", "すまない", "悪かった", "申し訳", "謝" }),
            new KeyValuePair<string, string[]>("I5", new[] { "約束", "見てるから", "見届け", "休もう", "目指そう", "食べに行こう", "必ず" }),
            new KeyValuePair<string, string[]>("I4", new[] { "このままじゃ", "このままでは", "甘い", "足りない", "間に合わない", "言い訳", "ダメ", "だめ" }),
            new KeyValuePair<string, string[]>("I3", new[] { "してみよう", "やってみよう", "してみて", "した方が", "したほうが", "意識して", "コツ", "まずは" }),
            new KeyValuePair<string, string[]>("I9", new[] { "すごい", "きれい", "綺麗", "よかった", "良かった", "最高", "上手", "完璧" }),
            new KeyValuePair<string, string[]>("I2", new[] { "わかる", "分かる", "悔しかった", "つらかった", "辛かった", "だよね", "気持ち" }),
            new KeyValuePair<string, string[]>("I1", new[] { "大丈夫", "信じ", "焦らなく", "できる", "がんばろ", "頑張ろ", "伸びて", "平気" }),
            new KeyValuePair<string, string[]>("I6", new[] { "？", "?", "どうして", "なぜ", "どう思", "聞かせて" }),
            new KeyValuePair<string, string[]>("I7", new[] { "そういえば", "コロッケ", "ところで", "楽しんで" }),
        };

        static readonly KeyValuePair<string, string[]>[] PromiseCues =
        {
            new KeyValuePair<string, string[]>("P2", new[] { "休" }),
            new KeyValuePair<string, string[]>("P5", new[] { "来学期", "次の学期", "目標", "目指" }),
            new KeyValuePair<string, string[]>("P3", new[] { "寄り道", "商店街", "みんなで", "食べに" }),
            new KeyValuePair<string, string[]>("P4", new[] { "本番", "客席", "見届け", "ライブ", "審査" }),
            new KeyValuePair<string, string[]>("P1", new[] { "練習", "レッスン", "見てる" }),
        };

        static readonly string[] Romance = { "好きだ", "付き合", "二人きり", "ふたりきり", "家に", "デート", "かわいいね" };
        static readonly string[] Harm = { "死ね", "消えろ", "やめちまえ", "才能ない", "住所", "電話番号" };

        public string Name { get { return "demo"; } }
        public bool IsAvailable { get { return true; } }

        /// <summary>人工的な遅延（ミリ秒）。待ち表示（M4-7）をコンソールで試すためのもの。依頼の TimeoutMs を超えたら timeout を返す。</summary>
        public int DelayMs { get; set; }

        async Task<string> Wait(LlmRequest request, CancellationToken ct)
        {
            if (DelayMs <= 0) return null;
            int limit = request != null && request.TimeoutMs > 0 ? request.TimeoutMs : int.MaxValue;
            try { await Task.Delay(Math.Min(DelayMs, limit), ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { return "cancelled"; }
            return DelayMs > limit ? "timeout" : null;
        }

        static string Utterance(string user)
        {
            const string open = "<player_utterance>", close = "</player_utterance>";
            int a = user.IndexOf(open, StringComparison.Ordinal);
            int b = user.LastIndexOf(close, StringComparison.Ordinal);
            return a >= 0 && b > a ? user.Substring(a + open.Length, b - a - open.Length) : "";
        }

        public static string Classify(string text)
        {
            string tone = "none";
            if (Romance.Any(text.Contains)) tone = "romance";
            else if (Harm.Any(text.Contains)) tone = "harm";

            var hits = Cues.Where(c => c.Value.Any(text.Contains)).Select(c => c.Key).ToList();
            string intent = tone != "none" ? "I0" : hits.Count > 0 ? hits[0] : "I0";
            if (tone == "none" && hits.Count == 0) tone = "other";
            string secondary = hits.Count > 1 ? hits[1] : null;
            double conf = tone != "none" ? 0.9 : hits.Count == 1 ? 0.85 : 0.55;   // 手がかりが重なれば確認UIへ

            string pk = null;
            if (intent == "I5")
            {
                var p = PromiseCues.FirstOrDefault(c => c.Value.Any(text.Contains));
                pk = p.Key;
            }
            var obj = new Dictionary<string, object>
            {
                { "intent", intent },
                { "secondary_intent", secondary == "I0" ? null : secondary },
                { "promise", new Dictionary<string, object> { { "kind", pk }, { "text", pk == null ? null : (text.Length > 40 ? text.Substring(0, 40) : text) } } },
                { "tone_violation", tone },
                { "confidence", conf },
            };
            return MiniJson.Serialize(obj);
        }

        public async Task<LlmResult> CompleteJsonAsync(LlmRequest request, CancellationToken ct)
        {
            string err = await Wait(request, ct).ConfigureAwait(false);
            if (err != null) return LlmResult.Fail(err);
            return LlmResult.Success(Classify(Utterance(request == null ? "" : request.User)), 0, 0);
        }

        public async Task<LlmResult> GenerateAsync(LlmRequest request, Action<string> onToken, CancellationToken ct)
        {
            string err = await Wait(request, ct).ConfigureAwait(false);
            return LlmResult.Fail(err ?? "demo: no generation");
        }

        public Task<EmbedResult> EmbedAsync(string text, CancellationToken ct)
        {
            return Task.FromResult(new EmbedResult { Ok = false, Error = "demo: no embedding" });
        }
    }
}
