using System.Collections.Generic;

namespace Bloom.Core
{
    public enum Policy
    {
        /// <summary>行動もメニューもランダム（メニューは息がなくなるまで、ランダムな順で使う）。</summary>
        Random = 0,
        /// <summary>単純な貪欲: その場の見込み得点が最大のメニューを使う。週の計画は簡単な規則。</summary>
        Greedy = 1,
        /// <summary>貪欲だが、メニューの選択で「流れ」を考慮しない（流れの価値の測定用）。</summary>
        GreedyNoFlow = 2,
        /// <summary>1ターン内の使う順番をすべて試して最善を選ぶ（上手なプレイの近似）。</summary>
        Planner = 3,
        /// <summary>Planner だが、評価で「流れ」の倍率を無視する（流れの価値の測定用）。</summary>
        PlannerNoFlow = 4
    }

    /// <summary>
    /// 自動プレイ（M3-4 バランスシミュレータ、テスト用）。Game の公開APIだけを使う＝人が遊ぶのと同じ経路。
    /// </summary>
    public sealed class AutoPlayer
    {
        readonly Game g;
        readonly Policy policy;
        readonly Rng rng;   // 方策の乱数はゲームの乱数と分ける

        public AutoPlayer(Game game, Policy policy, ulong seed)
        {
            g = game; this.policy = policy; rng = new Rng(seed ^ 0xA5A5A5A5UL);
        }

        public static RunState PlayRun(GameData data, ulong seed, Policy policy)
        {
            var game = Game.NewRun(data, seed);
            new AutoPlayer(game, policy, seed).PlayToEnd();
            return game.S;
        }

        public void PlayToEnd(int maxSteps = 100000)
        {
            for (int i = 0; i < maxSteps && g.S.Phase != Phase.Finished; i++) Step();
            if (g.S.Phase != Phase.Finished) throw new System.InvalidOperationException("auto play did not finish");
        }

        public void Step()
        {
            var s = g.S;
            switch (s.Phase)
            {
                case Phase.WeekStart:
                    if (s.Proposal != null && !s.ProposalAnswered)
                        g.AnswerProposal(policy == Policy.Random ? (ProposalReply)rng.Next(3) : ProposalReply.Accept);
                    else g.ProceedToPlanning();
                    break;
                case Phase.Planning: g.SubmitPlan(Plan()); break;
                case Phase.Cheer: g.Cheer(ChooseCheer()); break;
                case Phase.Battle: PlayTurn(); break;
                case Phase.Reward: ChooseReward(); break;
                case Phase.AfterChoice:
                    if (s.Plan.After == AfterAction.SideTrip) g.ChooseSideTrip(s.SideTripCandidates[policy == Policy.Random ? rng.Next(2) : 0]);
                    else g.ClubroomRemove(ChooseRemoval());
                    break;
                case Phase.Weekend:
                    if (s.Conversation.Finished) g.EndWeek();
                    else g.Answer(ChooseAnswer());
                    break;
                case Phase.PromiseConfirm: g.ConfirmPromise(policy == Policy.Random ? rng.Chance(0.5) : true); break;
                case Phase.TermEnd: g.Finish(); break;
            }
        }

        WeekPlan Plan()
        {
            var s = g.S;
            var idol = s.Idol;
            var weekdays = g.WeekdayOptions();
            var afters = g.AfterOptions();
            var plan = new WeekPlan();
            Stat weaker = idol.Sing <= idol.Dance ? Stat.Sing : Stat.Dance;

            if (policy == Policy.Random)
            {
                plan.Weekday = weekdays[rng.Next(weekdays.Count)];
                plan.After = afters.Count > 0 ? afters[rng.Next(afters.Count)] : AfterAction.None;
                plan.StudioFocus = rng.Chance(0.5) ? Stat.Sing : Stat.Dance;
                plan.SelfPracticeStat = rng.Chance(0.5) ? Stat.Sing : Stat.Dance;
                if (plan.Weekday == WeekdayAction.Job) plan.JobId = s.JobCandidates[rng.Next(s.JobCandidates.Count)];
                return plan;
            }

            // 提案を受けていれば、その行動を優先する
            var p = s.Proposal;
            bool accepted = p != null && s.Current.ProposalAccepted;

            if (weekdays.Count == 1) plan.Weekday = weekdays[0];
            else if (accepted && p.Weekday != WeekdayAction.None && weekdays.Contains(p.Weekday)) plan.Weekday = p.Weekday;
            else if (idol.Study < 48 && s.Week <= 8) plan.Weekday = WeekdayAction.Class;
            else if (weekdays.Contains(WeekdayAction.Job) && s.Week % 3 == 0 && idol.Stamina >= 50) plan.Weekday = WeekdayAction.Job;
            else plan.Weekday = WeekdayAction.Studio;

            if (plan.Weekday == WeekdayAction.Job)
                plan.JobId = accepted && p.Weekday == WeekdayAction.Job && s.JobCandidates.Contains(p.SideTripId) ? p.SideTripId : s.JobCandidates[0];
            plan.StudioFocus = accepted && p.Weekday == WeekdayAction.Studio ? p.StudioFocus : weaker;
            plan.SelfPracticeStat = weaker;

            if (afters.Count == 0) plan.After = AfterAction.None;
            else if (accepted && p.After != AfterAction.None) plan.After = p.After;
            else if (idol.Stamina < 45) plan.After = AfterAction.Rest;
            else if (idol.Mood <= Mood.Cloudy || s.ValueStrainWeeks >= 1) plan.After = AfterAction.SideTrip;
            else plan.After = AfterAction.SelfPractice;
            return plan;
        }

        Intent ChooseCheer()
        {
            var opts = ConversationRules.CheerIntents;
            if (policy == Policy.Random) return opts[rng.Next(opts.Length)];
            int tension = g.TensionBeforeCheer();
            Intent best = opts[0];
            double bestV = double.MinValue;
            foreach (var i in opts)
            {
                var c = ConversationRules.Cheer(i, tension, g.S.Idol.Mood, g.S.Idol.Composure);
                double v = -c.TensionDelta * 30 + c.HeatDelta * 500 + c.FirstTurnBreath * 20 + (c.FirstCardMult ? 15 : 0) + c.MoodDelta * 5;
                if (v > bestV) { bestV = v; best = i; }
            }
            return best;
        }

        void PlayTurn()
        {
            var s = g.S;
            var b = s.Battle;
            // 差し入れ: 本番の後半で使い切る
            if (policy != Policy.Random && b.IsPerformance && b.Turn >= b.MaxTurns - 2)
            {
                for (int i = s.Snacks.Count - 1; i >= 0; i--) g.UseSnack(i);
            }
            if (policy == Policy.Planner || policy == Policy.PlannerNoFlow)
            {
                var seq = PlanSequence(b);
                foreach (var cardIndex in seq)
                    if (!g.PlayCard(cardIndex)) break;
                g.EndTurn();
                return;
            }
            for (int guard = 0; guard < 20; guard++)
            {
                int pick = -1;
                if (policy == Policy.Random)
                {
                    var playable = new List<int>();
                    for (int i = 0; i < b.Hand.Count; i++) if (g.Preview(i).Playable) playable.Add(i);
                    if (playable.Count == 0) break;
                    pick = playable[rng.Next(playable.Count)];
                }
                else
                {
                    double best = -1;
                    for (int i = 0; i < b.Hand.Count; i++)
                    {
                        var pv = BattleEngine.Preview(g.Data, s, b, i, policy == Policy.GreedyNoFlow);
                        if (!pv.Playable) continue;
                        var c = g.Data.Cards[b.Hand[i].Id];
                        double v = pv.Score;
                        if (c.Effect == "breath") v += 6 * c.EffectValue;
                        if (c.Effect == "tension_minus" && b.IsPerformance && b.Tension > 0) v += 8;
                        if (c.Effect == "next_mult") v += 5;
                        if (b.Kind == BattleKind.Live)
                        {
                            // 熱量は最終得点への倍率: この先の得点の見込みに掛けて評価する（1手先だけを見る単純な評価）
                            double avgTurn = b.Turn > 1 ? b.Score / (b.Turn - 1) : 40;
                            v += c.Heat * (1 + s.Idol.Resonance / 200.0) * g.Data.Balance.HeatGainMult * (b.Score + avgTurn * (b.MaxTurns - b.Turn + 1));
                        }
                        if (v > best) { best = v; pick = i; }
                    }
                    if (pick < 0) break;
                }
                g.PlayCard(pick);
            }
            g.EndTurn();
        }

        // ---- Planner: このターンの使う順番を全探索 ----
        List<int> bestSeq;
        double bestVal;

        List<int> PlanSequence(BattleState b)
        {
            bestSeq = new List<int>();
            bestVal = double.MinValue;
            double avgTurn = b.Turn > 1 ? b.Score / (b.Turn - 1) : 40;
            Search(b, new List<int>(), 0, 0, avgTurn, b.Score, b.Heat);
            return bestSeq;
        }

        void Search(BattleState cur, List<int> seq, double raw, int depth, double avgTurn, double score0, double heat0)
        {
            double val = Value(cur, raw, avgTurn, score0, heat0);
            if (val > bestVal) { bestVal = val; bestSeq = new List<int>(seq); }
            if (depth >= 6) return;
            for (int i = 0; i < cur.Hand.Count; i++)
            {
                var pv = BattleEngine.Preview(g.Data, g.S, cur, i, policy == Policy.PlannerNoFlow);
                if (!pv.Playable) continue;
                var next = BattleEngine.Clone(cur);
                BattleEngine.Play(g.Data, g.S, next, i);
                seq.Add(i);
                Search(next, seq, raw + pv.Score, depth + 1, avgTurn, score0, heat0);
                seq.RemoveAt(seq.Count - 1);
            }
        }

        double Value(BattleState b, double raw, double avgTurn, double score0, double heat0)
        {
            int remaining = b.MaxTurns - b.Turn;
            double v = raw;
            if (b.Kind == BattleKind.Live)
                v = raw * b.Heat + (b.Heat - heat0) * (score0 + avgTurn * remaining);
            v += System.Math.Min(b.Breath, g.Data.Balance.BreathCarryMax) * 3;          // 繰り越す息
            if (b.IsPerformance) v -= b.Tension * 4 * System.Math.Min(remaining, 3);     // 残る緊張
            if (policy == Policy.Planner) v += b.Flow * avgTurn * 0.04 * System.Math.Min(remaining, 2); // 次ターンへ続く流れ
            v += (b.PendingMult - 1) * avgTurn * 0.3;
            return v;
        }

        void ChooseReward()
        {
            var s = g.S;
            var r = s.Reward;
            if (policy == Policy.Random)
            {
                int k = rng.Next(r.CardIds.Count + 1) - 1;
                if (s.Deck.Count >= g.Data.Balance.DeckMax) k = -1;
                g.ChooseReward(k);
                return;
            }
            if (r.AllowUpgrade && s.Deck.Count >= 14)
            {
                int bestIdx = -1, bestBase = -1;
                for (int i = 0; i < s.Deck.Count; i++)
                {
                    if (s.Deck[i].Upgraded) continue;
                    int bs = g.Data.Cards[s.Deck[i].Id].Base;
                    if (bs > bestBase) { bestBase = bs; bestIdx = i; }
                }
                if (bestIdx >= 0) { g.UpgradeCard(bestIdx); return; }
            }
            if (s.Deck.Count >= g.Data.Balance.DeckMax) { g.ChooseReward(-1); return; }
            int pick = 0; double pv = -1;
            for (int i = 0; i < r.CardIds.Count; i++)
            {
                var c = g.Data.Cards[r.CardIds[i]];
                double v = (c.Base + 10.0 * c.Heat) / (c.Cost + 1.0) + (c.Rarity == "rare" ? 4 : 0);
                if (v > pv) { pv = v; pick = i; }
            }
            g.ChooseReward(pick);
        }

        int ChooseRemoval()
        {
            var s = g.S;
            if (policy == Policy.Random || s.Deck.Count <= 12) return -1;
            int idx = -1, low = int.MaxValue;
            for (int i = 0; i < s.Deck.Count; i++)
            {
                int bs = g.Data.Cards[s.Deck[i].Id].Base;
                if (bs < low) { low = bs; idx = i; }
            }
            return idx;
        }

        int ChooseAnswer()
        {
            var conv = g.S.Conversation;
            if (policy == Policy.Random) return rng.Next(conv.Choices.Count);
            int best = 0; int bestV = int.MinValue;
            for (int i = 0; i < conv.Choices.Count; i++)
            {
                var ch = conv.Choices[i];
                var e = g.PreviewIntent(ch.Intent);
                int v = e.Trust * 3 + e.Mood * 4 + e.Composure * 2 + e.Resonance * 2 + (ch.Intent == Intent.I5Promise ? 2 : 0);
                if (v > bestV) { bestV = v; best = i; }
            }
            return best;
        }
    }
}
