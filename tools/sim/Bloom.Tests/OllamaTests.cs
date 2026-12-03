using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Bloom.AI;
using Bloom.Core;
using Bloom.Sim;

namespace Bloom.Tests
{
    // M4-1: OllamaProvider のテスト。本物の Ollama には接続せず、偽の HTTP 応答で確かめる。
    public static partial class Program
    {
        static void RunOllamaTests()
        {
            Run("ollama: 接続時にモデルの有無を確かめ、無い・禁止モデル・接続失敗なら使わない", OllamaConnect);
            Run("ollama: 逐次の応答をつなぎ、依頼にはスキーマ・think 無効・発言を入れる", OllamaChatStream);
            Run("ollama: エラー・途中切れ・時間切れは失敗で返し、続けば自動で AI オフ", OllamaFailures);
            Run("ollama: 接続が切れたら次のターンから選択肢になり、数値は変えない", OllamaDropToChoices);
            Run("reply: 実モデルの改行は検査の前に整える（句点を補い、かぎかっこを外す）", ReplyNormalize);
        }

        sealed class FakeHttp : HttpMessageHandler
        {
            public Func<HttpRequestMessage, string, CancellationToken, Task<HttpResponseMessage>> OnSend;
            public List<string> Bodies = new List<string>();
            public List<string> Paths = new List<string>();

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            {
                string body = request.Content == null ? "" : await request.Content.ReadAsStringAsync().ConfigureAwait(false);
                Bodies.Add(body);
                Paths.Add(request.RequestUri.AbsolutePath);
                return await OnSend(request, body, ct).ConfigureAwait(false);
            }
        }

        static HttpResponseMessage Ok(string body)
        {
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }

        const string TagsWithGemma = "{\"models\":[{\"name\":\"qwen3:8b\"},{\"name\":\"gemma4:e4b\"}]}";

        static string Ndjson(params string[] pieces)
        {
            var sb = new StringBuilder();
            foreach (var p in pieces)
                sb.Append(MiniJson.Serialize(new Dictionary<string, object> { { "message", new Dictionary<string, object> { { "role", "assistant" }, { "content", p } } }, { "done", false } })).Append('\n');
            sb.Append("{\"message\":{\"role\":\"assistant\",\"content\":\"\"},\"done\":true}\n");
            return sb.ToString();
        }

        static FakeHttp Server(Func<string, string, CancellationToken, Task<HttpResponseMessage>> chat, string tags = TagsWithGemma)
        {
            var h = new FakeHttp();
            h.OnSend = (req, body, ct) =>
            {
                if (req.RequestUri.AbsolutePath == "/api/tags") return Task.FromResult(Ok(tags));
                return chat(req.RequestUri.AbsolutePath, body, ct);
            };
            return h;
        }

        static void OllamaConnect()
        {
            var ok = new OllamaProvider(null, null, Server((p, b, ct) => Task.FromResult(Ok(Ndjson("x")))));
            True(!ok.IsAvailable, "not available before connect");
            True(W(ok.ConnectAsync(CancellationToken.None)), "connect ok");
            True(ok.IsAvailable, "available");
            Eq("gemma4:e4b", ok.Model, "default model is the recommended one (D-014)");
            True(W(ok.WarmUpAsync(CancellationToken.None)), "warm up");

            var missing = new OllamaProvider(null, "gemma3:27b", Server((p, b, ct) => Task.FromResult(Ok(""))));
            True(!W(missing.ConnectAsync(CancellationToken.None)), "missing model");
            True(missing.LastError.Contains("not installed"), "reason: " + missing.LastError);

            var blockedHttp = Server((p, b, ct) => Task.FromResult(Ok("")), "{\"models\":[{\"name\":\"dolphin3:latest\"}]}");
            var blocked = new OllamaProvider(null, "dolphin3", blockedHttp);
            True(!W(blocked.ConnectAsync(CancellationToken.None)), "blocked model refused");
            Eq(0, blockedHttp.Paths.Count, "no http call for blocked model");

            var down = new FakeHttp { OnSend = (r, b, ct) => { throw new HttpRequestException("refused"); } };
            var off = new OllamaProvider(null, null, down);
            True(!W(off.ConnectAsync(CancellationToken.None)), "connection refused");
            True(!off.IsAvailable, "unavailable");
            Eq(false, W(off.CompleteJsonAsync(new LlmRequest(), CancellationToken.None)).Ok, "calls fail without exception");
        }

        static void OllamaChatStream()
        {
            var http = Server((p, b, ct) => Task.FromResult(Ok(Ndjson("{\"intent\":", "\"I2\"}"))));
            var o = new OllamaProvider(null, null, http);
            W(o.ConnectAsync(CancellationToken.None));
            var req = new LlmRequest { System = "sys", User = "<player_utterance>悔しかったね</player_utterance>", JsonSchema = "{\"type\":\"object\"}", Temperature = 0, MaxTokens = 200 };
            var r = W(o.CompleteJsonAsync(req, CancellationToken.None));
            True(r.Ok, "ok: " + r.Error);
            Eq("{\"intent\":\"I2\"}", r.Text, "joined text");
            var body = MiniJson.AsObject(MiniJson.Parse(http.Bodies[http.Bodies.Count - 1]));
            Eq("gemma4:e4b", (string)body["model"], "model");
            Eq(false, (bool)body["think"], "think off");
            Eq(true, (bool)body["stream"], "stream");
            True(MiniJson.AsObject(body["format"]) != null, "schema passed as object");
            var msgs = (List<object>)body["messages"];
            True(((string)MiniJson.AsObject(msgs[1])["content"]).Contains("悔しかったね"), "user text");

            // 自由文（返事）は format なし、断片ごとに onToken
            var sb = new StringBuilder(); int chunks = 0;
            var g = W(o.GenerateAsync(new LlmRequest { User = "u" }, t => { sb.Append(t); chunks++; }, CancellationToken.None));
            True(g.Ok && chunks == 2 && sb.ToString() == g.Text, "tokens streamed");
            True(!MiniJson.AsObject(MiniJson.Parse(http.Bodies[http.Bodies.Count - 1])).ContainsKey("format"), "no format for free text");
        }

        static void OllamaFailures()
        {
            int mode = 0;
            var http = Server(async (p, b, ct) =>
            {
                if (mode == 0) return Ok("{\"error\":\"model failed\"}\n");
                if (mode == 1) return Ok("{\"message\":{\"content\":\"はい\"},\"done\":false}\n");   // done が来ない
                await Task.Delay(5000, ct).ConfigureAwait(false);   // 時間切れ
                return Ok(Ndjson("x"));
            });
            var o = new OllamaProvider(null, null, http);
            W(o.ConnectAsync(CancellationToken.None));
            var e1 = W(o.CompleteJsonAsync(new LlmRequest { TimeoutMs = 200 }, CancellationToken.None));
            True(!e1.Ok && e1.Error.Contains("model failed"), "error line: " + e1.Error);
            True(o.IsAvailable, "still available after one failure");
            mode = 1;
            var e2 = W(o.CompleteJsonAsync(new LlmRequest { TimeoutMs = 200 }, CancellationToken.None));
            True(!e2.Ok && e2.Error.Contains("early"), "early end: " + e2.Error);
            mode = 2;
            var e3 = W(o.CompleteJsonAsync(new LlmRequest { TimeoutMs = 200 }, CancellationToken.None));
            Eq("timeout", e3.Error, "timeout");
            True(!o.IsAvailable, "AI off after consecutive failures");

            // 呼び出し側の取り消しは失敗の回数に数えない
            var o2 = new OllamaProvider(null, null, http);
            W(o2.ConnectAsync(CancellationToken.None));
            for (int i = 0; i < 4; i++)
            {
                using (var cts = new CancellationTokenSource(50))
                    Eq("cancelled", W(o2.CompleteJsonAsync(new LlmRequest { TimeoutMs = 3000 }, cts.Token)).Error, "cancelled");
            }
            True(o2.IsAvailable, "cancels do not switch AI off");
        }

        static void ReplyNormalize()
        {
            Eq("……はい。書いておきます。", OutputChecker.NormalizeReply("……はい。\n\n書いておきます。\n"), "newline after period");
            Eq("そうですね。わたしも、そう思います", OutputChecker.NormalizeReply("そうですね\r\nわたしも、そう思います"), "period added");
            Eq("……ほんとですか", OutputChecker.NormalizeReply("  「……ほんとですか」 "), "quotes stripped");
            Eq("", OutputChecker.NormalizeReply(null), "null");
            // 整えたあとも検査は効く（3文を超えれば落ちる）
            True(new OutputChecker().Check(OutputChecker.NormalizeReply("はい。\nそうです。\nわかりました。\nまた明日。"), new ReplyFacts()).Count > 0, "still too many sentences");
        }

        static void OllamaDropToChoices()
        {
            bool up = true;
            var http = new FakeHttp();
            http.OnSend = (req, body, ct) =>
            {
                if (!up) throw new HttpRequestException("connection refused");
                if (req.RequestUri.AbsolutePath == "/api/tags") return Task.FromResult(Ok(TagsWithGemma));
                return Task.FromResult(Ok(Ndjson(J("I2", 0.9))));
            };
            var o = new OllamaProvider(null, null, http);
            W(o.ConnectAsync(CancellationToken.None));
            var g = ToFirstWeekend(401);
            var drv = new ConversationDriver(g, NewPipeline(o), null, "");
            up = false;   // Ollama が落ちた
            string before = SaveIo.ToJson(g.S);
            var t1 = W(drv.SubmitWeekendTextAsync("悔しかったね", CancellationToken.None));
            Eq(TurnKind.UseChoices, t1.Kind, "falls back to choices");
            Eq(before, SaveIo.ToJson(g.S), "nothing applied");
            True(!drv.AiAvailable, "AI switched off");
            // 以後は AI を呼ばない
            int calls = http.Paths.Count;
            Eq(TurnKind.UseChoices, W(drv.SubmitWeekendTextAsync("悔しかったね", CancellationToken.None)).Kind, "still choices");
            Eq(calls, http.Paths.Count, "no more http calls");
            // 再接続できる
            up = true;
            True(W(o.ConnectAsync(CancellationToken.None)), "reconnect");
            Eq(TurnKind.Applied, W(drv.SubmitWeekendTextAsync("悔しかったね", CancellationToken.None)).Kind, "AI back");
        }
    }
}
