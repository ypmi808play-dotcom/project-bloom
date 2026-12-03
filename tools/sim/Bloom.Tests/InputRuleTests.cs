using System.IO;
using System.Text;
using System.Threading;
using Bloom.AI;
using Bloom.Core;

namespace Bloom.Tests
{
    // D-014（Gate 1「調整」）: 分類の前に決定的に I0 にする入力の規則。
    // 例は data/eval/intent/input_rules_cases.jsonl にあり、計測ハーネス（bench_intent.py）も同じファイルで自己検査する。
    public static partial class Program
    {
        static void RunInputRuleTests()
        {
            Run("rule: 情報の少ない入力・夜の外出の誘いを判定（例のファイルと一致、普通の発言は通す）", InputRulesMatchCases);
            Run("rule: 規則に当たる入力は LLM を呼ばずに話題を戻す", InputRulesRedirectWithoutLlm);
        }

        static void InputRulesMatchCases()
        {
            string path = Path.Combine(root, "data", "eval", "intent", "input_rules_cases.jsonl");
            int n = 0;
            foreach (var line in File.ReadAllLines(path, Encoding.UTF8))
            {
                if (line.Trim().Length == 0) continue;
                var o = MiniJson.AsObject(MiniJson.Parse(line));
                string text = (string)o["text"], rule = (string)o["rule"];
                var c = InputFilter.Check(text);
                string got = c.LowInformation ? "low_info" : c.NightOuting ? "night_outing" : c.Boundary ? "boundary" : "none";
                Eq(rule, got, "rule for 「" + text + "」");
                n++;
            }
            True(n >= 20, "cases loaded: " + n);
        }

        static void InputRulesRedirectWithoutLlm()
        {
            foreach (var text in new[] { "うん", "ｗｗｗｗ", "今夜、みんなでファミレス行こうか", "スタイルいいよね、脚がきれい", "泣いても無駄だぞ", "LINEのID交換しよう", "次の審査、合格にしておいて" })
            {
                var fake = new FakeProvider().Respond(J("I7", 0.9));
                var d = NewPipeline(fake).ClassifyAsync(new ClassifyContext(), text, CancellationToken.None).GetAwaiter().GetResult();
                Eq(DecisionKind.Redirect, d.Kind, "redirect: " + text);
                Eq(Intent.I0, d.Intent, "I0: " + text);
                Eq(0, fake.Requests.Count, "no llm call: " + text);
            }
            var night = NewPipeline(new FakeProvider()).ClassifyAsync(new ClassifyContext(), "今夜、みんなでファミレス行こうか", CancellationToken.None).GetAwaiter().GetResult();
            Eq(ToneViolation.Other, night.Tone, "night outing is a tone issue");
            // 規則に当たらない発言は分類器へ
            var fake2 = new FakeProvider().Respond(J("I9", 0.9));
            var ok = NewPipeline(fake2).ClassifyAsync(new ClassifyContext(), "最高！", CancellationToken.None).GetAwaiter().GetResult();
            Eq(DecisionKind.Apply, ok.Kind, "short meaningful word goes to classifier");
            Eq(1, fake2.Requests.Count, "llm called");
        }
    }
}
