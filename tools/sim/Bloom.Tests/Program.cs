using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Bloom.Core;
using Bloom.Sim;

namespace Bloom.Tests
{
    /// <summary>
    /// 外部パッケージなしの自己テスト。失敗があれば終了コード 1。
    ///   dotnet run --project tools/sim/Bloom.Tests
    /// </summary>
    public static partial class Program
    {
        static int passed, failed;
        static GameData data;
        static string root;

        public static int Main()
        {
            Console.OutputEncoding = new UTF8Encoding(false);
            root = DataLocator.FindRoot();
            data = DataLocator.LoadData(root);

            Run("data: CSV の件数", DataCounts);
            Run("battle: 流れの増減と「流れを保つ」", FlowRules);
            Run("battle: 2タグのメニューは直前と異なるタグとして扱う", DualTag);
            Run("battle: 注目 x1.5 と 次のメニュー倍率", FocusAndNextMult);
            Run("battle: 息の回復と繰り越し上限", BreathRules);
            Run("battle: 本番開始時の緊張", TensionRules);
            Run("conversation: 表の値と補正", ConversationTable);
            Run("conversation: 1回の面談の上限", ConversationCaps);
            Run("cheer: ひとことの表", CheerTable);
            Run("run: 同じシードなら同じ結果（決定性）", Determinism);
            Run("run: セーブ→ロードで続きが一致（バトル中・面談中）", SaveLoadRoundTrip);
            Run("run: 全方策で 300 ランが最後まで進み、不変条件を守る", ManyRunsInvariants);
            Run("balance: 貪欲方策の審査合格率とライブ評価が目標の範囲（25 7章）", BalanceTargets);
            Run("run: 手帳は12件以内でイベントに裏付けられる", NotebookFromEvents);
            Run("originality: 禁止語がゲーム内文言に含まれない（21 4章）", BannedTerms);
            RunAiTests();

            Console.WriteLine();
            Console.WriteLine("passed " + passed + ", failed " + failed);
            return failed == 0 ? 0 : 1;
        }

        static void Run(string name, Action test)
        {
            try { test(); passed++; Console.WriteLine("PASS  " + name); }
            catch (Exception e) { failed++; Console.WriteLine("FAIL  " + name + "\n      " + e.Message); }
        }

        static void Eq<T>(T expected, T actual, string what)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
                throw new Exception(what + ": expected " + expected + ", got " + actual);
        }

        static void True(bool cond, string what) { if (!cond) throw new Exception(what); }

        static void Near(double expected, double actual, string what)
        {
            if (Math.Abs(expected - actual) > 1e-6) throw new Exception(what + ": expected " + expected + ", got " + actual);
        }

        // ------------------------------------------------------------

        static void DataCounts()
        {
            Eq(42, data.CardList.Count, "cards");
            Eq(12, data.StarterCards().Count, "starter cards");
            Eq(8, data.ItemList.Count(i => i.IsCharm), "charms");
            Eq(5, data.ItemList.Count(i => !i.IsCharm), "snacks");
            Eq(5, data.Jobs.Count, "jobs");
            Eq(8, data.SideTrips.Count, "side trips");
            Eq(3, data.Judges.Count, "judges");
            Eq(14, data.CardList.Count(c => c.PrimaryTag == Tag.Song && !c.IsSpecial), "song cards");
            Eq(14, data.CardList.Count(c => c.PrimaryTag == Tag.Dance && !c.IsSpecial), "dance cards");
            Eq(12, data.CardList.Count(c => c.PrimaryTag == Tag.Heart && !c.IsSpecial), "heart cards");
        }

        /// <summary>手札を指定してバトル状態を作る（乱数を使わないテスト用）。</summary>
        static BattleState MakeBattle(RunState run, BattleKind kind, params string[] hand)
        {
            var b = new BattleState { Kind = kind, Turn = 1, MaxTurns = 6, Breath = 5 };
            foreach (var id in hand) b.Hand.Add(new CardInstance(id));
            return b;
        }

        static RunState PlainRun()
        {
            var r = new RunState();
            r.Idol = new IdolState { Sing = 100, Dance = 100, Composure = 0, Resonance = 100, Stamina = 100, Mood = Mood.Cloudy };
            return r;
        }

        static void FlowRules()
        {
            var run = PlainRun();
            // S01 歌 → D02 踊り → H02 心 → S01 歌 → S01 歌（同じタグでリセット）
            var b = MakeBattle(run, BattleKind.Studio, "S01", "D02", "H02", "S01", "S01");
            b.Breath = 5;
            BattleEngine.Play(data, run, b, 0); Eq(0, b.Flow, "first card keeps flow 0");
            BattleEngine.Play(data, run, b, 0); Eq(1, b.Flow, "song->dance");
            BattleEngine.Play(data, run, b, 0); Eq(2, b.Flow, "dance->heart");
            b.Breath = 5;
            BattleEngine.Play(data, run, b, 0); Eq(3, b.Flow, "heart->song");
            BattleEngine.Play(data, run, b, 0); Eq(0, b.Flow, "song->song resets");

            // keep_flow: S03 は同じタグでも流れを保つ
            var b2 = MakeBattle(run, BattleKind.Studio, "S01", "D02", "D03");
            BattleEngine.Play(data, run, b2, 0);
            BattleEngine.Play(data, run, b2, 0); Eq(1, b2.Flow, "song->dance");
            BattleEngine.Play(data, run, b2, 0); Eq(1, b2.Flow, "dance->dance with keep_flow");

            // 得点: S01 base 8 + 歌100*0.08 = 16、流れ 1 → x(1 + FlowStep)
            var b3 = MakeBattle(run, BattleKind.Studio, "D02", "S01");
            BattleEngine.Play(data, run, b3, 0);
            double before = b3.Score;
            BattleEngine.Play(data, run, b3, 0);
            Near(16 * (1 + data.Balance.FlowStep), b3.Score - before, "score with flow 1");
        }

        static void DualTag()
        {
            var run = PlainRun();
            // D12 は dance|song。直前が踊りなら歌として扱い、流れ +1
            var b = MakeBattle(run, BattleKind.Studio, "D02", "D12");
            BattleEngine.Play(data, run, b, 0);
            var pv = BattleEngine.Preview(data, run, b, 0);
            Eq(Tag.Song, pv.UsedTag, "dual tag picks the other tag");
            Eq(1, pv.NewFlow, "flow +1");
        }

        static void FocusAndNextMult()
        {
            var run = PlainRun();
            var b = MakeBattle(run, BattleKind.Audition, "D04", "S01");
            b.Foci = new List<Tag> { Tag.Song };
            BattleEngine.Play(data, run, b, 0); // D04: 次 x1.3
            double before = b.Score;
            BattleEngine.Play(data, run, b, 0); // S01: 16 x 流れ(1段) x 注目1.5 x 1.3
            Near(16 * (1 + data.Balance.FlowStep) * 1.5 * 1.3, b.Score - before, "focus and next mult");
            Near(1.0, b.PendingMult, "pending mult consumed");
        }

        static void BreathRules()
        {
            var run = Game.NewRun(data, 7).S;
            var b = BattleEngine.Create(data, run, BattleKind.Studio);
            Eq(3, b.Breath, "turn 1 breath");
            b.Breath = 4; // 繰り越しは 2 まで → 2 + 3 = 5
            BattleEngine.EndTurn(data, run, b);
            Eq(5, b.Breath, "carry max 2 + recover 3");
            b.Breath = 0;
            BattleEngine.EndTurn(data, run, b);
            Eq(3, b.Breath, "no carry");
            Eq(4, b.Hand.Count, "hand size");
        }

        static void TensionRules()
        {
            var run = PlainRun();
            run.Week = 5;
            run.Idol.Composure = 0; Eq(3, BattleEngine.BaseTension(data, run), "composure 0");
            run.Idol.Composure = 59; Eq(3, BattleEngine.BaseTension(data, run), "composure 59");
            run.Idol.Composure = 60; Eq(2, BattleEngine.BaseTension(data, run), "composure 60");
            run.Charms.Add("O03"); Eq(1, BattleEngine.BaseTension(data, run), "charm O03");
            run.Promises.Add(new Promise { Type = PromiseType.P4WatchStage, DueWeek = 5 });
            Eq(0, BattleEngine.BaseTension(data, run), "promise P4");
            run.Idol.Composure = 400; Eq(0, BattleEngine.BaseTension(data, run), "never negative");
        }

        static void ConversationTable()
        {
            var b = ConversationRules.Base(Topic.T1Worry, Intent.I2Empathize);
            Eq(4, b.Trust, "T1 I2 trust"); Eq(1, b.Mood, "T1 I2 mood"); Eq(2, b.Resonance, "T1 I2 resonance");
            var run = PlainRun();
            run.Idol.Trust = 50;
            // 価値観 V3: T1 で共感 → 信頼 +1、内面 +1（共鳴）
            var e = ConversationRules.Compute(run, Topic.T1Worry, Intent.I2Empathize);
            Eq(5, e.Trust, "value match trust"); Eq(3, e.Resonance, "value match inner");
            // 信頼 >= 60 で I4 のマイナス半分（切り捨て）、度胸 +1
            run.Idol.Trust = 60;
            e = ConversationRules.Compute(run, Topic.T1Worry, Intent.I4Strict);
            Eq(-2, e.Trust, "strict halved"); Eq(0, e.Mood, "strict mood halved"); Eq(3, e.Composure, "strict composure +1");
            // 雨のとき I4 の心模様は -2（信頼 < 60）
            run.Idol.Trust = 40; run.Idol.Mood = Mood.Rain;
            e = ConversationRules.Compute(run, Topic.T1Worry, Intent.I4Strict);
            Eq(-2, e.Mood, "rain strict mood");
            // 信頼 < 30 で I9 半分
            run.Idol.Trust = 20; run.Idol.Mood = Mood.Cloudy;
            e = ConversationRules.Compute(run, Topic.T2Happy, Intent.I9Praise);
            Eq(1, e.Trust, "low trust praise halved");
            // 同じ意図3回目で半分
            run.Idol.Trust = 50; run.LastIntent = Intent.I6Ask; run.SameIntentStreak = 2;
            e = ConversationRules.Compute(run, Topic.T4Consult, Intent.I6Ask);
            Eq(2, e.Trust, "third same intent halved then value +1");
            // I1 の3回目以降は価値観に反する
            run.LastIntent = Intent.I0; run.SameIntentStreak = 0; run.EncourageCount = 2;
            e = ConversationRules.Compute(run, Topic.T5Chat, Intent.I1Encourage);
            Eq(0, e.Trust, "encourage 3rd time against value");
        }

        static void ConversationCaps()
        {
            var run = PlainRun();
            int tc = data.Balance.ConvTrustCap;
            var conv = new ConversationState { TrustDelta = tc - 1, ComposureDelta = 5 };
            var r = ConversationRules.ApplyCaps(data, run, conv, new ConvEffect(4, 0, 3, 0));
            Eq(1, r.Trust, "trust cap"); Eq(1, r.Composure, "composure cap 6");
            run.Idol.ConvResonanceGain = data.Balance.ConvInnerTermCap - 1;
            r = ConversationRules.ApplyCaps(data, run, new ConversationState(), new ConvEffect(0, 0, 0, 5));
            Eq(1, r.Resonance, "term cap");
        }

        static void CheerTable()
        {
            var c = ConversationRules.Cheer(Intent.I2Empathize, 2, Mood.Sunny, 0);
            Eq(-1, c.TensionDelta, "high tension empathy"); Near(0.05, c.HeatDelta, "heat");
            c = ConversationRules.Cheer(Intent.I1Encourage, 1, Mood.Sunny, 0);
            Eq(1, c.FirstTurnBreath, "sunny encourage breath");
            c = ConversationRules.Cheer(Intent.I3Advise, 1, Mood.Sunny, 0);
            True(c.FirstCardMult, "sunny advise first card");
            c = ConversationRules.Cheer(Intent.I3Advise, 3, Mood.Sunny, 0);
            True(!c.FirstCardMult && c.TensionDelta == 0, "high tension advise has no effect");
            c = ConversationRules.Cheer(Intent.I2Empathize, 0, Mood.Rain, 0);
            Eq(1, c.MoodDelta, "rain empathy mood");
        }

        static string Fingerprint(RunState s)
        {
            var sb = new StringBuilder();
            foreach (var e in s.Events)
            {
                sb.Append(e.Seq).Append(e.Kind).Append(e.Week);
                foreach (var kv in e.Data.OrderBy(k => k.Key, StringComparer.Ordinal)) sb.Append(kv.Key).Append(kv.Value);
                sb.Append('|');
            }
            sb.Append(s.TermScore).Append(s.FinalRank);
            return sb.ToString();
        }

        static void Determinism()
        {
            foreach (Policy p in Enum.GetValues(typeof(Policy)))
            {
                var a = AutoPlayer.PlayRun(data, 12345, p);
                var b = AutoPlayer.PlayRun(data, 12345, p);
                Eq(Fingerprint(a), Fingerprint(b), "same seed " + p);
            }
            var c = AutoPlayer.PlayRun(data, 12346, Policy.Greedy);
            True(Fingerprint(c) != Fingerprint(AutoPlayer.PlayRun(data, 12345, Policy.Greedy)), "different seeds differ");
        }

        static void SaveLoadRoundTrip()
        {
            foreach (var stopAt in new[] { Phase.Battle, Phase.Weekend, Phase.Reward, Phase.Cheer })
            {
                ulong seed = 99;
                var original = Game.NewRun(data, seed);
                var player = new AutoPlayer(original, Policy.Greedy, seed);
                // 第5週の指定フェーズまで進める
                int guard = 0;
                while (!(original.S.Week == 5 && original.S.Phase == stopAt) && original.S.Phase != Phase.Finished && guard++ < 100000) player.Step();
                True(original.S.Phase == stopAt, "reached " + stopAt);

                string json = SaveIo.ToJson(original.S);
                var restored = new Game(data, SaveIo.FromJson(json));
                Eq(json, SaveIo.ToJson(restored.S), "json round trip " + stopAt);

                // 方策の乱数も同じ状態から続ける必要があるため、両方を同じ手順で最後まで進める
                var p1 = new AutoPlayer(original, Policy.Greedy, 7);
                var p2 = new AutoPlayer(restored, Policy.Greedy, 7);
                p1.PlayToEnd(); p2.PlayToEnd();
                Eq(Fingerprint(original.S), Fingerprint(restored.S), "continuation after load " + stopAt);
            }

            // ファイル経由
            string path = Path.Combine(Path.GetTempPath(), "bloom_test_save.json");
            var g = Game.NewRun(data, 5);
            SaveIo.Save(path, g.S);
            SaveIo.Save(path, g.S); // 上書き（File.Replace 経由）
            var loaded = SaveIo.Load(path);
            Eq(g.S.Seed, loaded.Seed, "file save seed");
            File.Delete(path);
        }

        static void ManyRunsInvariants()
        {
            foreach (Policy p in Enum.GetValues(typeof(Policy)))
            {
                for (ulong seed = 1; seed <= 300; seed++)
                {
                    var s = AutoPlayer.PlayRun(data, seed * 7919, p);
                    Eq(Phase.Finished, s.Phase, "finished");
                    Eq(10, s.Week, "10 weeks");
                    Eq(10, s.History.Count, "10 week records");
                    True(s.AuditionScore >= 0 && s.LiveScore >= 0, "audition and live held");
                    True(s.Deck.Count <= data.Balance.DeckMax && s.Deck.Count >= data.Balance.DeckMin, "deck size");
                    True(s.Charms.Count <= 4 && s.Snacks.Count <= 3, "item caps");
                    True(s.Thoughts.Count <= 2, "thought cap");
                    True(s.Promises.Count <= 3, "promise cap");
                    var i = s.Idol;
                    True(i.Stamina >= 0 && i.Stamina <= 100 && i.Trust >= 0 && i.Trust <= 100 && i.Study >= 0 && i.Study <= 100, "state ranges");
                    True(i.ConvComposureGain <= data.Balance.ConvInnerTermCap && i.ConvResonanceGain <= data.Balance.ConvInnerTermCap, "conversation term cap");
                    foreach (var st in new[] { i.Sing, i.Dance, i.Composure, i.Resonance }) True(st >= 0 && st <= 400, "stat range");
                    True(s.Deck.All(c => !c.Temporary), "temporary cards never enter the deck");
                    // 会話1回の上限（信頼）
                    foreach (var wk in s.Events.Where(e => e.Kind == "conversation_turn").GroupBy(e => e.Week))
                    {
                        int t = wk.Sum(e => int.Parse(e.Get("trust")));
                        int tc = data.Balance.ConvTrustCap;
                        True(t >= -tc && t <= tc, "trust per conversation within cap (week " + wk.Key + ": " + t + ")");
                    }
                }
            }
        }

        /// <summary>数値を変えたときに目標から外れたら気づけるよう、主要な指標をテストで見張る（400ラン、幅は広め）。</summary>
        static void BalanceTargets()
        {
            var g = SimRunner.Run(data, Policy.Greedy, 400, 1);
            True(g.AuditionPassRate >= 0.55 && g.AuditionPassRate <= 0.80, "greedy audition pass " + g.AuditionPassRate);
            double full = (double)g.RankCounts[3] / g.Runs, sprout = (double)g.RankCounts[0] / g.Runs;
            True(full < 0.05, "greedy full bloom " + full);
            True(sprout < 0.30, "greedy sprout " + sprout);
            True(g.AvgTrust >= 60 && g.AvgTrust <= 90, "greedy trust " + g.AvgTrust);
            True(g.AvgCardsPerTurn >= 3 && g.AvgCardsPerTurn <= 4, "greedy cards per turn " + g.AvgCardsPerTurn + " (D-011: 3〜4)");
            var rnd = SimRunner.Run(data, Policy.Random, 400, 1);
            True(rnd.AuditionPassRate <= 0.15, "random audition pass " + rnd.AuditionPassRate + " (D-009: 15% 以下)");
            var p = SimRunner.Run(data, Policy.Planner, 200, 1);
            var pn = SimRunner.Run(data, Policy.PlannerNoFlow, 200, 1);
            True(p.AvgLive / pn.AvgLive - 1 >= 0.20, "flow value " + (p.AvgLive / pn.AvgLive - 1));
        }

        static void NotebookFromEvents()
        {
            var s = AutoPlayer.PlayRun(data, 2024, Policy.Greedy);
            var nb = Notebook.Build(s);
            True(nb.Count > 0 && nb.Count <= Notebook.MaxEntries, "1..12 entries");
            foreach (var n in nb)
            {
                True(s.Events.Any(e => e.Seq == n.EventSeq && e.Importance == n.Importance), "entry backed by event " + n.EventSeq);
                True(n.Text.Length > 0 && n.Text != n.Kind, "template text for " + n.Kind);
            }
            True(nb.Any(n => n.Kind == "audition"), "audition is always in the notebook");
            True(nb.Any(n => n.Kind == "live"), "live is always in the notebook");
        }

        static readonly string[] Banned =
        {
            "スキルカード", "Pアイテム", "Pドリンク", "好印象", "絶好調", "好調", "元気", "温存", "悠然", "強気",
            "アノマリー", "メモリー", "活動支給", "中間試験", "最終試験", "初星", "友情トレーニング", "因子",
            "思い出アピール", "アイドルマスター", "アイマス"
        };

        static void BannedTerms()
        {
            var files = new List<string>();
            files.AddRange(Directory.GetFiles(Path.Combine(root, "game", "Assets", "Bloom"), "*.cs", SearchOption.AllDirectories));
            files.AddRange(Directory.GetFiles(Path.Combine(root, "data"), "*.csv", SearchOption.AllDirectories));
            // M4: LLM に渡すプロンプトと評価データも対象（AI の出力に禁止語が混ざる原因になるため）
            files.AddRange(Directory.GetFiles(Path.Combine(root, "data"), "*.txt", SearchOption.AllDirectories));
            files.AddRange(Directory.GetFiles(Path.Combine(root, "data"), "*.jsonl", SearchOption.AllDirectories));
            files.AddRange(Directory.GetFiles(Path.Combine(root, "tools", "sim"), "*.cs", SearchOption.AllDirectories)
                .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !f.EndsWith("Bloom.Tests" + Path.DirectorySeparatorChar + "Program.cs", StringComparison.Ordinal)));
            var hits = new List<string>();
            foreach (var f in files)
            {
                string text = File.ReadAllText(f, Encoding.UTF8);
                foreach (var w in Banned) if (text.Contains(w)) hits.Add(Path.GetFileName(f) + ": " + w);
            }
            True(hits.Count == 0, "banned terms found: " + string.Join(", ", hits));
        }
    }
}
