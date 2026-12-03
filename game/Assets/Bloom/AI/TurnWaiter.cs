using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace Bloom.AI
{
    public enum WaitState
    {
        /// <summary>待っている。「ノートに書いている」演出を出す（24 UI-03）。</summary>
        Writing = 0,
        /// <summary>時間がかかっている。「もう少し待つ／選択肢で答える」を出す（24 5章）。</summary>
        Slow = 1,
        /// <summary>終わった。Task の結果（TurnOutcome）を表示する。</summary>
        Done = 2,
    }

    /// <summary>
    /// M4-7: 自由入力の1往復の待ち時間を扱う。画面（コンソール・Unity）に依存しない。
    /// UI は毎フレーム（またはタイマーで）Poll() を呼び、状態に合わせて演出・選択肢を出す。
    ///
    /// - SlowAfterMs を超えたら Slow。プレイヤーは WaitMore（もう少し待つ）か AnswerWithChoices（選択肢で答える）を選ぶ。
    /// - WaitMore のあとは WaitMoreMs ごとに、もう一度たずねる。
    /// - HardLimitMs を超えたら自動で打ち切る（応答がなくてもゲームが止まらない）。
    /// - 打ち切りは CancellationToken で進行役に伝わる。数値の扱いは進行役が決める:
    ///   判定中（Classifying）に打ち切れば何も適用せず UseChoices、返事の生成中（Replying）なら規則は適用済みで返事が定型文になる。
    ///   UI は打ち切ったかどうかではなく、結果の TurnOutcome.Kind で表示を決める。
    /// 返事の文は出力検査に通ったものだけを表示する（検査前のトークンは流さない。50 の「ストリーミングと出力検査の両立」）。
    /// </summary>
    public sealed class TurnWaiter : IDisposable
    {
        public const int DefaultSlowAfterMs = 3000;     // 24 5章: 3秒を超えたら選択をたずねる
        public const int DefaultWaitMoreMs = 5000;
        public const int DefaultHardLimitMs = 30000;

        readonly CancellationTokenSource cts = new CancellationTokenSource();
        readonly Func<long> clock;
        readonly long startMs;
        readonly ConversationDriver driver;
        long nextAskAt;
        int abandoned;      // 0: なし 1: プレイヤーが選択肢を選んだ 2: 上限で打ち切った

        public int SlowAfterMs { get; private set; }
        public int WaitMoreMs { get; private set; }
        public int HardLimitMs { get; private set; }

        /// <summary>往復の処理（進行役の Submit… を呼ぶ）。</summary>
        public Task<TurnOutcome> Task { get; private set; }

        TurnWaiter(ConversationDriver driver, Func<long> clock, int slowAfterMs, int waitMoreMs, int hardLimitMs)
        {
            this.driver = driver;
            if (clock == null)
            {
                var sw = Stopwatch.StartNew();
                clock = () => sw.ElapsedMilliseconds;
            }
            this.clock = clock;
            startMs = clock();
            SlowAfterMs = Math.Max(0, slowAfterMs);
            WaitMoreMs = Math.Max(1, waitMoreMs);
            HardLimitMs = Math.Max(SlowAfterMs, hardLimitMs);
            nextAskAt = SlowAfterMs;
        }

        /// <summary>
        /// 往復を始める。turn には打ち切り用のトークンが渡る（例: ct =&gt; driver.SubmitWeekendTextAsync(text, ct)）。
        /// clock はテスト用（ミリ秒を返す）。省略時は実時間。
        /// </summary>
        public static TurnWaiter Start(Func<CancellationToken, Task<TurnOutcome>> turn, ConversationDriver driver = null, Func<long> clock = null,
            int slowAfterMs = DefaultSlowAfterMs, int waitMoreMs = DefaultWaitMoreMs, int hardLimitMs = DefaultHardLimitMs)
        {
            if (turn == null) throw new ArgumentNullException("turn");
            var w = new TurnWaiter(driver, clock, slowAfterMs, waitMoreMs, hardLimitMs);
            // 実時間の上限は保険（UI が Poll を呼ばなくなっても止まらない）。
            if (clock == null) w.cts.CancelAfter(w.HardLimitMs);
            w.Task = turn(w.cts.Token);
            return w;
        }

        public long ElapsedMs { get { return Math.Max(0, clock() - startMs); } }

        /// <summary>進行役の段階（driver を渡したときのみ）。Slow の文言を「選択肢で答える／返事を待たずに進む」で変えるのに使う。</summary>
        public TurnStage Stage { get { return driver == null ? TurnStage.Idle : driver.Stage; } }

        public bool IsDone { get { return Task.IsCompleted; } }

        /// <summary>プレイヤーが「選択肢で答える」を選んだ。</summary>
        public bool AbandonedByPlayer { get { return Volatile.Read(ref abandoned) == 1; } }

        /// <summary>上限の時間を超えて自動で打ち切った。</summary>
        public bool TimedOut { get { return Volatile.Read(ref abandoned) == 2; } }

        public WaitState Poll()
        {
            if (Task.IsCompleted) return WaitState.Done;
            long t = ElapsedMs;
            if (t >= HardLimitMs && Volatile.Read(ref abandoned) == 0)
            {
                Interlocked.CompareExchange(ref abandoned, 2, 0);
                Cancel();
                return WaitState.Writing;   // 打ち切りの結果（UseChoices か定型文）を待つ
            }
            if (Volatile.Read(ref abandoned) != 0) return WaitState.Writing;
            return t >= Interlocked.Read(ref nextAskAt) ? WaitState.Slow : WaitState.Writing;
        }

        /// <summary>「もう少し待つ」: WaitMoreMs 後にまたたずねる。</summary>
        public void WaitMore()
        {
            Interlocked.Exchange(ref nextAskAt, ElapsedMs + WaitMoreMs);
        }

        /// <summary>「選択肢で答える」: 往復を打ち切る。結果は Task で受け取る（すぐ終わる）。</summary>
        public void AnswerWithChoices()
        {
            if (Task.IsCompleted) return;
            Interlocked.CompareExchange(ref abandoned, 1, 0);
            Cancel();
        }

        void Cancel()
        {
            try { cts.Cancel(); } catch (ObjectDisposedException) { }
        }

        public void Dispose()
        {
            cts.Dispose();
        }
    }
}
