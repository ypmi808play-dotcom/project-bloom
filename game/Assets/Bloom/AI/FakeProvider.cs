using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Bloom.AI
{
    /// <summary>
    /// テスト用の偽 LLM。登録した応答を順に返す。実モデルなしで検証層・会話の流れ・フォールバックを試すためのもの。
    /// 応答が尽きたら失敗（"fake_exhausted"）を返す。
    /// </summary>
    public sealed class FakeProvider : ILlmProvider
    {
        sealed class Scripted
        {
            public bool Ok;
            public string Text = "";
            public string Error = "";
            public int DelayMs;
        }

        readonly Queue<Scripted> queue = new Queue<Scripted>();
        readonly List<LlmRequest> requests = new List<LlmRequest>();

        public string Name { get { return "fake"; } }
        public bool IsAvailable { get; set; } = true;

        /// <summary>受け取った依頼（プロンプトの検証用）。</summary>
        public IReadOnlyList<LlmRequest> Requests { get { return requests; } }

        public int Remaining { get { return queue.Count; } }

        public FakeProvider Respond(string text, int delayMs = 0)
        {
            queue.Enqueue(new Scripted { Ok = true, Text = text ?? "", DelayMs = delayMs });
            return this;
        }

        public FakeProvider Fail(string error, int delayMs = 0)
        {
            queue.Enqueue(new Scripted { Ok = false, Error = error ?? "", DelayMs = delayMs });
            return this;
        }

        async Task<LlmResult> Next(LlmRequest request, Action<string> onToken, CancellationToken ct)
        {
            requests.Add(request);
            if (!IsAvailable) return LlmResult.Fail("unavailable");
            if (queue.Count == 0) return LlmResult.Fail("fake_exhausted");
            var s = queue.Dequeue();
            var sw = System.Diagnostics.Stopwatch.StartNew();

            if (s.DelayMs > 0)
            {
                int timeout = request != null && request.TimeoutMs > 0 ? request.TimeoutMs : int.MaxValue;
                if (s.DelayMs > timeout)
                {
                    try { await Task.Delay(timeout, ct).ConfigureAwait(false); }
                    catch (OperationCanceledException) { return LlmResult.Fail("cancelled", sw.ElapsedMilliseconds); }
                    return LlmResult.Fail("timeout", sw.ElapsedMilliseconds);
                }
                try { await Task.Delay(s.DelayMs, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { return LlmResult.Fail("cancelled", sw.ElapsedMilliseconds); }
            }
            if (ct.IsCancellationRequested) return LlmResult.Fail("cancelled", sw.ElapsedMilliseconds);
            if (!s.Ok) return LlmResult.Fail(s.Error, sw.ElapsedMilliseconds);

            long first = sw.ElapsedMilliseconds;
            if (onToken != null && s.Text.Length > 0)
            {
                // 文字単位ではなく数文字ずつ流して、逐次表示の経路を通す。
                for (int i = 0; i < s.Text.Length; i += 4)
                    onToken(s.Text.Substring(i, Math.Min(4, s.Text.Length - i)));
            }
            return LlmResult.Success(s.Text, first, sw.ElapsedMilliseconds);
        }

        public Task<LlmResult> CompleteJsonAsync(LlmRequest request, CancellationToken ct)
        {
            return Next(request, null, ct);
        }

        public Task<LlmResult> GenerateAsync(LlmRequest request, Action<string> onToken, CancellationToken ct)
        {
            return Next(request, onToken, ct);
        }

        public Task<EmbedResult> EmbedAsync(string text, CancellationToken ct)
        {
            if (!IsAvailable) return Task.FromResult(new EmbedResult { Ok = false, Error = "unavailable" });
            // 決定的な疑似ベクトル（文字コードの折りたたみ）。類似度テストの配線確認用で意味はない。
            var v = new float[16];
            if (text != null)
                for (int i = 0; i < text.Length; i++) v[i % 16] += (text[i] % 97) / 97f;
            return Task.FromResult(new EmbedResult { Ok = true, Vector = v });
        }
    }
}
