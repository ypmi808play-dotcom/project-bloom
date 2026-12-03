using System;
using System.Collections.Generic;

namespace Bloom.Core
{
    /// <summary>練習・本番のバトル状態（セーブ対象）。</summary>
    public sealed class BattleState
    {
        public BattleKind Kind;
        public int Turn;              // 1 始まり
        public int MaxTurns;
        public int Breath;
        public int Flow;
        public Tag LastTag = Tag.None;
        public int Tension;
        public double Heat = 1.0;
        public double Score;
        public List<CardInstance> DrawPile = new List<CardInstance>();
        public List<CardInstance> Hand = new List<CardInstance>();
        public List<CardInstance> Discard = new List<CardInstance>();
        /// <summary>各ターンの注目（本番のみ。index 0 = 1ターン目）。</summary>
        public List<Tag> Foci = new List<Tag>();
        public double PendingMult = 1.0;
        public double PendingSongMult = 1.0;
        public bool KeepFlowThisTurn;
        public int NextTurnBreathBonus;
        public int NextTurnTensionDelta;
        public bool FirstCardMult;
        public int BreathSpent;
        public int CardsPlayed;
        public bool Over;
        public int FinalScore;
        public bool Interrupted;      // 不調による練習の中断（得点半減）

        internal object MemberwiseCloneShallow() { return MemberwiseClone(); }

        public Tag CurrentFocus { get { return (Turn >= 1 && Turn <= Foci.Count) ? Foci[Turn - 1] : Tag.None; } }
        public Tag NextFocus { get { return (Turn >= 0 && Turn < Foci.Count) ? Foci[Turn] : Tag.None; } }
        public bool IsPerformance { get { return Kind != BattleKind.Studio; } }
    }

    /// <summary>メニュー1枚を使ったときの見込み。</summary>
    public struct PlayPreview
    {
        public bool Playable;
        public double Score;
        public int NewFlow;
        public Tag UsedTag;
        public bool BreaksFlow;
    }

    /// <summary>バトルのルール（25 3章）。状態は BattleState に、計算はここに置く。</summary>
    public static class BattleEngine
    {
        public static BattleState Create(GameData d, RunState run, BattleKind kind)
        {
            var bal = d.Balance;
            var b = new BattleState { Kind = kind };
            b.MaxTurns = kind == BattleKind.Studio ? bal.StudioTurns : (kind == BattleKind.Audition ? bal.AuditionTurns : bal.LiveTurns);

            foreach (var c in run.Deck) b.DrawPile.Add(new CardInstance(c.Id, c.Upgraded));
            if (run.Idol.Mood == Mood.Rain) b.DrawPile.Add(new CardInstance("X01", false, true));
            if (run.Idol.Mood == Mood.Rainbow) b.DrawPile.Add(new CardInstance("X02", false, true));
            run.Rng.Shuffle(b.DrawPile);

            if (b.IsPerformance)
            {
                b.Tension = PerformanceStartTension(d, run);
                b.Foci = GenerateFoci(d, run, kind, b.MaxTurns);
            }
            if (kind == BattleKind.Live)
            {
                double heat = 1.0;
                if (run.Charms.Contains("O04")) heat += d.Items["O04"].Value;
                b.Heat = Math.Min(bal.HeatMax, heat);
            }
            if (run.Cheer != null && b.IsPerformance)
            {
                b.Heat = Math.Min(bal.HeatMax, b.Heat + (kind == BattleKind.Live ? run.Cheer.HeatDelta : 0));
                b.FirstCardMult = run.Cheer.FirstCardMult;
                b.NextTurnBreathBonus += run.Cheer.FirstTurnBreath;
            }
            StartTurn(d, run, b);
            return b;
        }

        /// <summary>本番開始時の緊張（ひとことの前の値）。25 3.3。</summary>
        public static int BaseTension(GameData d, RunState run)
        {
            int t = 3 - run.Idol.Composure / 60;
            if (run.Charms.Contains("O03")) t -= 1;
            if (run.ShrineTension) t -= 1;
            if (HasBloomed(run, ThoughtId.F1)) t -= 1;
            foreach (var p in run.Promises)
                if (p.Type == PromiseType.P4WatchStage && !p.Resolved && p.DueWeek == run.Week) t -= 1;
            return Math.Max(0, t);
        }

        static int PerformanceStartTension(GameData d, RunState run)
        {
            int t = BaseTension(d, run) + (run.Cheer != null ? run.Cheer.TensionDelta : 0);
            return MathUtil.Clamp(t, 0, 5);
        }

        public static bool HasBloomed(RunState run, ThoughtId id)
        {
            foreach (var t in run.Thoughts) if (t.Id == id && t.Bloomed) return true;
            return false;
        }

        static List<Tag> GenerateFoci(GameData d, RunState run, BattleKind kind, int turns)
        {
            var list = new List<Tag>();
            if (kind == BattleKind.Audition)
            {
                JudgeDef j = d.Judges[0];
                foreach (var x in d.Judges) if (x.Id == run.JudgeId) j = x;
                Tag prev = Tag.None;
                for (int i = 0; i < turns; i++)
                {
                    var w = new List<double> { j.Song, j.Dance, j.Heart };
                    if (j.NoRepeat && prev != Tag.None) w[(int)prev - 1] = 0;
                    Tag t = (Tag)(run.Rng.PickWeighted(w) + 1);
                    list.Add(t);
                    prev = t;
                }
            }
            else
            {
                for (int i = 1; i <= turns; i++)
                {
                    List<double> w;
                    if (i <= 3) w = new List<double> { 0.5, 0.5, 0 };
                    else if (i <= 7) w = new List<double> { 1, 1, 1 };
                    else w = new List<double> { 0.25, 0.25, 0.5 };
                    list.Add((Tag)(run.Rng.PickWeighted(w) + 1));
                }
            }
            return list;
        }

        static void StartTurn(GameData d, RunState run, BattleState b)
        {
            var bal = d.Balance;
            b.Turn++;
            int carry = b.Turn == 1 ? 0 : Math.Min(b.Breath, bal.BreathCarryMax);
            int recover;
            if (b.IsPerformance) recover = Math.Max(1, bal.BreathRecover - b.Tension);
            else recover = run.Idol.Stamina < 20 ? bal.BreathRecoverUnwell : bal.BreathRecover;
            int bonus = b.NextTurnBreathBonus;
            if (b.Turn == 1 && run.Charms.Contains("O07")) bonus += 1;
            b.NextTurnBreathBonus = 0;
            b.Breath = MathUtil.Clamp(carry + recover + bonus, 0, bal.BreathMax);
            if (b.NextTurnTensionDelta != 0)
            {
                b.Tension = MathUtil.Clamp(b.Tension + b.NextTurnTensionDelta, 0, 5);
                b.NextTurnTensionDelta = 0;
            }
            b.KeepFlowThisTurn = false;
            Draw(run, b, bal.HandSize);
        }

        static void Draw(RunState run, BattleState b, int n)
        {
            for (int i = 0; i < n; i++)
            {
                if (b.DrawPile.Count == 0)
                {
                    if (b.Discard.Count == 0) return;
                    b.DrawPile.AddRange(b.Discard);
                    b.Discard.Clear();
                    run.Rng.Shuffle(b.DrawPile);
                }
                b.Hand.Add(b.DrawPile[b.DrawPile.Count - 1]);
                b.DrawPile.RemoveAt(b.DrawPile.Count - 1);
            }
        }

        public static int CardBase(CardDef c, bool upgraded)
        {
            return upgraded ? (int)Math.Ceiling(c.Base * 1.3) : c.Base;
        }

        /// <summary>手札の index のメニューを今使ったときの見込み（UIの表示とAIなしの自動プレイで共用）。</summary>
        public static PlayPreview Preview(GameData d, RunState run, BattleState b, int handIndex, bool ignoreFlow = false)
        {
            var p = new PlayPreview();
            if (b.Over || handIndex < 0 || handIndex >= b.Hand.Count) return p;
            var inst = b.Hand[handIndex];
            var c = d.Cards[inst.Id];
            p.Playable = c.Cost <= b.Breath;
            Evaluate(d, run, b, c, inst.Upgraded, ignoreFlow, out p.Score, out p.NewFlow, out p.UsedTag);
            p.BreaksFlow = b.Flow > 0 && p.NewFlow == 0;
            return p;
        }

        static void Evaluate(GameData d, RunState run, BattleState b, CardDef c, bool upgraded, bool ignoreFlow, out double score, out int newFlow, out Tag used)
        {
            var bal = d.Balance;
            // 流れ（25 3.2）
            if (c.Tags.Length == 0)
            {
                used = Tag.None;
                newFlow = 0;
            }
            else if (b.LastTag == Tag.None)
            {
                used = c.Tags[0];
                newFlow = b.Flow;
            }
            else
            {
                used = c.Tags[0];
                foreach (var t in c.Tags) if (t != b.LastTag) { used = t; break; }
                if (used != b.LastTag) newFlow = Math.Min(bal.FlowMax, b.Flow + 1);
                else if (c.Effect == "keep_flow" || b.KeepFlowThisTurn) newFlow = b.Flow;
                else newFlow = 0;
            }
            if (c.Effect == "flow_plus") newFlow = Math.Min(bal.FlowMax, newFlow + (int)c.EffectValue);
            if (c.Effect == "reset_flow") newFlow = 0;

            double val = CardBase(c, upgraded) + run.Idol.Get(c.ScaleStat) * c.ScaleRate;
            if (run.Charms.Contains("O01") && c.HasTag(Tag.Song)) val += d.Items["O01"].Value;
            if (run.Charms.Contains("O02") && c.HasTag(Tag.Dance)) val += d.Items["O02"].Value;
            if (run.Charms.Contains("O05") && newFlow >= 3) val += d.Items["O05"].Value;
            if (b.IsPerformance && newFlow >= 4 && HasBloomed(run, ThoughtId.F2)) val += 4;

            double mult = ignoreFlow ? 1.0 : 1.0 + bal.FlowStep * newFlow;
            Tag focus = b.CurrentFocus;
            if (focus != Tag.None && c.HasTag(focus)) mult *= bal.FocusMult;
            mult *= b.PendingMult;
            if (c.HasTag(Tag.Song)) mult *= b.PendingSongMult;
            if (b.FirstCardMult) mult *= 1.5;
            score = val * mult;
        }

        /// <summary>先読み用の複製（手札・山札のリストは新しく作る。カードの実体は共有）。</summary>
        public static BattleState Clone(BattleState b)
        {
            var c = (BattleState)b.MemberwiseCloneShallow();
            c.DrawPile = new List<CardInstance>(b.DrawPile);
            c.Hand = new List<CardInstance>(b.Hand);
            c.Discard = new List<CardInstance>(b.Discard);
            c.Foci = new List<Tag>(b.Foci);
            return c;
        }

        /// <summary>メニューを使う。息が足りないなどで使えなければ false。</summary>
        public static bool Play(GameData d, RunState run, BattleState b, int handIndex)
        {
            if (b.Over || handIndex < 0 || handIndex >= b.Hand.Count) return false;
            var inst = b.Hand[handIndex];
            var c = d.Cards[inst.Id];
            if (c.Cost > b.Breath) return false;

            double score; int newFlow; Tag used;
            Evaluate(d, run, b, c, inst.Upgraded, false, out score, out newFlow, out used);
            var bal = d.Balance;

            b.Breath -= c.Cost;
            b.BreathSpent += c.Cost;
            b.Score += score;
            b.Flow = newFlow;
            if (used != Tag.None) b.LastTag = used;
            b.PendingMult = 1.0;
            if (c.HasTag(Tag.Song)) b.PendingSongMult = 1.0;
            b.FirstCardMult = false;

            switch (c.Effect)
            {
                case "breath": b.Breath = Math.Min(bal.BreathMax, b.Breath + (int)c.EffectValue); break;
                case "tension_minus": if (b.IsPerformance) b.Tension = Math.Max(0, b.Tension - (int)c.EffectValue); break;
                case "next_mult": b.PendingMult = c.EffectValue; break;
            }

            if (b.Kind == BattleKind.Live)
            {
                double gain = c.Heat;
                if (c.HasTag(Tag.Heart))
                {
                    if (run.Charms.Contains("O06")) gain += d.Items["O06"].Value;
                    if (HasBloomed(run, ThoughtId.F3)) gain += 0.05;
                }
                if (gain > 0)
                {
                    gain *= (1.0 + run.Idol.Resonance / 200.0) * bal.HeatGainMult;
                    b.Heat = Math.Min(bal.HeatMax, b.Heat + gain);
                }
            }

            b.Hand.RemoveAt(handIndex);
            b.Discard.Add(inst);
            b.CardsPlayed++;
            return true;
        }

        /// <summary>差し入れを使う（息を使わない）。使えなければ false。</summary>
        public static bool UseSnack(GameData d, RunState run, BattleState b, int snackIndex)
        {
            if (b.Over || snackIndex < 0 || snackIndex >= run.Snacks.Count) return false;
            var it = d.Items[run.Snacks[snackIndex]];
            var bal = d.Balance;
            switch (it.Effect)
            {
                case "breath_plus":
                    b.Breath = Math.Min(bal.BreathMax, b.Breath + (int)it.Value); break;
                case "breath_next_plus_and_tension_minus":
                    b.NextTurnBreathBonus += (int)it.Value;
                    if (b.IsPerformance) b.Tension = Math.Max(0, b.Tension - 1);
                    break;
                case "breath_plus_and_keep_flow":
                    b.Breath = Math.Min(bal.BreathMax, b.Breath + (int)it.Value);
                    b.KeepFlowThisTurn = true;
                    break;
                case "next_tag_mult":
                    b.PendingSongMult = it.Value; break;
                case "heat_plus":
                    if (b.Kind != BattleKind.Live) return false;
                    b.Heat = Math.Min(bal.HeatMax, b.Heat + it.Value);
                    break;
                default: return false;
            }
            run.Snacks.RemoveAt(snackIndex);
            return true;
        }

        /// <summary>ターン終了。最終ターンなら Over になる。</summary>
        public static void EndTurn(GameData d, RunState run, BattleState b)
        {
            if (b.Over) return;
            foreach (var inst in b.Hand)
            {
                if (inst.Id == "X01") b.NextTurnBreathBonus -= 1; // 迷いを使わずに捨てた
                b.Discard.Add(inst);
            }
            b.Hand.Clear();
            if (b.Turn >= b.MaxTurns)
            {
                Finish(d, run, b);
                return;
            }
            StartTurn(d, run, b);
        }

        static void Finish(GameData d, RunState run, BattleState b)
        {
            b.Over = true;
            double total = b.Score;
            if (b.Kind == BattleKind.Live) total *= b.Heat;
            if (b.Kind == BattleKind.Studio && run.Idol.Stamina < 20 && run.Rng.Chance(0.3))
            {
                b.Interrupted = true;
                total *= 0.5;
            }
            b.FinalScore = MathUtil.RoundToInt(total);
        }

        /// <summary>スタジオ練習の目標点（3段階）。25 3.6。</summary>
        public static int[] StudioTargets(GameData d, RunState run, int week)
        {
            var bal = d.Balance;
            double f = 1.0;
            for (int w = 2; w <= week; w++) f *= w < 5 ? bal.StudioGrowthEarly : bal.StudioGrowthLate;
            if (HasBloomed(run, ThoughtId.F4)) f *= 0.9;
            var t = new int[bal.StudioTargets.Length];
            for (int i = 0; i < t.Length; i++) t[i] = MathUtil.RoundToInt(bal.StudioTargets[i] * f);
            return t;
        }

        public static int StudioStage(int[] targets, int score)
        {
            int stage = 0;
            for (int i = 0; i < targets.Length; i++) if (score >= targets[i]) stage = i + 1;
            return stage;
        }
    }
}
