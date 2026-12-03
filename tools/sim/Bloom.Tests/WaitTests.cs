using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using Bloom.AI;
using Bloom.AI.Memory;
using Bloom.Core;
using Bloom.Sim;

namespace Bloom.Tests
{
    // M4-7: 待ち表示とタイムアウト（TurnWaiter）のテスト。遅延つきの FakeProvider を使い、実モデルは使わない。
    // 時刻は差し替えた時計（clock）で進め、実際に何秒も待たない。
    public static partial class Program
    {
        static void RunWaitTests()
        {
            Run("wait: すぐ返る応答では「時間がかかっています」を出さない", WaitFast);
            Run("wait: 判定中に3秒を超えたら選択をたずね、「選択肢で答える」で何も適用せず選択肢へ", WaitSlowChoices);
            Run("wait: 「もう少し待つ」のあとは間をおいて再びたずね、上限で自動的に打ち切る", WaitMoreAndHardLimit);
            Run("wait: 返事の生成中に打ち切ると規則は適用済み・返事は定型文で、数値はすぐ返った場合と一致", WaitReplyStage);
            Run("wait: 処理中の二重送信は拒否し、終われば次を受け付ける", WaitBusyGuard);
            Run("wait: 応答の時間切れは画面がなくても選択肢に切り替わる（依頼ごとの上限・実時間の上限）", WaitRequestTimeout);
        }

        sealed class FakeClock
        {
            public long Now;
            public long Read() { return Now; }
        }

        static void SpinUntil(Func<bool> cond, string what)
        {
            var sw = Stopwatch.StartNew();
            while (!cond())
            {
                if (sw.ElapsedMilliseconds > 5000) throw new Exception("timed out waiting for " + what);
                Thread.Sleep(5);
            }
        }

        static void WaitFast()
        {
            var g = ToFirstWeekend(301);
            var drv = NewDriver(g, new FakeProvider().Respond(J("I2", 0.9)).Respond("はい。"));
            var clock = new FakeClock();
            using (var w = TurnWaiter.Start(ct => drv.SubmitWeekendTextAsync("悔しかったね", ct), drv, clock.Read))
            {
                SpinUntil(() => w.IsDone, "fast turn");
                clock.Now = 10000;   // 終わっていれば、時間が経っても Slow にならない
                Eq(WaitState.Done, w.Poll(), "done");
                Eq(TurnKind.Applied, W(w.Task).Kind, "applied");
                True(!w.AbandonedByPlayer && !w.TimedOut, "not abandoned");
            }
            True(!drv.Busy && drv.Stage == TurnStage.Idle, "driver idle");
        }

        static void WaitSlowChoices()
        {
            var g = ToFirstWeekend(302);
            string before = SaveIo.ToJson(g.S);
            var fake = new FakeProvider().Respond(J("I2", 0.9), 60000).Respond("はい。");
            var drv = NewDriver(g, fake);
            var clock = new FakeClock();
            var real = Stopwatch.StartNew();
            using (var w = TurnWaiter.Start(ct => drv.SubmitWeekendTextAsync("悔しかったね", ct), drv, clock.Read))
            {
                Eq(WaitState.Writing, w.Poll(), "writing at 0");
                Eq(TurnStage.Classifying, w.Stage, "classifying");
                True(drv.Busy, "busy");
                clock.Now = TurnWaiter.DefaultSlowAfterMs - 1;
                Eq(WaitState.Writing, w.Poll(), "writing before 3s");
                clock.Now = TurnWaiter.DefaultSlowAfterMs;
                Eq(WaitState.Slow, w.Poll(), "slow at 3s");
                w.AnswerWithChoices();
                var o = W(w.Task);
                Eq(TurnKind.UseChoices, o.Kind, "use choices");
                True(o.Decision.Reason.Contains("cancel"), "reason: " + o.Decision.Reason);
                True(w.AbandonedByPlayer && !w.TimedOut, "abandoned by player");
                Eq(WaitState.Done, w.Poll(), "done");
            }
            True(real.ElapsedMilliseconds < 3000, "cancel returns promptly (" + real.ElapsedMilliseconds + "ms)");
            Eq(before, SaveIo.ToJson(g.S), "nothing applied");
            True(!drv.Busy && drv.Stage == TurnStage.Idle, "driver idle");
            // そのまま選択肢で答えられる
            Eq(TurnKind.Applied, W(drv.SubmitWeekendChoiceAsync(0, CancellationToken.None)).Kind, "choice works after abandon");
        }

        static void WaitMoreAndHardLimit()
        {
            var g = ToFirstWeekend(303);
            string before = SaveIo.ToJson(g.S);
            var drv = NewDriver(g, new FakeProvider().Respond(J("I2", 0.9), 60000).Respond(J("I2", 0.9), 60000));
            var clock = new FakeClock();
            using (var w = TurnWaiter.Start(ct => drv.SubmitWeekendTextAsync("悔しかったね", ct), drv, clock.Read))
            {
                clock.Now = 3000;
                Eq(WaitState.Slow, w.Poll(), "slow");
                w.WaitMore();
                Eq(WaitState.Writing, w.Poll(), "writing after wait more");
                clock.Now = 3000 + TurnWaiter.DefaultWaitMoreMs - 1;
                Eq(WaitState.Writing, w.Poll(), "still writing");
                clock.Now = 3000 + TurnWaiter.DefaultWaitMoreMs;
                Eq(WaitState.Slow, w.Poll(), "asks again");
                w.WaitMore();
                True(!w.IsDone, "still running");
                clock.Now = TurnWaiter.DefaultHardLimitMs;
                var st = w.Poll();   // 上限: 自動で打ち切る
                True(st != WaitState.Slow, "no prompt after hard limit");
                var o = W(w.Task);
                Eq(TurnKind.UseChoices, o.Kind, "use choices after hard limit");
                True(w.TimedOut && !w.AbandonedByPlayer, "timed out");
            }
            Eq(before, SaveIo.ToJson(g.S), "nothing applied");
        }

        static void WaitReplyStage()
        {
            var gA = ToFirstWeekend(304);
            var gB = ToFirstWeekend(304);
            // A: 返事がすぐ返る
            var drvA = NewDriver(gA, new FakeProvider().Respond(J("I2", 0.9)).Respond("はい。書いておきます。"));
            var oA = W(drvA.SubmitWeekendTextAsync("悔しかったね", CancellationToken.None));
            Eq(true, oA.ReplyFromAi, "A ai reply");
            // B: 返事の生成が遅く、途中で打ち切る
            var drvB = NewDriver(gB, new FakeProvider().Respond(J("I2", 0.9)).Respond("はい。書いておきます。", 60000));
            var clock = new FakeClock();
            using (var w = TurnWaiter.Start(ct => drvB.SubmitWeekendTextAsync("悔しかったね", ct), drvB, clock.Read))
            {
                SpinUntil(() => w.Stage == TurnStage.Replying || w.IsDone, "replying stage");
                Eq(TurnStage.Replying, w.Stage, "replying");
                clock.Now = 3000;
                Eq(WaitState.Slow, w.Poll(), "slow while replying");
                w.AnswerWithChoices();
                var oB = W(w.Task);
                Eq(TurnKind.Applied, oB.Kind, "rules already applied");
                Eq(false, oB.ReplyFromAi, "canned reply");
                True(oB.Reply.Length > 0, "canned text shown");
                True(oB.ReplyProblems.Any(p => p.Contains("cancel")), "cancel recorded");
                Eq(oA.Intent, oB.Intent, "same intent");
            }
            Eq(SaveIo.ToJson(gA.S), SaveIo.ToJson(gB.S), "same state whether the reply came or not");
        }

        static void WaitBusyGuard()
        {
            var g = ToFirstWeekend(305);
            var drv = NewDriver(g, new FakeProvider().Respond(J("I2", 0.9), 60000).Respond(J("I2", 0.9)).Respond("はい。"));
            var clock = new FakeClock();
            using (var w = TurnWaiter.Start(ct => drv.SubmitWeekendTextAsync("悔しかったね", ct), drv, clock.Read))
            {
                bool threw = false;
                try { W(drv.SubmitWeekendTextAsync("もう一回", CancellationToken.None)); }
                catch (InvalidOperationException) { threw = true; }
                True(threw, "second submit rejected while busy");
                True(drv.Busy, "first turn still running");
                w.AnswerWithChoices();
                Eq(TurnKind.UseChoices, W(w.Task).Kind, "first abandoned");
            }
            Eq(TurnKind.Applied, W(drv.SubmitWeekendTextAsync("悔しかったね", CancellationToken.None)).Kind, "accepts next turn");
        }

        static void WaitRequestTimeout()
        {
            // 依頼ごとの上限（ClassifyTimeoutMs）: 2回とも時間切れ → 選択肢。画面（TurnWaiter）なしでも止まらない。
            var g = ToFirstWeekend(306);
            string before = SaveIo.ToJson(g.S);
            var pl = NewPipeline(new FakeProvider().Respond(J("I2", 0.9), 1000).Respond(J("I2", 0.9), 1000));
            pl.ClassifyTimeoutMs = 50;
            var drv = new ConversationDriver(g, pl, null, "");
            var o = W(drv.SubmitWeekendTextAsync("悔しかったね", CancellationToken.None));
            Eq(TurnKind.UseChoices, o.Kind, "timeout → choices");
            True(o.Decision.Reason.Contains("timeout"), "reason: " + o.Decision.Reason);
            Eq(before, SaveIo.ToJson(g.S), "nothing applied");

            // 実時間の上限（UI が Poll を呼ばなくなっても打ち切られる）
            var g2 = ToFirstWeekend(307);
            var drv2 = NewDriver(g2, new FakeProvider().Respond(J("I2", 0.9), 60000).Respond(J("I2", 0.9), 60000));
            var real = Stopwatch.StartNew();
            using (var w = TurnWaiter.Start(ct => drv2.SubmitWeekendTextAsync("悔しかったね", ct), drv2, null, 10, 10, 200))
            {
                var o2 = W(w.Task);
                Eq(TurnKind.UseChoices, o2.Kind, "real-time limit → choices");
            }
            True(real.ElapsedMilliseconds < 3000, "real-time limit applied (" + real.ElapsedMilliseconds + "ms)");
        }
    }
}
