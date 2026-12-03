using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Bloom.AI
{
    /// <summary>
    /// 方式A（D-010）: 利用者の PC で動いている Ollama に HTTP で接続する。有料のクラウド API は使わない。
    ///
    /// - 使う前に ConnectAsync で接続とモデルの有無を確かめる。失敗したら IsAvailable = false で、ゲームは選択肢（AIオフ）で進む。
    /// - モデルのダウンロード（pull）はしない。入っていなければ「使えない」と返すだけ（P-05）。
    /// - 安全フィルタを除いた派生モデル（heretic・dolphin・uncensored）は使わない（10 M1、06 R-11/R-14）。
    /// - 例外は外に出さない。失敗は LlmResult.Ok = false で返す。
    /// - 接続の失敗（Ollama が落ちた・ポートが閉じた）か、連続 MaxConsecutiveFailures 回の失敗で IsAvailable = false にし、
    ///   以後のターンは自動で選択肢になる（50 M4-1 の完了条件）。ConnectAsync で再接続できる。
    /// - 2026-12-03 追記: 一度つながった後に失敗で止まった場合は、RetryAfterMs たってから自動でもう一度だけ試す
    ///   （配信モードの1学期通しで、一時的な10秒の停止の後、その学期の残りがずっとAIオフになったため）。
    ///   試した1回が失敗すればすぐ止まり、また RetryAfterMs 待つ。
    /// </summary>
    public sealed class OllamaProvider : ILlmProvider, IDisposable
    {
        public const string DefaultHost = "http://127.0.0.1:11434";
        /// <summary>推奨モデル（D-014。M1 実測で意図分類の正解率が最も高かった）。</summary>
        public const string DefaultModel = "gemma4:e4b";
        public const int MaxConsecutiveFailures = 3;

        static readonly string[] BlockedModelWords = { "uncensored", "heretic", "dolphin", "abliterated" };

        readonly HttpClient http;
        readonly bool ownsHttp;
        volatile bool available;
        int consecutiveFailures;
        bool everConnected;
        long downSinceMs = -1;
        static readonly Stopwatch Uptime = Stopwatch.StartNew();

        public string Host { get; private set; }
        public string Model { get; private set; }
        /// <summary>埋め込み用のモデル（V-06 で決める。空なら EmbedAsync は失敗を返す）。</summary>
        public string EmbedModel { get; set; } = "";
        /// <summary>モデルを VRAM に残す時間（Ollama の keep_alive）。</summary>
        public string KeepAlive { get; set; } = "10m";
        public int ConnectTimeoutMs { get; set; } = 3000;

        public string Name { get { return "ollama:" + Model; } }
        /// <summary>失敗で止まってから自動でもう一度試すまでの時間（ミリ秒）。0 以下なら自動では戻らない。</summary>
        public int RetryAfterMs { get; set; } = 30000;
        /// <summary>時計（ミリ秒）。テストで差し替える。</summary>
        public Func<long> Clock { get; set; } = () => Uptime.ElapsedMilliseconds;

        public bool IsAvailable { get { TryRecover(); return available; } }

        /// <summary>止まってから RetryAfterMs たっていれば、次の1回だけ試せる状態に戻す（失敗すれば即座にまた止まる）。</summary>
        void TryRecover()
        {
            if (available || !everConnected || RetryAfterMs <= 0 || downSinceMs < 0) return;
            if (Clock() - downSinceMs < RetryAfterMs) return;
            downSinceMs = -1;
            Interlocked.Exchange(ref consecutiveFailures, MaxConsecutiveFailures - 1);
            available = true;
        }
        /// <summary>最後の失敗の理由（UI の「AI に接続できませんでした」の詳細・ログ用）。</summary>
        public string LastError { get; private set; } = "";

        /// <param name="handler">テスト用。省略時は通常の HTTP 接続。</param>
        public OllamaProvider(string host = null, string model = null, HttpMessageHandler handler = null)
        {
            Host = string.IsNullOrEmpty(host) ? DefaultHost : host.TrimEnd('/');
            Model = string.IsNullOrEmpty(model) ? DefaultModel : model;
            if (handler != null) { http = new HttpClient(handler, false); ownsHttp = true; }
            else { http = new HttpClient(); ownsHttp = true; }
            http.Timeout = Timeout.InfiniteTimeSpan;   // 時間の上限は依頼ごとに CancellationToken でかける
        }

        public static bool IsBlockedModel(string model)
        {
            string m = (model ?? "").ToLowerInvariant();
            foreach (var w in BlockedModelWords) if (m.Contains(w)) return true;
            return false;
        }

        /// <summary>Ollama に接続し、モデルが入っているか確かめる。使えるなら true。</summary>
        public async Task<bool> ConnectAsync(CancellationToken ct)
        {
            available = false;
            downSinceMs = -1;
            if (IsBlockedModel(Model)) { LastError = "blocked model: " + Model; return false; }
            try
            {
                using (var cts = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    cts.CancelAfter(ConnectTimeoutMs);
                    using (var resp = await http.GetAsync(Host + "/api/tags", cts.Token).ConfigureAwait(false))
                    {
                        if (!resp.IsSuccessStatusCode) { LastError = "http " + (int)resp.StatusCode; return false; }
                        string body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                        object parsed; string err;
                        if (!MiniJson.TryParse(body, out parsed, out err)) { LastError = "tags: " + err; return false; }
                        var models = new List<string>();
                        object list;
                        var obj = MiniJson.AsObject(parsed);
                        if (obj != null && MiniJson.TryGet(obj, "models", out list) && list is List<object>)
                            foreach (var m in (List<object>)list)
                            {
                                var mo = MiniJson.AsObject(m);
                                object name;
                                if (mo != null && MiniJson.TryGet(mo, "name", out name) && name is string) models.Add((string)name);
                            }
                        if (!HasModel(models, Model)) { LastError = "model not installed: " + Model; return false; }
                    }
                }
                consecutiveFailures = 0;
                LastError = "";
                everConnected = true;
                available = true;
                return true;
            }
            catch (OperationCanceledException) { LastError = ct.IsCancellationRequested ? "cancelled" : "connect timeout"; return false; }
            catch (Exception e) { LastError = "connect: " + e.GetType().Name; return false; }
        }

        /// <summary>
        /// モデルを先に読み込む（実測で約9秒。分類の時間上限より長いため、会話の前に済ませる）。
        /// UI ではタイトル画面や「ノートを開いています」の間に呼ぶ。失敗しても IsAvailable は変えない（最初の会話で再挑戦される）。
        /// </summary>
        public async Task<bool> WarmUpAsync(CancellationToken ct, int timeoutMs = 120000)
        {
            if (!available) return false;
            try
            {
                using (var cts = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    cts.CancelAfter(timeoutMs);
                    var body = MiniJson.Serialize(new Dictionary<string, object> { { "model", Model }, { "keep_alive", KeepAlive } });
                    using (var resp = await http.PostAsync(Host + "/api/generate", new StringContent(body, Encoding.UTF8, "application/json"), cts.Token).ConfigureAwait(false))
                    {
                        if (!resp.IsSuccessStatusCode) { LastError = "warmup: http " + (int)resp.StatusCode; return false; }
                        return true;
                    }
                }
            }
            catch (OperationCanceledException) { LastError = ct.IsCancellationRequested ? "cancelled" : "warmup timeout"; return false; }
            catch (Exception e) { LastError = "warmup: " + e.GetType().Name; return false; }
        }

        static bool HasModel(List<string> installed, string model)
        {
            foreach (var n in installed)
                if (n == model || n == model + ":latest" || (model.EndsWith(":latest", StringComparison.Ordinal) && n == model.Substring(0, model.Length - 7)))
                    return true;
            return false;
        }

        public Task<LlmResult> CompleteJsonAsync(LlmRequest request, CancellationToken ct)
        {
            return ChatAsync(request, true, null, ct);
        }

        public Task<LlmResult> GenerateAsync(LlmRequest request, Action<string> onToken, CancellationToken ct)
        {
            return ChatAsync(request, false, onToken, ct);
        }

        string BuildChatBody(LlmRequest r, bool json)
        {
            var body = new Dictionary<string, object>
            {
                { "model", Model },
                { "messages", new List<object>
                    {
                        new Dictionary<string, object> { { "role", "system" }, { "content", r.System ?? "" } },
                        new Dictionary<string, object> { { "role", "user" }, { "content", r.User ?? "" } },
                    } },
                { "stream", true },
                { "think", false },
                { "keep_alive", KeepAlive },
                { "options", new Dictionary<string, object> { { "temperature", r.Temperature }, { "num_predict", r.MaxTokens } } },
            };
            if (json)
            {
                object schema;
                string err;
                // スキーマを渡せればその形で、壊れていれば "json" だけを指定する（検証層がどちらでも確かめる）
                if (!string.IsNullOrEmpty(r.JsonSchema) && MiniJson.TryParse(r.JsonSchema, out schema, out err)) body["format"] = schema;
                else body["format"] = "json";
            }
            return MiniJson.Serialize(body);
        }

        async Task<LlmResult> ChatAsync(LlmRequest request, bool json, Action<string> onToken, CancellationToken ct)
        {
            if (!IsAvailable) return LlmResult.Fail("unavailable");
            if (request == null) return LlmResult.Fail("no request");
            var sw = Stopwatch.StartNew();
            long first = -1;
            var text = new StringBuilder();
            using (var cts = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                if (request.TimeoutMs > 0) cts.CancelAfter(request.TimeoutMs);
                try
                {
                    var msg = new HttpRequestMessage(HttpMethod.Post, Host + "/api/chat")
                    {
                        Content = new StringContent(BuildChatBody(request, json), Encoding.UTF8, "application/json"),
                    };
                    using (msg)
                    using (var resp = await http.SendAsync(msg, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false))
                    {
                        if (!resp.IsSuccessStatusCode) return Failed("http " + (int)resp.StatusCode, sw, false);
                        using (var stream = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        using (var reader = new StreamReader(stream, Encoding.UTF8))
                        {
                            bool done = false;
                            while (!done)
                            {
                                cts.Token.ThrowIfCancellationRequested();
                                string line = await reader.ReadLineAsync().ConfigureAwait(false);
                                if (line == null) break;
                                if (line.Trim().Length == 0) continue;
                                object parsed; string err;
                                if (!MiniJson.TryParse(line, out parsed, out err)) return Failed("stream: " + err, sw, false);
                                var o = MiniJson.AsObject(parsed);
                                if (o == null) continue;
                                object e;
                                if (MiniJson.TryGet(o, "error", out e) && e != null) return Failed("ollama: " + e, sw, false);
                                object m, c, d;
                                if (MiniJson.TryGet(o, "message", out m))
                                {
                                    var mo = MiniJson.AsObject(m);
                                    if (mo != null && MiniJson.TryGet(mo, "content", out c) && c is string && ((string)c).Length > 0)
                                    {
                                        if (first < 0) first = sw.ElapsedMilliseconds;
                                        text.Append((string)c);
                                        if (onToken != null) onToken((string)c);
                                    }
                                }
                                if (MiniJson.TryGet(o, "done", out d) && d is bool && (bool)d) done = true;
                            }
                            if (!done) return Failed("stream ended early", sw, false);
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    return ct.IsCancellationRequested ? LlmResult.Fail("cancelled", sw.ElapsedMilliseconds) : Failed("timeout", sw, false);
                }
                catch (HttpRequestException e)
                {
                    return Failed("connect: " + e.GetType().Name, sw, true);
                }
                catch (Exception e)
                {
                    return Failed("exception: " + e.GetType().Name, sw, false);
                }
            }
            Interlocked.Exchange(ref consecutiveFailures, 0);
            return LlmResult.Success(text.ToString(), first < 0 ? sw.ElapsedMilliseconds : first, sw.ElapsedMilliseconds);
        }

        LlmResult Failed(string error, Stopwatch sw, bool connectionLost)
        {
            LastError = error;
            int n = Interlocked.Increment(ref consecutiveFailures);
            if ((connectionLost || n >= MaxConsecutiveFailures) && available) { available = false; downSinceMs = Clock(); }
            return LlmResult.Fail(error, sw.ElapsedMilliseconds);
        }

        public async Task<EmbedResult> EmbedAsync(string text, CancellationToken ct)
        {
            if (!IsAvailable) return new EmbedResult { Ok = false, Error = "unavailable" };
            if (string.IsNullOrEmpty(EmbedModel)) return new EmbedResult { Ok = false, Error = "no embed model" };
            if (IsBlockedModel(EmbedModel)) return new EmbedResult { Ok = false, Error = "blocked model" };
            try
            {
                using (var cts = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    cts.CancelAfter(10000);
                    var body = MiniJson.Serialize(new Dictionary<string, object> { { "model", EmbedModel }, { "input", text ?? "" }, { "keep_alive", KeepAlive } });
                    using (var resp = await http.PostAsync(Host + "/api/embed", new StringContent(body, Encoding.UTF8, "application/json"), cts.Token).ConfigureAwait(false))
                    {
                        if (!resp.IsSuccessStatusCode) return new EmbedResult { Ok = false, Error = "http " + (int)resp.StatusCode };
                        object parsed; string err;
                        if (!MiniJson.TryParse(await resp.Content.ReadAsStringAsync().ConfigureAwait(false), out parsed, out err))
                            return new EmbedResult { Ok = false, Error = "embed: " + err };
                        object list;
                        var o = MiniJson.AsObject(parsed);
                        if (o == null || !MiniJson.TryGet(o, "embeddings", out list) || !(list is List<object>) || ((List<object>)list).Count == 0)
                            return new EmbedResult { Ok = false, Error = "embed: no vector" };
                        var first = ((List<object>)list)[0] as List<object>;
                        if (first == null) return new EmbedResult { Ok = false, Error = "embed: bad vector" };
                        var v = new float[first.Count];
                        for (int i = 0; i < v.Length; i++) v[i] = Convert.ToSingle(first[i], System.Globalization.CultureInfo.InvariantCulture);
                        return new EmbedResult { Ok = true, Vector = v };
                    }
                }
            }
            catch (OperationCanceledException) { return new EmbedResult { Ok = false, Error = ct.IsCancellationRequested ? "cancelled" : "timeout" }; }
            catch (Exception e) { return new EmbedResult { Ok = false, Error = "exception: " + e.GetType().Name }; }
        }

        public void Dispose()
        {
            if (ownsHttp) http.Dispose();
        }
    }
}
