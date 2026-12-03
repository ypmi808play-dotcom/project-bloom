using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Bloom.AI;
using Bloom.Core;

namespace Bloom.Tests
{
    // M4 の AI 層のテスト（実モデルは使わない。FakeProvider / AiOffProvider だけ）。
    public static partial class Program
    {
        static void RunAiTests()
        {
            Run("ai: MiniJson の読み書き（往復・日本語・エスケープ）", MiniJsonRoundTrip);
            Run("ai: MiniJson は壊れた入力を例外ではなく失敗で返す", MiniJsonRejectsBadInput);
            Run("ai: AIオフは常に失敗を返す（選択肢へフォールバック）", AiOffAlwaysFails);
            Run("ai: Fake は登録順に応答し、尽きたら失敗、遅延はタイムアウト", FakeProviderBehavior);
            Run("ai: 依存の向きは AI→Core のみ", DependencyDirection);
            RunAiPipelineTests();
            RunMemoryTests();
            RunDriverTests();
            RunLogStreamTests();
            RunWaitTests();
            RunInputRuleTests();
            RunOllamaTests();
            RunNotebookTests();
        }

        static void MiniJsonRoundTrip()
        {
            var src = new Dictionary<string, object>
            {
                { "intent", "I2" },
                { "confidence", 0.85 },
                { "tone_violation", false },
                { "promise", new Dictionary<string, object> { { "kind", "P1" }, { "text", "次の本番、\"必ず\"見に行く\n" } } },
                { "secondary_intent", null },
                { "list", new List<object> { 1, 2.5, "三" } },
            };
            string json = MiniJson.Serialize(src);
            var back = MiniJson.AsObject(MiniJson.Parse(json));
            True(back != null, "object expected");
            Eq("I2", (string)back["intent"], "intent");
            Near(0.85, (double)back["confidence"], "confidence");
            Eq(false, (bool)back["tone_violation"], "tone");
            True(back["secondary_intent"] == null, "null value");
            var promise = MiniJson.AsObject(back["promise"]);
            Eq("次の本番、\"必ず\"見に行く\n", (string)promise["text"], "escaped text");
            var list = (List<object>)back["list"];
            Eq(3, list.Count, "list count");
            Near(2.5, (double)list[1], "list number");
            Eq("三", (string)list[2], "list string");
            // \u エスケープと前後の空白
            var u = MiniJson.Parse("  {\"a\":\"\\u3042\"}  ");
            Eq("あ", (string)MiniJson.AsObject(u)["a"], "unicode escape");
            // 二度目の書き出しが同じ文字列になる（安定）
            Eq(json, MiniJson.Serialize(back), "stable serialize");
        }

        static void MiniJsonRejectsBadInput()
        {
            string[] bad =
            {
                "", "{", "{\"a\":}", "{\"a\":1,}", "[1,2", "{\"a\":1} x", "tru", "\"abc",
                "{a:1}", "NaN", "1e999", "```json\n{\"intent\":\"I1\"}\n```",
                new string('[', MiniJson.MaxDepth + 5) + new string(']', MiniJson.MaxDepth + 5),
            };
            foreach (var s in bad)
            {
                object v; string err;
                True(!MiniJson.TryParse(s, out v, out err), "should reject: " + s.Replace("\n", "\\n"));
                True(!string.IsNullOrEmpty(err), "error message for: " + s);
            }
            object ok; string e2;
            True(MiniJson.TryParse("{\"intent\":\"I1\"}", out ok, out e2), "valid input accepted");
        }

        static void AiOffAlwaysFails()
        {
            ILlmProvider p = new AiOffProvider();
            True(!p.IsAvailable, "off is unavailable");
            var req = new LlmRequest { System = "s", User = "u" };
            var r1 = p.CompleteJsonAsync(req, CancellationToken.None).GetAwaiter().GetResult();
            var r2 = p.GenerateAsync(req, t => throw new Exception("no tokens expected"), CancellationToken.None).GetAwaiter().GetResult();
            var r3 = p.EmbedAsync("x", CancellationToken.None).GetAwaiter().GetResult();
            True(!r1.Ok && !r2.Ok && !r3.Ok, "all fail");
            Eq(AiOffProvider.OffError, r1.Error, "error code");
        }

        static void FakeProviderBehavior()
        {
            var fake = new FakeProvider()
                .Respond("{\"intent\":\"I2\"}")
                .Fail("boom")
                .Respond("こんにちは、また明日。")
                .Respond("late", delayMs: 500);
            var req = new LlmRequest { User = "がんばったね", TimeoutMs = 5000 };

            var a = fake.CompleteJsonAsync(req, CancellationToken.None).GetAwaiter().GetResult();
            True(a.Ok, "first ok");
            Eq("{\"intent\":\"I2\"}", a.Text, "first text");

            var b = fake.CompleteJsonAsync(req, CancellationToken.None).GetAwaiter().GetResult();
            True(!b.Ok, "second fails");
            Eq("boom", b.Error, "second error");

            var sb = new System.Text.StringBuilder();
            int chunks = 0;
            var c = fake.GenerateAsync(req, t => { sb.Append(t); chunks++; }, CancellationToken.None).GetAwaiter().GetResult();
            True(c.Ok, "stream ok");
            Eq(c.Text, sb.ToString(), "streamed text equals result");
            True(chunks > 1, "streamed in chunks");

            var shortReq = new LlmRequest { User = "x", TimeoutMs = 20 };
            var d = fake.CompleteJsonAsync(shortReq, CancellationToken.None).GetAwaiter().GetResult();
            True(!d.Ok, "timeout fails");
            Eq("timeout", d.Error, "timeout error");

            var e = fake.CompleteJsonAsync(req, CancellationToken.None).GetAwaiter().GetResult();
            Eq("fake_exhausted", e.Error, "exhausted");
            Eq(5, fake.Requests.Count, "requests recorded");
            Eq("がんばったね", fake.Requests[0].User, "request captured");

            using (var cts = new CancellationTokenSource())
            {
                var f2 = new FakeProvider().Respond("x", delayMs: 2000);
                cts.CancelAfter(20);
                var r = f2.CompleteJsonAsync(new LlmRequest { TimeoutMs = 10000 }, cts.Token).GetAwaiter().GetResult();
                Eq("cancelled", r.Error, "cancelled");
            }
        }

        static void DependencyDirection()
        {
            var core = typeof(Game).Assembly;
            True(!core.GetReferencedAssemblies().Any(n => n.Name == "Bloom.AI"), "Bloom.Core must not reference Bloom.AI");
            var ai = typeof(ILlmProvider).Assembly;
            True(ai.GetReferencedAssemblies().All(n => n.Name != "Bloom.Sim"), "Bloom.AI must not reference Bloom.Sim");
        }
    }
}
