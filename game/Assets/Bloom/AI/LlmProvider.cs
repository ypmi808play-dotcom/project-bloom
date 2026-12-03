using System;
using System.Threading;
using System.Threading.Tasks;

namespace Bloom.AI
{
    /// <summary>
    /// LLM への1回の依頼。
    /// AI の出力はゲーム状態を直接変えない。呼び出し側が検証層（M4-2）を通して、
    /// 意図ラベルなどの「ルール表への入力」に変換してから Bloom.Core に渡す。
    /// </summary>
    public sealed class LlmRequest
    {
        public string System = "";
        public string User = "";
        /// <summary>構造化出力のスキーマ（JSON文字列）。null なら自由文。</summary>
        public string JsonSchema;
        public double Temperature;
        public int MaxTokens = 256;
        public int TimeoutMs = 15000;
    }

    public sealed class LlmResult
    {
        public bool Ok;
        public string Text = "";
        public string Error = "";
        /// <summary>最初のトークンまでの時間（ms）。測れないときは -1。</summary>
        public long FirstTokenMs = -1;
        public long TotalMs;

        public static LlmResult Fail(string error, long totalMs = 0)
        {
            return new LlmResult { Ok = false, Error = error ?? "", TotalMs = totalMs };
        }

        public static LlmResult Success(string text, long firstTokenMs, long totalMs)
        {
            return new LlmResult { Ok = true, Text = text ?? "", FirstTokenMs = firstTokenMs, TotalMs = totalMs };
        }
    }

    public sealed class EmbedResult
    {
        public bool Ok;
        public float[] Vector = new float[0];
        public string Error = "";
    }

    /// <summary>
    /// LLM の差し替え口。実装: AiOffProvider（AIなし）、FakeProvider（テスト用）、OllamaProvider（方式A、D-010・D-014）。
    /// 例外は投げず、失敗は LlmResult.Ok=false で返す（呼び出し側は必ず選択肢UIへフォールバックできること）。
    /// </summary>
    public interface ILlmProvider
    {
        string Name { get; }
        bool IsAvailable { get; }

        /// <summary>構造化出力（JSON）を1回で返す。分類（意図判定）用。</summary>
        Task<LlmResult> CompleteJsonAsync(LlmRequest request, CancellationToken ct);

        /// <summary>自由文を逐次生成する。onToken は生成された断片ごとに呼ばれる（null 可）。</summary>
        Task<LlmResult> GenerateAsync(LlmRequest request, Action<string> onToken, CancellationToken ct);

        Task<EmbedResult> EmbedAsync(string text, CancellationToken ct);
    }

    /// <summary>
    /// AI オフ（方式D）。常に使えない状態を返し、ゲームは選択肢・定型文だけで最後まで遊べる。
    /// </summary>
    public sealed class AiOffProvider : ILlmProvider
    {
        public const string OffError = "ai_off";
        public string Name { get { return "off"; } }
        public bool IsAvailable { get { return false; } }

        public Task<LlmResult> CompleteJsonAsync(LlmRequest request, CancellationToken ct)
        {
            return Task.FromResult(LlmResult.Fail(OffError));
        }

        public Task<LlmResult> GenerateAsync(LlmRequest request, Action<string> onToken, CancellationToken ct)
        {
            return Task.FromResult(LlmResult.Fail(OffError));
        }

        public Task<EmbedResult> EmbedAsync(string text, CancellationToken ct)
        {
            return Task.FromResult(new EmbedResult { Ok = false, Error = OffError });
        }
    }
}
