using System;
using System.Collections.Generic;

namespace Bloom.Core
{
    /// <summary>メニューのタグ。None は「迷い」用。</summary>
    public enum Tag { None = 0, Song = 1, Dance = 2, Heart = 3 }

    /// <summary>能力。Sing=歌、Dance=踊り、Composure=度胸、Resonance=共鳴。</summary>
    public enum Stat { None = 0, Sing = 1, Dance = 2, Composure = 3, Resonance = 4 }

    /// <summary>心模様。数値が大きいほど良い。</summary>
    public enum Mood { Rain = 0, Cloudy = 1, Sunny = 2, Rainbow = 3 }

    public enum BattleKind { Studio = 0, Audition = 1, Live = 2 }

    /// <summary>平日枠。Audition/Live/Remedial は固定枠。</summary>
    public enum WeekdayAction { None = 0, Studio = 1, Class = 2, Job = 3, Audition = 4, Live = 5, Remedial = 6 }

    /// <summary>放課後枠。</summary>
    public enum AfterAction { None = 0, SideTrip = 1, SelfPractice = 2, Rest = 3, Clubroom = 4 }

    /// <summary>週末ノートの話題（22 2章）。</summary>
    public enum Topic { T1Worry = 1, T2Happy = 2, T3Frustrated = 3, T4Consult = 4, T5Chat = 5, T6Promise = 6 }

    /// <summary>意図ラベル（22 3章）。</summary>
    public enum Intent { I0 = 0, I1Encourage = 1, I2Empathize = 2, I3Advise = 3, I4Strict = 4, I5Promise = 5, I6Ask = 6, I7Chat = 7, I8Apologize = 8, I9Praise = 9 }

    public enum PromiseType { P1WatchPractice = 1, P2Rest = 2, P3Outing = 3, P4WatchStage = 4, P5NextTerm = 5 }

    public enum ThoughtId { F1 = 1, F2 = 2, F3 = 3, F4 = 4, F5 = 5, F6 = 6 }

    public enum ProposalReply { Accept = 0, Counter = 1, Decline = 2 }

    /// <summary>ラン全体の進行フェーズ。ホスト（Unity・CLI・シミュレータ）はこの値を見て次の操作を決める。</summary>
    public enum Phase
    {
        WeekStart = 0,      // 週のはじまり。提案があれば返事待ち
        Planning = 1,       // 平日枠・放課後枠の選択待ち
        Cheer = 2,          // 本番直前の「ひとこと」待ち
        Battle = 3,         // 練習・本番の操作中
        Reward = 4,         // 報酬選択（メニュー3枚から1枚／強化）
        AfterChoice = 5,    // 放課後の詳細選択（寄り道の場所・部室の整理）
        Weekend = 6,        // 週末ノート（面談）
        PromiseConfirm = 7, // 約束を手帳に書くかの確認
        TermEnd = 8,        // 学期評価
        Finished = 9
    }

    public enum Rank { Sprout = 0, Bud = 1, Bloom = 2, FullBloom = 3 }

    public static class Names
    {
        public static string Of(Tag t)
        {
            switch (t) { case Tag.Song: return "歌"; case Tag.Dance: return "踊り"; case Tag.Heart: return "心"; default: return "—"; }
        }
        public static string Of(Stat s)
        {
            switch (s) { case Stat.Sing: return "歌"; case Stat.Dance: return "踊り"; case Stat.Composure: return "度胸"; case Stat.Resonance: return "共鳴"; default: return "—"; }
        }
        public static string Of(Mood m)
        {
            switch (m) { case Mood.Rain: return "雨"; case Mood.Cloudy: return "薄曇り"; case Mood.Sunny: return "晴れ"; default: return "虹"; }
        }
        public static string Of(Rank r)
        {
            switch (r) { case Rank.Sprout: return "芽"; case Rank.Bud: return "蕾"; case Rank.Bloom: return "咲"; default: return "満開"; }
        }
        public static string Of(WeekdayAction a)
        {
            switch (a)
            {
                case WeekdayAction.Studio: return "スタジオ練習";
                case WeekdayAction.Class: return "授業";
                case WeekdayAction.Job: return "現場仕事";
                case WeekdayAction.Audition: return "ステージ審査";
                case WeekdayAction.Live: return "学期末ライブ";
                case WeekdayAction.Remedial: return "補習";
                default: return "—";
            }
        }
        public static string Of(AfterAction a)
        {
            switch (a)
            {
                case AfterAction.SideTrip: return "寄り道";
                case AfterAction.SelfPractice: return "自主練";
                case AfterAction.Rest: return "休養";
                case AfterAction.Clubroom: return "部室で過ごす";
                default: return "—";
            }
        }
        public static string Of(Topic t)
        {
            switch (t)
            {
                case Topic.T1Worry: return "悩み・不安";
                case Topic.T2Happy: return "うれしい報告";
                case Topic.T3Frustrated: return "悔しい報告";
                case Topic.T4Consult: return "相談";
                case Topic.T5Chat: return "雑談";
                default: return "約束の確認";
            }
        }
        public static string Of(Intent i)
        {
            switch (i)
            {
                case Intent.I1Encourage: return "励ます";
                case Intent.I2Empathize: return "共感する";
                case Intent.I3Advise: return "助言する";
                case Intent.I4Strict: return "厳しく言う";
                case Intent.I5Promise: return "約束する";
                case Intent.I6Ask: return "聞く";
                case Intent.I7Chat: return "雑談・冗談";
                case Intent.I8Apologize: return "謝る";
                case Intent.I9Praise: return "褒める";
                default: return "分類不能";
            }
        }
        public static string Of(ThoughtId f)
        {
            switch (f)
            {
                case ThoughtId.F1: return "ひとりじゃない";
                case ThoughtId.F2: return "もう一度、あの場所で";
                case ThoughtId.F3: return "届けたい人がいる";
                case ThoughtId.F4: return "自分で決めた";
                case ThoughtId.F5: return "叱られた日のこと";
                default: return "好きだから続けられる";
            }
        }
        public static string Of(PromiseType p)
        {
            switch (p)
            {
                case PromiseType.P1WatchPractice: return "次の練習を最後まで見る";
                case PromiseType.P2Rest: return "一週しっかり休む";
                case PromiseType.P3Outing: return "ライブが終わったら、クラスのみんなと商店街のかき氷を食べに行く";
                case PromiseType.P4WatchStage: return "本番を客席のいちばん後ろで見届ける";
                default: return "次の学期の目標を一緒に目指す";
            }
        }
    }

    internal static class MathUtil
    {
        public static int Clamp(int v, int lo, int hi) { return v < lo ? lo : (v > hi ? hi : v); }
        public static double Clamp(double v, double lo, double hi) { return v < lo ? lo : (v > hi ? hi : v); }
        public static int RoundToInt(double v) { return (int)Math.Round(v, MidpointRounding.AwayFromZero); }
        /// <summary>0 方向への切り捨てで半分にする（22 4.2）。</summary>
        public static int Half(int v) { return v / 2; }
    }

    public static class ListUtil
    {
        public static List<T> Copy<T>(IEnumerable<T> src) { return new List<T>(src); }
    }
}
