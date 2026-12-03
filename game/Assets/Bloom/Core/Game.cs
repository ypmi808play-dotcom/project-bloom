using System;
using System.Collections.Generic;
using System.Globalization;

namespace Bloom.Core
{
    /// <summary>
    /// 1学期（10週）の進行。ホスト（Unity・CLI・シミュレータ）は RunState.Phase を見て、
    /// そのフェーズで受け付ける操作だけを呼ぶ。不正な操作は InvalidOperationException。
    /// AI は数値を変えない（会話は意図ラベルを決めた後、ConversationRules の表で処理する）。
    /// </summary>
    public sealed class Game
    {
        public readonly GameData Data;
        public readonly RunState S;
        Balance Bal { get { return Data.Balance; } }

        public Game(GameData data, RunState state) { Data = data; S = state; }

        public static Game NewRun(GameData data, ulong seed)
        {
            var s = new RunState { Seed = seed };
            s.Rng = new Rng(seed);
            var ch = data.Character;
            s.Idol = new IdolState
            {
                Sing = ch.Sing, Dance = ch.Dance, Composure = ch.Composure, Resonance = ch.Resonance,
                Stamina = ch.Stamina, Trust = ch.Trust, Study = ch.Study, Mood = ch.Mood
            };
            s.StartIdol = new IdolState { Sing = ch.Sing, Dance = ch.Dance, Composure = ch.Composure, Resonance = ch.Resonance };
            foreach (var c in data.StarterCards()) s.Deck.Add(new CardInstance(c.Id));
            s.JudgeId = data.Judges[s.Rng.Next(data.Judges.Count)].Id;
            var g = new Game(data, s);
            g.Log("run_start", 0, "seed", seed.ToString(CultureInfo.InvariantCulture), "character", ch.Id);
            g.BeginWeek();
            return g;
        }

        // =====================================================================
        // イベントログ
        // =====================================================================

        public GameEvent Log(string kind, int importance, params string[] kv)
        {
            var e = new GameEvent { Seq = S.NextEventSeq++, Week = S.Week, Kind = kind, Importance = importance };
            for (int i = 0; i + 1 < kv.Length; i += 2) e.Data[kv[i]] = kv[i + 1];
            S.Events.Add(e);
            return e;
        }

        static string I(int v) { return v.ToString(CultureInfo.InvariantCulture); }

        void Require(Phase p)
        {
            if (S.Phase != p) throw new InvalidOperationException("phase is " + S.Phase + ", expected " + p);
        }

        // =====================================================================
        // 週のはじまり
        // =====================================================================

        void BeginWeek()
        {
            S.Current = new WeekRecord { Week = S.Week };
            S.Proposal = null;
            S.ProposalAnswered = false;
            S.Cheer = null;

            if (S.Week > 1) S.Idol.Study = MathUtil.Clamp(S.Idol.Study - 3, 0, 100);

            foreach (var t in S.Thoughts)
            {
                if (!t.Bloomed && t.BloomWeek == S.Week)
                {
                    t.Bloomed = true;
                    if (t.Id == ThoughtId.F5) S.Idol.Add(Stat.Composure, 15, Bal.StatMax);
                    Log("thought_bloomed", 8, "id", t.Id.ToString(), "name", Names.Of(t.Id));
                }
            }

            if (S.Week == Bal.StudyCheckWeek)
            {
                S.RemedialWeek9 = S.Idol.Study < Bal.StudyCheckLine;
                Log("study_check", S.RemedialWeek9 ? 4 : 1, "study", I(S.Idol.Study), "remedial", S.RemedialWeek9 ? "1" : "0");
            }
            if (S.Week == 4)
            {
                Log("audition_notice", 3, "judge", S.JudgeId);
            }

            S.JobCandidates = PickJobs();
            S.SideTripCandidates = new List<string>();
            S.Proposal = MakeProposal();
            if (S.Proposal != null)
            {
                S.Current.HadProposal = true;
                S.Current.ProposalAction = S.Proposal.Kind;
                Log("proposal", 2, "kind", S.Proposal.Kind);
            }
            Log("week_start", 0, "stamina", I(S.Idol.Stamina), "mood", S.Idol.Mood.ToString(), "trust", I(S.Idol.Trust), "study", I(S.Idol.Study));
            S.Phase = Phase.WeekStart;
        }

        List<string> PickJobs()
        {
            string[] pool;
            switch (S.Week)
            {
                case 2: pool = new[] { "J01", "J02" }; break;
                case 3: pool = new[] { "J01", "J02", "J03" }; break;
                case 4: pool = new[] { "J02", "J03" }; break;
                case 6: pool = new[] { "J03", "J04", "J05" }; break;
                case 7: pool = new[] { "J04", "J05" }; break;
                case 8: pool = new[] { "J01", "J04", "J05" }; break;
                case 9: pool = new[] { "J05" }; break;
                default: pool = new string[0]; break;
            }
            var list = new List<string>(pool);
            S.Rng.Shuffle(list);
            if (list.Count > 2) list.RemoveRange(2, list.Count - 2);
            list.Sort(StringComparer.Ordinal);
            return list;
        }

        Proposal MakeProposal()
        {
            int w = S.Week;
            if (w == 1 || w == 5 || w == 10) return null;
            if (S.History.Count > 0 && S.History[S.History.Count - 1].HadProposal) return null;
            var idol = S.Idol;
            Stat weaker = idol.Sing <= idol.Dance ? Stat.Sing : Stat.Dance;
            Proposal p = null;
            if (idol.Stamina < 40) p = new Proposal { Kind = "rest", After = AfterAction.Rest };
            else if (w == 4 && idol.Composure < 60) p = new Proposal { Kind = "studio_dress", Weekday = WeekdayAction.Studio, StudioFocus = weaker };
            else if (w == 3 || w == 8) p = new Proposal { Kind = "studio", Weekday = WeekdayAction.Studio, StudioFocus = weaker };
            else if (idol.Mood == Mood.Rain && !VisitedTrip("Y02")) p = new Proposal { Kind = "sidetrip_y02", After = AfterAction.SideTrip, SideTripId = "Y02" };
            else if (idol.Mood == Mood.Rain) p = new Proposal { Kind = "sidetrip", After = AfterAction.SideTrip };
            else if (idol.Study < 45 && !(w == 9 && S.RemedialWeek9)) p = new Proposal { Kind = "class", Weekday = WeekdayAction.Class };
            else if (S.JobCandidates.Contains("J02") || S.JobCandidates.Contains("J04"))
            {
                string job = S.JobCandidates.Contains("J04") ? "J04" : "J02";
                p = new Proposal { Kind = "job", Weekday = WeekdayAction.Job, SideTripId = job };
            }
            if (p == null) return null;
            if (w == 9 && S.RemedialWeek9 && p.Weekday != WeekdayAction.None) return null;
            p.Line = Content.ProposalLine(p.Kind);
            return p;
        }

        bool VisitedTrip(string id)
        {
            foreach (var h in S.History) if (h.SideTripId == id) return true;
            return false;
        }

        /// <summary>提案への返事（22 6章）。AIオフの「別案」は理由を添えた助言（I3）として扱う。</summary>
        public void AnswerProposal(ProposalReply reply)
        {
            Require(Phase.WeekStart);
            if (S.Proposal == null || S.ProposalAnswered) throw new InvalidOperationException("no proposal");
            S.ProposalAnswered = true;
            switch (reply)
            {
                case ProposalReply.Accept:
                    AddTrust(2);
                    S.Current.ProposalAccepted = true;
                    S.ProposalAccepts++;
                    break;
                case ProposalReply.Counter:
                    break;
                case ProposalReply.Decline:
                    AddTrust(-2);
                    S.Current.ProposalDeclined = true;
                    if (S.Idol.Trust < 30) S.RebellionWeek = S.Week + 1;
                    break;
            }
            Log("proposal_reply", 2, "kind", S.Proposal.Kind, "reply", reply.ToString());
            S.Phase = Phase.Planning;
        }

        /// <summary>提案がない週（または提案に答えた後）に計画へ進む。</summary>
        public void ProceedToPlanning()
        {
            Require(Phase.WeekStart);
            if (S.Proposal != null && !S.ProposalAnswered) throw new InvalidOperationException("answer the proposal first");
            S.Phase = Phase.Planning;
        }

        // =====================================================================
        // 計画
        // =====================================================================

        public WeekdayAction FixedWeekday()
        {
            if (S.Week == 1) return WeekdayAction.Studio;
            if (S.Week == 5) return WeekdayAction.Audition;
            if (S.Week == 10) return WeekdayAction.Live;
            if (S.Week == 9 && S.RemedialWeek9) return WeekdayAction.Remedial;
            return WeekdayAction.None;
        }

        public List<WeekdayAction> WeekdayOptions()
        {
            var f = FixedWeekday();
            if (f != WeekdayAction.None) return new List<WeekdayAction> { f };
            var list = new List<WeekdayAction> { WeekdayAction.Studio, WeekdayAction.Class };
            if (S.JobCandidates.Count > 0) list.Add(WeekdayAction.Job);
            return list;
        }

        public List<AfterAction> AfterOptions()
        {
            if (S.Week == Bal.Weeks) return new List<AfterAction>();
            return new List<AfterAction> { AfterAction.SideTrip, AfterAction.SelfPractice, AfterAction.Rest, AfterAction.Clubroom };
        }

        /// <summary>平日枠と放課後枠を決めて、週を始める。</summary>
        public void SubmitPlan(WeekPlan plan)
        {
            Require(Phase.Planning);
            if (!WeekdayOptions().Contains(plan.Weekday)) throw new ArgumentException("weekday not allowed: " + plan.Weekday);
            var afters = AfterOptions();
            if (afters.Count == 0) plan.After = AfterAction.None;
            else if (!afters.Contains(plan.After)) throw new ArgumentException("after-school not allowed: " + plan.After);
            if (plan.Weekday == WeekdayAction.Job && !S.JobCandidates.Contains(plan.JobId)) throw new ArgumentException("job not offered: " + plan.JobId);
            if (plan.StudioFocus != Stat.Sing && plan.StudioFocus != Stat.Dance) plan.StudioFocus = Stat.Sing;
            if (plan.SelfPracticeStat != Stat.Sing && plan.SelfPracticeStat != Stat.Dance) plan.SelfPracticeStat = Stat.Sing;

            S.Plan = plan;
            S.Current.Weekday = plan.Weekday;
            S.Current.After = plan.After;
            Log("plan", 0, "weekday", plan.Weekday.ToString(), "after", plan.After.ToString(), "job", plan.JobId, "focus", plan.StudioFocus.ToString());
            RunWeekday();
        }

        /// <summary>提案を受けて、その行動を選んだか（効果 +20%）。</summary>
        double ProposalBoost(WeekdayAction weekday, AfterAction after)
        {
            if (!S.Current.ProposalAccepted || S.Proposal == null) return 1.0;
            var p = S.Proposal;
            if (weekday != WeekdayAction.None && p.Weekday == weekday)
            {
                if (weekday == WeekdayAction.Job && p.SideTripId != S.Plan.JobId) return 1.0;
                return 1.2;
            }
            if (after != AfterAction.None && p.After == after) return 1.2;
            return 1.0;
        }

        double StaminaUseMult { get { return BattleEngine.HasBloomed(S, ThoughtId.F6) ? 0.8 : 1.0; } }

        void RunWeekday()
        {
            switch (S.Plan.Weekday)
            {
                case WeekdayAction.Studio:
                    S.Battle = BattleEngine.Create(Data, S, BattleKind.Studio);
                    Log("battle_start", 0, "kind", "Studio");
                    S.Phase = Phase.Battle;
                    return;
                case WeekdayAction.Audition:
                case WeekdayAction.Live:
                    S.Phase = Phase.Cheer;
                    return;
                case WeekdayAction.Class:
                {
                    AddStamina(-5);
                    double mult = (S.Charms.Contains("O08") ? 1.5 : 1.0) * ProposalBoost(WeekdayAction.Class, AfterAction.None);
                    int gain = MathUtil.RoundToInt(12 * mult);
                    S.Idol.Study = MathUtil.Clamp(S.Idol.Study + gain, 0, 100);
                    Log("class", 1, "study", I(gain));
                    S.Reward = MakeReward("class", true);
                    S.Phase = Phase.Reward;
                    return;
                }
                case WeekdayAction.Job:
                    DoJob(S.Plan.JobId);
                    StartAfterSchool();
                    return;
                case WeekdayAction.Remedial:
                    AddStamina(-5);
                    S.Idol.Study = MathUtil.Clamp(S.Idol.Study + 20, 0, 100);
                    Log("remedial", 3, "study", "20");
                    StartAfterSchool();
                    return;
            }
        }

        void DoJob(string id)
        {
            var j = Data.Jobs[id];
            double boost = ProposalBoost(WeekdayAction.Job, AfterAction.None) * Bal.JobGainMult;
            AddStamina(-MathUtil.RoundToInt(j.StaminaCost * StaminaUseMult));
            AddStatBoosted(Stat.Sing, j.Sing, boost);
            AddStatBoosted(Stat.Dance, j.Dance, boost);
            AddStatBoosted(Stat.Composure, j.Composure, boost);
            AddStatBoosted(Stat.Resonance, j.Resonance, boost);
            S.Idol.Study = MathUtil.Clamp(S.Idol.Study + j.Study, 0, 100);
            string reward = "";
            if (j.Reward == "snack") reward = GiveSnack(RandomSnackId());
            else if (j.Reward == "charm") reward = GiveCharm(RandomCharmId(""));
            else if (j.Reward.StartsWith("charm_pref:", StringComparison.Ordinal)) reward = GiveCharm(RandomCharmId(j.Reward.Substring(11)));
            S.Current.JobId = id;
            Log("job", j.Importance, "id", id, "name", j.Name, "reward", reward);
        }

        void AddStatBoosted(Stat s, int v, double boost)
        {
            if (v == 0) return;
            S.Idol.Add(s, MathUtil.RoundToInt(v * boost), Bal.StatMax);
        }

        string RandomSnackId()
        {
            var ids = new List<string> { "I01", "I02", "I03", "I04" };
            return S.Rng.Pick(ids);
        }

        string RandomCharmId(string preferred)
        {
            if (preferred.Length > 0 && !S.Charms.Contains(preferred)) return preferred;
            var ids = new List<string>();
            foreach (var it in Data.ItemList) if (it.IsCharm && !S.Charms.Contains(it.Id)) ids.Add(it.Id);
            return ids.Count == 0 ? "" : S.Rng.Pick(ids);
        }

        string GiveSnack(string id)
        {
            if (id.Length == 0 || S.Snacks.Count >= Bal.SnackMax) return "";
            S.Snacks.Add(id);
            return id;
        }

        string GiveCharm(string id)
        {
            if (id.Length == 0 || S.Charms.Count >= Bal.CharmMax) return "";
            S.Charms.Add(id);
            return id;
        }

        // =====================================================================
        // ひとこと・バトル
        // =====================================================================

        public int TensionBeforeCheer() { return BattleEngine.BaseTension(Data, S); }

        public List<ConversationChoice> CheerChoices()
        {
            var list = new List<ConversationChoice>();
            foreach (var i in ConversationRules.CheerIntents) list.Add(new ConversationChoice { Intent = i, Text = Content.CheerChoice(i) });
            return list;
        }

        /// <summary>本番直前のひとこと（意図で効果が決まる）。</summary>
        public CheerBonus Cheer(Intent intent)
        {
            Require(Phase.Cheer);
            var bonus = ConversationRules.Cheer(intent, TensionBeforeCheer(), S.Idol.Mood, S.Idol.Composure);
            if (bonus.MoodDelta != 0) AddMood(bonus.MoodDelta);
            S.Cheer = bonus;
            Log("cheer", 3, "intent", intent.ToString());
            var kind = S.Plan.Weekday == WeekdayAction.Live ? BattleKind.Live : BattleKind.Audition;
            S.Battle = BattleEngine.Create(Data, S, kind);
            Log("battle_start", 0, "kind", kind.ToString(), "tension", I(S.Battle.Tension));
            S.Phase = Phase.Battle;
            return bonus;
        }

        public PlayPreview Preview(int handIndex) { return BattleEngine.Preview(Data, S, S.Battle, handIndex); }

        public bool PlayCard(int handIndex)
        {
            Require(Phase.Battle);
            return BattleEngine.Play(Data, S, S.Battle, handIndex);
        }

        public bool UseSnack(int snackIndex)
        {
            Require(Phase.Battle);
            return BattleEngine.UseSnack(Data, S, S.Battle, snackIndex);
        }

        public void EndTurn()
        {
            Require(Phase.Battle);
            BattleEngine.EndTurn(Data, S, S.Battle);
            if (S.Battle.Over) FinishBattle();
        }

        void FinishBattle()
        {
            var b = S.Battle;
            S.CardsPlayed += b.CardsPlayed;
            S.BattleTurns += b.MaxTurns;
            S.ShrineTension = S.ShrineTension && !b.IsPerformance;
            switch (b.Kind)
            {
                case BattleKind.Studio: FinishStudio(b); break;
                case BattleKind.Audition: FinishAudition(b); break;
                case BattleKind.Live: FinishLive(b); break;
            }
        }

        void FinishStudio(BattleState b)
        {
            var targets = BattleEngine.StudioTargets(Data, S, S.Week);
            int stage = BattleEngine.StudioStage(targets, b.FinalScore);
            double eff = MoodEfficiency(S.Idol.Mood) * (S.Idol.Stamina >= 50 ? 1.0 : 0.8) * ProposalBoost(WeekdayAction.Studio, AfterAction.None);
            if (S.RebellionWeek == S.Week) eff *= 0.9;
            foreach (var p in S.Promises)
                if (p.Type == PromiseType.P1WatchPractice && !p.Resolved && p.DueWeek == S.Week) eff *= 1.1;
            Stat main = S.Plan.StudioFocus;
            Stat sub = main == Stat.Sing ? Stat.Dance : Stat.Sing;
            int mainGain = MathUtil.RoundToInt(Bal.StudioMainGain[stage] * eff);
            int subGain = MathUtil.RoundToInt(Bal.StudioSubGain[stage] * eff);
            S.Idol.Add(main, mainGain, Bal.StatMax);
            S.Idol.Add(sub, subGain, Bal.StatMax);
            int cost = 15 + MathUtil.Clamp((b.BreathSpent - 10) / 2, 0, 10);
            AddStamina(-MathUtil.RoundToInt(cost * StaminaUseMult));
            S.Current.StudioStage = stage;
            Log("studio", stage == 3 ? 5 : 1, "score", I(b.FinalScore), "stage", I(stage), "focus", main.ToString(),
                "main_gain", I(mainGain), "sub_gain", I(subGain), "interrupted", b.Interrupted ? "1" : "0");
            S.Reward = MakeReward("studio", false);
            S.Phase = Phase.Reward;
        }

        void FinishAudition(BattleState b)
        {
            bool passed = b.FinalScore >= Bal.AuditionPass;
            S.AuditionScore = b.FinalScore;
            S.Current.AuditionHeld = true;
            S.Current.AuditionPassed = passed;
            if (!passed) S.Idol.Add(Stat.Composure, 10, Bal.StatMax); // G-03: 悔しさで度胸が上がる
            AddStamina(-MathUtil.RoundToInt(15 * StaminaUseMult));
            Log("audition", 9, "score", I(b.FinalScore), "passed", passed ? "1" : "0", "judge", S.JudgeId);
            ResolvePerformancePromises();
            S.Reward = MakeReward("audition", false);
            S.Phase = Phase.Reward;
        }

        void FinishLive(BattleState b)
        {
            S.LiveScore = b.FinalScore;
            Rank r = LiveRank(b.FinalScore);
            Log("live", 10, "score", I(b.FinalScore), "heat", b.Heat.ToString("0.00", CultureInfo.InvariantCulture), "line", Content.LiveLine(r));
            ResolvePerformancePromises();
            S.Battle = null;
            EndOfWeekActions();
        }

        Rank LiveRank(int score)
        {
            if (score >= Bal.LiveFullBloom) return Rank.FullBloom;
            if (score >= Bal.LiveBloom) return Rank.Bloom;
            if (score >= Bal.LiveBud) return Rank.Bud;
            return Rank.Sprout;
        }

        void ResolvePerformancePromises()
        {
            foreach (var p in S.Promises)
                if (p.Type == PromiseType.P4WatchStage && !p.Resolved && p.DueWeek == S.Week)
                    ResolvePromise(p, true);
        }

        static double MoodEfficiency(Mood m)
        {
            switch (m) { case Mood.Rainbow: return 1.3; case Mood.Sunny: return 1.1; case Mood.Cloudy: return 1.0; default: return 0.8; }
        }

        // =====================================================================
        // 報酬
        // =====================================================================

        RewardOffer MakeReward(string source, bool allowUpgrade)
        {
            var offer = new RewardOffer { Source = source, AllowUpgrade = allowUpgrade };
            var pool = new List<CardDef>();
            var weights = new List<double>();
            foreach (var c in Data.CardList)
            {
                if (c.IsSpecial) continue;
                pool.Add(c);
                weights.Add(c.Rarity == "rare" ? 1 : (c.Rarity == "uncommon" ? 3 : 6));
            }
            while (offer.CardIds.Count < 3 && pool.Count > 0)
            {
                int i = S.Rng.PickWeighted(weights);
                offer.CardIds.Add(pool[i].Id);
                pool.RemoveAt(i);
                weights.RemoveAt(i);
            }
            return offer;
        }

        /// <summary>報酬のメニューを選ぶ。index = -1 で受け取らない。</summary>
        public void ChooseReward(int index)
        {
            Require(Phase.Reward);
            if (index >= 0)
            {
                if (index >= S.Reward.CardIds.Count) throw new ArgumentOutOfRangeException("index");
                if (S.Deck.Count >= Bal.DeckMax) throw new InvalidOperationException("deck is full");
                S.Deck.Add(new CardInstance(S.Reward.CardIds[index]));
                Log("card_added", 1, "id", S.Reward.CardIds[index], "source", S.Reward.Source);
            }
            AfterReward();
        }

        /// <summary>授業の報酬として、練習ノートのメニューを1枚強化する。</summary>
        public void UpgradeCard(int deckIndex)
        {
            Require(Phase.Reward);
            if (!S.Reward.AllowUpgrade) throw new InvalidOperationException("upgrade not allowed");
            if (deckIndex < 0 || deckIndex >= S.Deck.Count || S.Deck[deckIndex].Upgraded) throw new ArgumentOutOfRangeException("deckIndex");
            S.Deck[deckIndex].Upgraded = true;
            Log("card_upgraded", 1, "id", S.Deck[deckIndex].Id);
            AfterReward();
        }

        void AfterReward()
        {
            S.Reward = null;
            S.Battle = null;
            StartAfterSchool();
        }

        // =====================================================================
        // 放課後
        // =====================================================================

        void StartAfterSchool()
        {
            S.Battle = null;
            double boost = ProposalBoost(WeekdayAction.None, S.Plan.After);
            switch (S.Plan.After)
            {
                case AfterAction.None:
                    EndOfWeekActions();
                    return;
                case AfterAction.Rest:
                    AddStamina(MathUtil.RoundToInt(30 * boost));
                    Log("rest", 1);
                    EndOfWeekActions();
                    return;
                case AfterAction.SelfPractice:
                {
                    AddStamina(-MathUtil.RoundToInt(10 * StaminaUseMult));
                    if (S.Idol.Mood == Mood.Rain && S.Rng.Chance(0.5))
                    {
                        AddMood(-1);
                        S.Current.SelfPracticeFailed = true;
                        Log("self_practice", 3, "stat", S.Plan.SelfPracticeStat.ToString(), "failed", "1");
                    }
                    else
                    {
                        int g = MathUtil.RoundToInt(Bal.SelfPracticeGain * boost);
                        S.Idol.Add(S.Plan.SelfPracticeStat, g, Bal.StatMax);
                        Log("self_practice", 1, "stat", S.Plan.SelfPracticeStat.ToString(), "gain", I(g));
                    }
                    EndOfWeekActions();
                    return;
                }
                case AfterAction.SideTrip:
                {
                    var ids = new List<string>(Data.SideTrips.Keys);
                    ids.Sort(StringComparer.Ordinal);
                    S.Rng.Shuffle(ids);
                    var pick = new List<string> { ids[0], ids[1] };
                    if (S.Proposal != null && S.Current.ProposalAccepted && S.Proposal.SideTripId.StartsWith("Y", StringComparison.Ordinal)
                        && !pick.Contains(S.Proposal.SideTripId))
                        pick[1] = S.Proposal.SideTripId;
                    S.SideTripCandidates = pick;
                    S.Phase = Phase.AfterChoice;
                    return;
                }
                case AfterAction.Clubroom:
                    AddStamina(10);
                    S.Phase = Phase.AfterChoice;
                    return;
            }
        }

        public void ChooseSideTrip(string id)
        {
            Require(Phase.AfterChoice);
            if (S.Plan.After != AfterAction.SideTrip || !S.SideTripCandidates.Contains(id)) throw new ArgumentException("side trip not offered: " + id);
            var t = Data.SideTrips[id];
            double boost = ProposalBoost(WeekdayAction.None, AfterAction.SideTrip);
            AddStamina(5);
            AddMood(1);
            AddStatBoosted(Stat.Sing, t.Sing, boost);
            AddStatBoosted(Stat.Dance, t.Dance, boost);
            AddStatBoosted(Stat.Composure, t.Composure, boost);
            AddStatBoosted(Stat.Resonance, t.Resonance, boost);
            if (t.Study != 0) S.Idol.Study = MathUtil.Clamp(S.Idol.Study + MathUtil.RoundToInt(t.Study * boost), 0, 100);
            if (t.ShrineTension) S.ShrineTension = true;
            string snack = t.SnackId.Length > 0 ? GiveSnack(t.SnackId) : "";
            S.Current.SideTripId = id;
            Log("side_trip", 5, "id", id, "place", t.Place, "event", t.Event, "snack", snack);
            EndOfWeekActions();
        }

        /// <summary>部室で過ごす: 練習ノートから1枚外す（-1 で外さない）。</summary>
        public void ClubroomRemove(int deckIndex)
        {
            Require(Phase.AfterChoice);
            if (S.Plan.After != AfterAction.Clubroom) throw new InvalidOperationException("not clubroom");
            if (deckIndex >= 0)
            {
                if (deckIndex >= S.Deck.Count || S.Deck.Count <= Bal.DeckMin) throw new ArgumentOutOfRangeException("deckIndex");
                Log("card_removed", 1, "id", S.Deck[deckIndex].Id);
                S.Deck.RemoveAt(deckIndex);
            }
            else Log("clubroom", 1);
            EndOfWeekActions();
        }

        // =====================================================================
        // 週の終わり（価値観・約束）→ 週末ノート
        // =====================================================================

        void EndOfWeekActions()
        {
            if (S.Week < Bal.Weeks)
            {
                bool relaxed = S.Plan.After == AfterAction.Rest || S.Plan.After == AfterAction.SideTrip;
                S.ValueStrainWeeks = relaxed ? 0 : S.ValueStrainWeeks + 1;
                if (S.ValueStrainWeeks >= 2 && S.ValueStrainWeeks % 2 == 0)
                {
                    AddMood(-1);
                    Log("value_strain", 2, "weeks", I(S.ValueStrainWeeks));
                }
            }

            foreach (var p in S.Promises)
            {
                if (p.Resolved || p.DueWeek != S.Week) continue;
                switch (p.Type)
                {
                    case PromiseType.P1WatchPractice: ResolvePromise(p, S.Plan.Weekday == WeekdayAction.Studio); break;
                    case PromiseType.P2Rest: ResolvePromise(p, S.Plan.After == AfterAction.Rest); break;
                    case PromiseType.P3Outing: ResolvePromise(p, true); break;
                }
            }
            S.Promises.RemoveAll(p => p.Resolved);
            StartConversation();
        }

        void ResolvePromise(Promise p, bool kept)
        {
            p.Resolved = true;
            p.Kept = kept;
            if (kept)
            {
                switch (p.Type)
                {
                    case PromiseType.P1WatchPractice: AddTrust(3); break;
                    case PromiseType.P2Rest: AddTrust(3); AddStamina(10); break;
                    case PromiseType.P3Outing: AddTrust(4); break;
                }
                Log("promise_kept", p.Type == PromiseType.P3Outing ? 8 : 6, "type", p.Type.ToString(), "text", Names.Of(p.Type));
            }
            else
            {
                // V2「約束は守るもの」: 信頼の減少 ×1.5
                int loss = p.Type == PromiseType.P1WatchPractice ? 4 : 5;
                AddTrust(-MathUtil.RoundToInt(loss * 1.5));
                if (p.Type == PromiseType.P1WatchPractice || p.Type == PromiseType.P3Outing) AddMood(-1);
                Log("promise_broken", 6, "type", p.Type.ToString(), "text", Names.Of(p.Type));
            }
        }

        bool PromiseResolvedThisWeek(out bool anyBroken)
        {
            anyBroken = false;
            bool any = false;
            foreach (var e in S.Events)
            {
                if (e.Week != S.Week) continue;
                if (e.Kind == "promise_kept") any = true;
                if (e.Kind == "promise_broken") { any = true; anyBroken = true; }
            }
            return any;
        }

        Topic ChooseTopic()
        {
            var c = S.Current;
            bool broken;
            if (PromiseResolvedThisWeek(out broken)) return Topic.T6Promise;
            if (c.AuditionHeld) return c.AuditionPassed ? Topic.T2Happy : Topic.T3Frustrated;
            if (S.Idol.Mood == Mood.Rain || S.Week == 4 || S.Week == 9 || c.StudioStage == 0) return Topic.T1Worry;
            if (c.StudioStage == 3 || c.JobId.Length > 0) return Topic.T2Happy;
            if (c.SelfPracticeFailed) return Topic.T3Frustrated;
            if (c.ProposalDeclined || S.Idol.Stamina < 30) return Topic.T4Consult;
            return Topic.T5Chat;
        }

        void StartConversation()
        {
            var conv = new ConversationState();
            S.Conversation = conv;
            S.Phase = Phase.Weekend;
            if (S.Week == 1)
            {
                conv.Topic = Topic.T5Chat;
                conv.MaxExchanges = 1;
                conv.IdolLine = Content.FirstMeetingOpener;
                conv.Choices = new List<ConversationChoice>(Content.FirstMeetingChoices);
                S.Current.Topic = conv.Topic;
                return;
            }
            if (S.Week == Bal.Weeks)
            {
                conv.IsTermReflection = true;
                conv.Topic = S.LiveScore >= Bal.LiveBud ? Topic.T2Happy : Topic.T3Frustrated;
                conv.MaxExchanges = 2;
                conv.IdolLine = Content.ReflectionOpener;
            }
            else
            {
                conv.Topic = ChooseTopic();
                if (S.Current.AuditionHeld)
                    conv.IdolLine = S.Current.AuditionPassed ? Content.AuditionPassedOpener : Content.AuditionFailedOpener;
                else
                    conv.IdolLine = S.Rng.Pick(Content.Openers[conv.Topic]);
            }
            S.Current.Topic = conv.Topic;
            Log("conversation_start", 1, "topic", conv.Topic.ToString());
            conv.Choices = MakeChoices(conv);
        }

        List<ConversationChoice> MakeChoices(ConversationState conv)
        {
            var pool = new List<Intent>(Content.Choices[conv.Topic].Keys);
            if (conv.Topic == Topic.T6Promise)
            {
                bool broken;
                PromiseResolvedThisWeek(out broken);
                if (broken) { pool.Remove(Intent.I9Praise); }
                else { pool.Remove(Intent.I8Apologize); pool.Remove(Intent.I3Advise); }
            }
            // 同じ面談で使った意図は選択肢から外す（同じ言葉の繰り返しを避ける）
            foreach (var used in conv.Intents) pool.Remove(used);
            S.Rng.Shuffle(pool);

            var list = new List<ConversationChoice>();
            PromiseType promise;
            bool offerPromise = TryPromiseOption(conv, out promise);
            int n = offerPromise ? 2 : 3;
            for (int i = 0; i < pool.Count && list.Count < n; i++)
                list.Add(new ConversationChoice { Intent = pool[i], Text = Content.Choices[conv.Topic][pool[i]] });
            if (offerPromise)
                list.Add(new ConversationChoice { Intent = Intent.I5Promise, Text = Content.PromiseChoice(promise), Promise = promise });
            return list;
        }

        /// <summary>この往復で約束の選択肢を出すか、出すならどの約束か（22 7章）。</summary>
        bool TryPromiseOption(ConversationState conv, out PromiseType type)
        {
            type = PromiseType.P1WatchPractice;
            if (conv.Topic == Topic.T6Promise || conv.Intents.Contains(Intent.I5Promise)) return false;
            if (S.Promises.Count >= Bal.MaxPromises) return false;
            if (conv.IsTermReflection) { type = PromiseType.P5NextTerm; return conv.Exchange >= 1; }
            int w = S.Week;
            if (w == 4 || w == 9) type = PromiseType.P4WatchStage;
            else if (conv.Topic == Topic.T4Consult || S.Idol.Stamina < 40) type = PromiseType.P2Rest;
            else if (conv.Topic == Topic.T1Worry || conv.Topic == Topic.T3Frustrated) type = PromiseType.P1WatchPractice;
            else type = PromiseType.P3Outing;
            foreach (var p in S.Promises) if (p.Type == type) return false;
            // 約束は毎回は出さない: 2往復目以降、または悩みの話題で共感した後
            return conv.Exchange >= 1;
        }

        int PromiseDueWeek(PromiseType t)
        {
            switch (t)
            {
                case PromiseType.P4WatchStage: return S.Week < 5 ? 5 : 10;
                case PromiseType.P3Outing: return Bal.Weeks;
                case PromiseType.P5NextTerm: return Bal.Weeks + 1;
                default: return S.Week + 1;
            }
        }

        /// <summary>シミュレータ・UIのヒント用: 意図を選んだときの効果（上限適用後）。</summary>
        public ConvEffect PreviewIntent(Intent intent)
        {
            var conv = S.Conversation;
            if (conv == null) return new ConvEffect();
            return ConversationRules.ApplyCaps(Data, S, conv, ConversationRules.Compute(S, conv.Topic, intent));
        }

        /// <summary>
        /// 面談で応答する（AIオフ: 選択肢の index）。数値は意図ラベルと表だけで決まる。
        /// </summary>
        public string Answer(int choiceIndex)
        {
            Require(Phase.Weekend);
            var conv = S.Conversation;
            if (conv.Finished || choiceIndex < 0 || choiceIndex >= conv.Choices.Count) throw new ArgumentOutOfRangeException("choiceIndex");
            var choice = conv.Choices[choiceIndex];
            return ApplyIntent(choice.Intent, choice.Promise);
        }

        /// <summary>
        /// 意図ラベルで応答する（M4: 自由入力を分類器が判定した後、ゲーム側の検証を通った意図を渡す）。
        /// </summary>
        public string AnswerWithIntent(Intent intent, PromiseType promise)
        {
            Require(Phase.Weekend);
            if (S.Conversation.Finished) throw new InvalidOperationException("conversation finished");
            return ApplyIntent(intent, promise);
        }

        string ApplyIntent(Intent intent, PromiseType promise)
        {
            var conv = S.Conversation;
            string response;

            if (S.Week == 1 && conv.Exchange == 0)
            {
                // 核シナリオ①: 聞く（I6）で信頼 +3 と最初の記憶、他は +1
                bool asked = intent == Intent.I6Ask;
                AddTrust(asked ? 3 : 1);
                conv.TrustDelta += asked ? 3 : 1;
                response = (asked ? Content.FirstMeetingAsked : Content.FirstMeetingOther) + "　" + Content.FirstMeetingClose;
                Log("first_meeting", asked ? 8 : 6, "intent", intent.ToString(), "asked", asked ? "1" : "0");
                RecordIntent(intent);
            }
            else
            {
                var e = ConversationRules.ApplyCaps(Data, S, conv, ConversationRules.Compute(S, conv.Topic, intent));
                AddTrust(e.Trust);
                AddMood(e.Mood);
                if (e.Composure != 0) { S.Idol.Add(Stat.Composure, e.Composure, Bal.StatMax); if (e.Composure > 0) S.Idol.ConvComposureGain += e.Composure; }
                if (e.Resonance != 0) { S.Idol.Add(Stat.Resonance, e.Resonance, Bal.StatMax); if (e.Resonance > 0) S.Idol.ConvResonanceGain += e.Resonance; }
                conv.TrustDelta += e.Trust; conv.MoodDelta += e.Mood; conv.ComposureDelta += e.Composure; conv.ResonanceDelta += e.Resonance;
                Log("conversation_turn", 2, "topic", conv.Topic.ToString(), "intent", intent.ToString(),
                    "trust", I(e.Trust), "mood", I(e.Mood), "composure", I(e.Composure), "resonance", I(e.Resonance));
                RecordIntent(intent);
                response = Content.Response(conv.Topic, intent);

                if (intent == Intent.I5Promise && S.Promises.Count < Bal.MaxPromises)
                {
                    conv.PendingPromise = promise;
                    conv.HasPendingPromise = true;
                }
            }

            conv.LastResponse = response;
            conv.Exchange++;
            if (conv.HasPendingPromise)
            {
                S.Phase = Phase.PromiseConfirm;
                return response;
            }
            AdvanceConversation();
            return response;
        }

        void RecordIntent(Intent intent)
        {
            var conv = S.Conversation;
            conv.Intents.Add(intent);
            S.Current.ConversationIntents.Add(intent);
            if (intent == S.LastIntent) S.SameIntentStreak++;
            else { S.LastIntent = intent; S.SameIntentStreak = 1; }
            if (intent == Intent.I1Encourage) S.EncourageCount++;
        }

        /// <summary>「この約束を手帳に書きますか？」への返事。</summary>
        public void ConfirmPromise(bool write)
        {
            Require(Phase.PromiseConfirm);
            var conv = S.Conversation;
            if (write)
            {
                var p = new Promise { Type = conv.PendingPromise, MadeWeek = S.Week, DueWeek = PromiseDueWeek(conv.PendingPromise) };
                S.Promises.Add(p);
                if (conv.Intents.Contains(Intent.I2Empathize)) conv.PromiseMadeAfterEmpathy = true;
                if (p.Type == PromiseType.P5NextTerm) S.Carryover = "P5";
                Log("promise_made", 6, "type", p.Type.ToString(), "text", Names.Of(p.Type), "due", I(p.DueWeek));
            }
            conv.HasPendingPromise = false;
            S.Phase = Phase.Weekend;
            AdvanceConversation();
        }

        void AdvanceConversation()
        {
            var conv = S.Conversation;
            if (conv.Exchange >= conv.MaxExchanges)
            {
                conv.Finished = true;
                conv.Choices = new List<ConversationChoice>();
                if (conv.IsTermReflection) conv.LastResponse = conv.LastResponse + "　" + Content.ReflectionClose;
                CheckThoughts(conv);
                S.StrictLastWeek = conv.Intents.Contains(Intent.I4Strict);
                return;
            }
            conv.IdolLine = conv.LastResponse;
            conv.Choices = MakeChoices(conv);
        }

        void CheckThoughts(ConversationState conv)
        {
            if (S.Week >= Bal.Weeks) return;
            var it = conv.Intents;
            if (conv.Topic == Topic.T1Worry && conv.PromiseMadeAfterEmpathy) TryFormThought(ThoughtId.F1);
            if (conv.Topic == Topic.T3Frustrated && (it.Contains(Intent.I1Encourage) || it.Contains(Intent.I3Advise)) && S.Idol.Trust >= 40) TryFormThought(ThoughtId.F2);
            if ((S.Current.JobId == "J03" || S.Current.JobId == "J04") && it.Contains(Intent.I6Ask)) TryFormThought(ThoughtId.F3);
            if (S.ProposalAccepts >= 3 && conv.Topic == Topic.T4Consult && it.Exists(x => x != Intent.I3Advise)) TryFormThought(ThoughtId.F4);
            if (S.StrictLastWeek && (it.Contains(Intent.I8Apologize) || it.Contains(Intent.I2Empathize))) TryFormThought(ThoughtId.F5);
            if (conv.Topic == Topic.T5Chat && it.FindAll(x => x == Intent.I7Chat).Count >= 2 && S.Idol.Mood >= Mood.Sunny) TryFormThought(ThoughtId.F6);
        }

        void TryFormThought(ThoughtId id)
        {
            if (S.Thoughts.Count >= Bal.MaxThoughts) return;
            foreach (var t in S.Thoughts) if (t.Id == id) return;
            var th = new Thought { Id = id, FormedWeek = S.Week, BloomWeek = S.Week + Bal.ThoughtBloomWeeks };
            S.Thoughts.Add(th);
            Log("thought_formed", 7, "id", id.ToString(), "name", Names.Of(id), "bloom", I(th.BloomWeek));
        }

        /// <summary>面談を終えて次の週へ（第10週なら学期評価へ）。</summary>
        public void EndWeek()
        {
            Require(Phase.Weekend);
            if (!S.Conversation.Finished) throw new InvalidOperationException("conversation not finished");
            S.Conversation = null;
            S.History.Add(S.Current);
            if (S.Week >= Bal.Weeks)
            {
                EvaluateTerm();
                return;
            }
            S.Week++;
            BeginWeek();
        }

        // =====================================================================
        // 学期評価（25 6章）
        // =====================================================================

        void EvaluateTerm()
        {
            int live = Math.Max(0, S.LiveScore);
            int audition = Math.Max(0, S.AuditionScore);
            int growth = S.Idol.TotalStats - S.StartIdol.TotalStats;
            S.TermScore = MathUtil.RoundToInt(live + audition * 0.5 + growth * 2 + S.Idol.Trust * 3);
            Rank r = Rank.Sprout;
            if (live >= Bal.LiveBud) r = Rank.Bud;
            if (live >= Bal.LiveBloom && S.TermScore >= Bal.TermBloomScore) r = Rank.Bloom;
            if (live >= Bal.LiveFullBloom && S.TermScore >= Bal.TermFullBloomScore && S.Idol.Trust >= Bal.TermFullBloomTrust) r = Rank.FullBloom;
            S.FinalRank = r;
            Log("term_end", 10, "rank", r.ToString(), "term_score", I(S.TermScore), "live", I(live), "audition", I(audition), "growth", I(growth), "trust", I(S.Idol.Trust));
            S.Phase = Phase.TermEnd;
        }

        public void Finish()
        {
            Require(Phase.TermEnd);
            S.Phase = Phase.Finished;
        }

        // =====================================================================
        // 共通
        // =====================================================================

        void AddTrust(int v) { S.Idol.Trust = MathUtil.Clamp(S.Idol.Trust + v, 0, 100); }
        void AddStamina(int v) { S.Idol.Stamina = MathUtil.Clamp(S.Idol.Stamina + v, 0, 100); }
        void AddMood(int v) { S.Idol.Mood = (Mood)MathUtil.Clamp((int)S.Idol.Mood + v, (int)Mood.Rain, (int)Mood.Rainbow); }

        public int[] CurrentStudioTargets() { return BattleEngine.StudioTargets(Data, S, S.Week); }
    }
}
