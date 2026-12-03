using System.Collections.Generic;

namespace Bloom.Core
{
    // ここにあるクラスはすべて「セーブされる状態」。
    // public フィールドだけで構成し、JSON（System.Text.Json / Unity JsonUtility / Newtonsoft）でそのまま保存できる形にする。

    public sealed class CardInstance
    {
        public string Id = "";
        public bool Upgraded;
        /// <summary>バトル中だけ混ざる一時カード（迷い・ひらめき）。</summary>
        public bool Temporary;

        public CardInstance() { }
        public CardInstance(string id, bool upgraded = false, bool temporary = false) { Id = id; Upgraded = upgraded; Temporary = temporary; }
    }

    public sealed class IdolState
    {
        public int Sing, Dance, Composure, Resonance;
        public int Stamina, Trust, Study;
        public Mood Mood;

        /// <summary>会話による内面の上昇量（学期上限 +60、22 4.3）。</summary>
        public int ConvComposureGain, ConvResonanceGain;

        public int Get(Stat s)
        {
            switch (s)
            {
                case Stat.Sing: return Sing;
                case Stat.Dance: return Dance;
                case Stat.Composure: return Composure;
                case Stat.Resonance: return Resonance;
                default: return 0;
            }
        }

        public void Add(Stat s, int v, int max)
        {
            switch (s)
            {
                case Stat.Sing: Sing = MathUtil.Clamp(Sing + v, 0, max); break;
                case Stat.Dance: Dance = MathUtil.Clamp(Dance + v, 0, max); break;
                case Stat.Composure: Composure = MathUtil.Clamp(Composure + v, 0, max); break;
                case Stat.Resonance: Resonance = MathUtil.Clamp(Resonance + v, 0, max); break;
            }
        }

        public int TotalStats { get { return Sing + Dance + Composure + Resonance; } }
    }

    public sealed class Promise
    {
        public PromiseType Type;
        public int MadeWeek;
        /// <summary>期限の週。P3 は学期末（10）、P5 は次の学期（11 扱い）。</summary>
        public int DueWeek;
        public bool Resolved;
        public bool Kept;
    }

    public sealed class Thought
    {
        public ThoughtId Id;
        public int FormedWeek;
        public int BloomWeek;
        public bool Bloomed;
    }

    /// <summary>
    /// イベントログ（M3-3）。手帳・記憶・AIの会話文脈は、すべてこのログを唯一の事実源にする。
    /// </summary>
    public sealed class GameEvent
    {
        public int Seq;
        public int Week;
        public string Kind = "";
        /// <summary>0〜10。5以上が手帳（記憶）の候補。</summary>
        public int Importance;
        public Dictionary<string, string> Data = new Dictionary<string, string>();

        public string Get(string key) { string v; return Data.TryGetValue(key, out v) ? v : ""; }
    }

    /// <summary>週の計画。</summary>
    public sealed class WeekPlan
    {
        public WeekdayAction Weekday;
        public AfterAction After;
        /// <summary>スタジオ練習の重点（Sing/Dance）、自主練の能力（Sing/Dance）。</summary>
        public Stat StudioFocus = Stat.Sing;
        public Stat SelfPracticeStat = Stat.Sing;
        public string JobId = "";
    }

    /// <summary>週の中で起きたこと（話題の選択・価値観・約束判定に使う）。</summary>
    public sealed class WeekRecord
    {
        public int Week;
        public WeekdayAction Weekday;
        public AfterAction After;
        public string JobId = "";
        public string SideTripId = "";
        public int StudioStage = -1;      // スタジオ練習の到達段階（0〜3）。-1=練習なし
        public bool SelfPracticeFailed;
        public bool AuditionPassed;
        public bool AuditionHeld;
        public bool ProposalDeclined;
        public bool HadProposal;
        public string ProposalAction = "";
        public bool ProposalAccepted;
        public List<Intent> ConversationIntents = new List<Intent>();
        public Topic Topic = Topic.T5Chat;
    }

    /// <summary>週のはじめの提案（22 6章、30 2.3）。</summary>
    public sealed class Proposal
    {
        public string Kind = "";       // rest | studio | sidetrip | class | job | sidetrip_y02
        public string Line = "";
        public WeekdayAction Weekday;
        public AfterAction After;
        public Stat StudioFocus;
        public string SideTripId = "";
    }

    /// <summary>報酬の候補（メニュー3枚＋任意で強化）。</summary>
    public sealed class RewardOffer
    {
        public List<string> CardIds = new List<string>();
        public bool AllowUpgrade;
        public string Source = "";
    }

    /// <summary>面談の進行状態。</summary>
    public sealed class ConversationState
    {
        public Topic Topic;
        public int Exchange;          // 0〜2
        public int MaxExchanges = 3;
        public string IdolLine = "";
        public List<ConversationChoice> Choices = new List<ConversationChoice>();
        public List<Intent> Intents = new List<Intent>();
        public int TrustDelta, MoodDelta, ComposureDelta, ResonanceDelta;
        public bool PromiseMadeAfterEmpathy;
        public bool Finished;
        public bool IsTermReflection;
        /// <summary>約束の確認待ち。</summary>
        public PromiseType PendingPromise;
        public bool HasPendingPromise;
        public string LastResponse = "";
    }

    public sealed class ConversationChoice
    {
        public Intent Intent;
        public string Text = "";
        public PromiseType Promise;
    }

    /// <summary>本番直前の「ひとこと」の結果。</summary>
    public sealed class CheerBonus
    {
        public int TensionDelta;
        public double HeatDelta;
        public int FirstTurnBreath;
        public bool FirstCardMult;
        public int MoodDelta;
    }

    public sealed class RunState
    {
        public int Version = 1;
        public ulong Seed;
        public Rng Rng = new Rng();
        public int Week = 1;
        public Phase Phase = Phase.WeekStart;
        public IdolState Idol = new IdolState();
        public IdolState StartIdol = new IdolState();
        public List<CardInstance> Deck = new List<CardInstance>();
        public List<string> Charms = new List<string>();
        public List<string> Snacks = new List<string>();
        public List<Promise> Promises = new List<Promise>();
        public List<Thought> Thoughts = new List<Thought>();
        public List<GameEvent> Events = new List<GameEvent>();
        public int NextEventSeq = 1;

        public string JudgeId = "";
        public WeekPlan Plan = new WeekPlan();
        public WeekRecord Current = new WeekRecord();
        public List<WeekRecord> History = new List<WeekRecord>();
        public Proposal Proposal;              // null = 提案なし
        public bool ProposalAnswered;
        public List<string> JobCandidates = new List<string>();
        public List<string> SideTripCandidates = new List<string>();
        public RewardOffer Reward;             // null = 報酬なし
        public BattleState Battle;             // null = バトル外
        public ConversationState Conversation; // null = 面談外
        public CheerBonus Cheer;               // 直前の「ひとこと」の結果

        public bool RemedialWeek9;
        public bool ShrineTension;             // Y05 の効果（次の本番のみ）
        public int RebellionWeek;              // 断られて反発する週（練習効率 -10%）
        public int ProposalAccepts;
        public int ValueStrainWeeks;           // 休養も寄り道もない週の連続数（V1）
        public int EncourageCount;             // I1 を使った回数（V1: 3回目以降は価値観に反する）
        public Intent LastIntent;              // 同じ意図の連続（週をまたぐ）
        public int SameIntentStreak;
        public bool StrictLastWeek;            // 前週の面談で I4 を使った（F5）

        public int AuditionScore = -1;
        public int LiveScore = -1;
        public int CardsPlayed;
        /// <summary>練習・本番で過ごしたターン数の合計（シミュレータ指標「1ターンあたりの使用枚数」用）。</summary>
        public int BattleTurns;
        public int TermScore;
        public Rank FinalRank;
        public string Carryover = "";

        /// <summary>
        /// 記憶（M4-3）。セーブに含めるためここに置くが、規則は読まない（MemoryData.cs 参照）。
        /// 古いセーブでは null になりうる。Bloom.AI 側が必要なときに作る。
        /// </summary>
        public MemoryBook Memory = new MemoryBook();
    }
}
