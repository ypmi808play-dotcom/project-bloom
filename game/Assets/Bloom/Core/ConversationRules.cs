using System;
using System.Collections.Generic;

namespace Bloom.Core
{
    /// <summary>会話による数値の変化（信頼・心模様の段階・度胸・共鳴）。</summary>
    public struct ConvEffect
    {
        public int Trust, Mood, Composure, Resonance;
        public ConvEffect(int t, int m, int c, int r) { Trust = t; Mood = m; Composure = c; Resonance = r; }
    }

    /// <summary>
    /// 22_CONVERSATION_RULES 4章の表と補正。数値を変えるのはここだけ。
    /// 選択肢（AIオフ）も自由入力（AIあり、M4）も、意図ラベルを決めたあとは同じ関数で処理する。
    /// </summary>
    public static class ConversationRules
    {
        // [intent 1..9][topic 1..6] = {信頼, 心模様, 度胸, 共鳴}
        static readonly int[,,] Table = new int[10, 7, 4];

        static ConversationRules()
        {
            Set(Intent.I1Encourage, new[] { 3, 1, 2, 0 }, new[] { 2, 0, 1, 1 }, new[] { 3, 1, 3, 0 }, new[] { 1, 0, 1, 0 }, new[] { 1, 0, 0, 0 }, new[] { 1, 0, 0, 0 });
            Set(Intent.I2Empathize, new[] { 4, 1, 0, 2 }, new[] { 3, 1, 0, 2 }, new[] { 4, 1, 0, 3 }, new[] { 2, 0, 0, 1 }, new[] { 2, 0, 0, 2 }, new[] { 2, 0, 0, 1 });
            Set(Intent.I3Advise, new[] { 1, 0, 1, 0 }, new[] { 1, 0, 1, 0 }, new[] { 2, 0, 2, 0 }, new[] { 4, 1, 2, 0 }, new[] { 0, 0, 0, 0 }, new[] { 0, 0, 0, 0 });
            Set(Intent.I4Strict, new[] { -4, -1, 2, 0 }, new[] { -3, -1, 0, 0 }, new[] { -2, -1, 3, 0 }, new[] { -1, 0, 2, 0 }, new[] { -3, -1, 0, 0 }, new[] { -1, 0, 0, 0 });
            // I5 の T6 は約束の判定（7章）で処理するため 0
            Set(Intent.I5Promise, new[] { 2, 1, 1, 1 }, new[] { 2, 1, 0, 1 }, new[] { 2, 1, 2, 0 }, new[] { 2, 0, 1, 0 }, new[] { 2, 1, 0, 1 }, new[] { 0, 0, 0, 0 });
            Set(Intent.I6Ask, new[] { 2, 0, 0, 2 }, new[] { 2, 0, 0, 1 }, new[] { 2, 0, 0, 2 }, new[] { 3, 0, 0, 1 }, new[] { 1, 0, 0, 1 }, new[] { 1, 0, 0, 0 });
            Set(Intent.I7Chat, new[] { -1, 0, 0, 0 }, new[] { 1, 1, 0, 1 }, new[] { -2, -1, 0, 0 }, new[] { -1, 0, 0, 0 }, new[] { 2, 1, 0, 2 }, new[] { 0, 0, 0, 0 });
            // I8 の T6 は「約束を破った場合」の値
            Set(Intent.I8Apologize, new[] { 2, 0, 0, 0 }, new[] { 0, 0, 0, 0 }, new[] { 1, 0, 0, 0 }, new[] { 2, 1, 0, 0 }, new[] { 0, 0, 0, 0 }, new[] { 3, 1, 0, 0 });
            Set(Intent.I9Praise, new[] { 1, 1, 1, 0 }, new[] { 3, 1, 1, 1 }, new[] { -1, 0, 0, 0 }, new[] { 0, 0, 0, 0 }, new[] { 1, 0, 0, 0 }, new[] { 0, 0, 0, 0 });
        }

        static void Set(Intent i, params int[][] byTopic)
        {
            for (int t = 0; t < 6; t++)
                for (int k = 0; k < 4; k++)
                    Table[(int)i, t + 1, k] = byTopic[t][k];
        }

        public static ConvEffect Base(Topic topic, Intent intent)
        {
            if (intent == Intent.I0) return new ConvEffect();
            int i = (int)intent, t = (int)topic;
            return new ConvEffect(Table[i, t, 0], Table[i, t, 1], Table[i, t, 2], Table[i, t, 3]);
        }

        /// <summary>価値観に合う意図か（30 2.1、汐入 文）。</summary>
        public static bool MatchesValue(Topic topic, Intent intent)
        {
            if (intent == Intent.I3Advise || intent == Intent.I6Ask) return true;               // V1
            if (intent == Intent.I5Promise) return true;                                        // V2
            if (intent == Intent.I2Empathize && (topic == Topic.T1Worry || topic == Topic.T3Frustrated)) return true; // V3
            return false;
        }

        /// <summary>価値観に反する意図か。encourageCount は今回を含めた I1 の使用回数。</summary>
        public static bool AgainstValue(Topic topic, Intent intent, int encourageCount)
        {
            if (intent == Intent.I1Encourage && encourageCount >= 3) return true;              // V1
            if (intent == Intent.I7Chat && (topic == Topic.T1Worry || topic == Topic.T3Frustrated)) return true; // V3
            return false;
        }

        /// <summary>
        /// 補正込みの効果（上限の適用前）。22 4.2。
        /// </summary>
        public static ConvEffect Compute(RunState run, Topic topic, Intent intent)
        {
            var e = Base(topic, intent);
            if (intent == Intent.I0) return e;
            var idol = run.Idol;

            if (intent == Intent.I4Strict)
            {
                if (idol.Mood == Mood.Rain && e.Mood < 0) e.Mood = -2;
                if (idol.Trust >= 60)
                {
                    if (e.Trust < 0) e.Trust = MathUtil.Half(e.Trust);
                    if (e.Mood < 0) e.Mood = MathUtil.Half(e.Mood);
                    e.Composure += 1;
                }
            }
            if (idol.Trust < 30 && (intent == Intent.I1Encourage || intent == Intent.I9Praise))
                e = HalfAll(e);
            if (idol.Mood == Mood.Rain && intent == Intent.I2Empathize) e.Trust += 1;

            int streak = intent == run.LastIntent ? run.SameIntentStreak + 1 : 1;
            if (streak >= 3) e = HalfAll(e);

            int encourage = run.EncourageCount + (intent == Intent.I1Encourage ? 1 : 0);
            if (MatchesValue(topic, intent))
            {
                e.Trust += 1;
                // 内面の能力 +1: 表で伸びている方（同じなら、助言は度胸・それ以外は共鳴）
                bool toComposure = e.Composure > e.Resonance || (e.Composure == e.Resonance && intent == Intent.I3Advise);
                if (toComposure) e.Composure += 1; else e.Resonance += 1;
            }
            else if (AgainstValue(topic, intent, encourage))
            {
                e.Trust -= 1;
            }
            return e;
        }

        static ConvEffect HalfAll(ConvEffect e)
        {
            return new ConvEffect(MathUtil.Half(e.Trust), MathUtil.Half(e.Mood), MathUtil.Half(e.Composure), MathUtil.Half(e.Resonance));
        }

        /// <summary>1回の面談での上限（22 4.3）を適用し、実際に反映する量を返す。</summary>
        public static ConvEffect ApplyCaps(GameData d, RunState run, ConversationState conv, ConvEffect e)
        {
            var r = new ConvEffect();
            int tc = d.Balance.ConvTrustCap;
            r.Trust = MathUtil.Clamp(conv.TrustDelta + e.Trust, -tc, tc) - conv.TrustDelta;
            r.Mood = MathUtil.Clamp(conv.MoodDelta + e.Mood, -2, 2) - conv.MoodDelta;
            r.Composure = MathUtil.Clamp(conv.ComposureDelta + e.Composure, -6, 6) - conv.ComposureDelta;
            r.Resonance = MathUtil.Clamp(conv.ResonanceDelta + e.Resonance, -6, 6) - conv.ResonanceDelta;
            int cap = d.Balance.ConvInnerTermCap;
            if (r.Composure > 0) r.Composure = Math.Min(r.Composure, Math.Max(0, cap - run.Idol.ConvComposureGain));
            if (r.Resonance > 0) r.Resonance = Math.Min(r.Resonance, Math.Max(0, cap - run.Idol.ConvResonanceGain));
            return r;
        }

        /// <summary>ひとこと（22 8章）。選択肢は I1・I2・I3・I9・I7 の5つ。</summary>
        public static readonly Intent[] CheerIntents = { Intent.I1Encourage, Intent.I2Empathize, Intent.I3Advise, Intent.I9Praise, Intent.I7Chat };

        public static CheerBonus Cheer(Intent intent, int tension, Mood mood, int composure)
        {
            var c = new CheerBonus();
            int col = tension >= 2 ? 0 : (mood == Mood.Rain ? 2 : 1);
            switch (intent)
            {
                case Intent.I1Encourage:
                    if (col == 1) c.FirstTurnBreath = 1; else c.TensionDelta = -1;
                    break;
                case Intent.I2Empathize:
                    if (col == 0) { c.TensionDelta = -1; c.HeatDelta = 0.05; }
                    else if (col == 1) c.HeatDelta = 0.05;
                    else { c.TensionDelta = -1; c.MoodDelta = 1; }
                    break;
                case Intent.I3Advise:
                    if (col == 1) c.FirstCardMult = true;
                    break;
                case Intent.I4Strict:
                    if (col == 1) { if (composure >= 120) c.TensionDelta = -1; }
                    else { c.TensionDelta = 1; if (col == 2) c.MoodDelta = -1; }
                    break;
                case Intent.I9Praise:
                    if (col == 0) c.HeatDelta = 0.05; else if (col == 1) c.HeatDelta = 0.10;
                    break;
                case Intent.I7Chat:
                    if (col == 0) c.TensionDelta = -1; else if (col == 1) c.HeatDelta = 0.10;
                    break;
            }
            return c;
        }
    }
}
