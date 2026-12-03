using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Bloom.AI;
using Bloom.AI.Memory;
using Bloom.Core;

namespace Bloom.Sim
{
    /// <summary>
    /// コンソール版。Unity の画面ができるまでの、ルール確認用の遊べる原型。
    /// 各フェーズの開始時に saves/autosave.json へ自動保存する（中断再開、M3-6）。
    /// --ai demo で週末ノートと本番直前のひとことに自由入力が出る（M4-4/5。分類は開発用のキーワード判定、返事は定型文）。
    /// --delay ms で分類・返事に人工的な遅延を入れ、待ち表示（M4-7）を試せる。
    /// 実モデル（Ollama）の接続は系統B（50 6章）で追加する。
    /// </summary>
    public sealed class ConsolePlay
    {
        readonly GameData data;
        string savePath;
        readonly string root;
        Game g;
        ConversationDriver driver;   // null = AIオフ
        string lastReply;            // 自由入力・AI の返事（Game の定型文の代わりに表示する）
        bool lastTurnAbandoned;      // 直前の往復を「選択肢で答える」・上限で打ち切った

        public ConsolePlay(GameData data, string root)
        {
            this.data = data;
            this.root = root;
            savePath = Path.Combine(root, "saves", "autosave.json");
        }

        void SetupAi(string mode, Dictionary<string, string> opts)
        {
            driver = null;
            if (mode != "demo" && mode != "ollama") return;
            string dir = Path.Combine(root, "data", "prompts");
            ILlmProvider llm;
            string dv;
            if (mode == "ollama")
            {
                // 方式A（D-010）: 手元の Ollama に接続する。モデルのダウンロードはしない。
                string host, model;
                opts.TryGetValue("host", out host);
                opts.TryGetValue("model", out model);
                var ollama = new OllamaProvider(host == "1" ? null : host, model == "1" ? null : model);
                Say("（AI: " + ollama.Host + " の " + ollama.Model + " に接続しています……）");
                if (Await(ollama.ConnectAsync(CancellationToken.None)))
                {
                    Say("（AI に接続しました。モデルを読み込んでいます……）");
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    Say(Await(ollama.WarmUpAsync(CancellationToken.None))
                        ? "（読み込みました: " + (sw.ElapsedMilliseconds / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + " 秒）"
                        : "（読み込みに失敗しました: " + ollama.LastError + "。最初の会話で再挑戦します）");
                }
                else
                    Say("（AI に接続できませんでした: " + ollama.LastError + "。選択肢で遊びます）");
                llm = ollama;
            }
            else
            {
                var demo = new DemoProvider();
                if (opts.TryGetValue("delay", out dv) && dv != "1")
                {
                    demo.DelayMs = int.Parse(dv, CultureInfo.InvariantCulture);
                    Say("（開発用: AI の応答に " + demo.DelayMs + " ミリ秒の遅延を入れます）");
                }
                llm = demo;
            }
            var pipeline = new ConversationPipeline(llm,
                File.ReadAllText(Path.Combine(dir, "intent_classifier_v2.txt"), Encoding.UTF8),
                File.ReadAllText(Path.Combine(dir, "intent_classifier_v1.schema.json"), Encoding.UTF8));
            var store = new RunMemoryStore(g.S).WithKnownEntities(MemoryRules.KnownEntities(data));
            var removed = store.Sanitize();
            if (removed.Count > 0) Say("（記憶の検査で " + removed.Count + " 件を取り除き、出来事から作り直しました）");
            driver = new ConversationDriver(g, pipeline, store, File.ReadAllText(Path.Combine(dir, "reply_v3.txt"), Encoding.UTF8));
            driver.SyncMemory();
            if (mode == "ollama")
            {
                // M4-6: 手帳・振り返りの文を AI で書き直す（検査に通らなければ定型文のまま）
                driver.Notebook = new NotebookWriter(llm,
                    File.ReadAllText(Path.Combine(dir, "notebook_v2.txt"), Encoding.UTF8),
                    File.ReadAllText(Path.Combine(dir, "reflection_v2.txt"), Encoding.UTF8)) { TermWeeks = data.Balance.Weeks };
            }
            string v;
            if (opts.ContainsKey("stream"))
            {
                driver.StreamingMode = true;
                Say("（配信モード: 返事の検査を厳しくし、あなたの言葉を返事の依頼に入れません）");
            }
            if (opts.TryGetValue("log", out v))
            {
                var log = new JsonlConversationLog(v == "1" ? Path.Combine(root, "logs") : v);
                driver.Log = log;
                Say("（会話ログ: " + log.Directory + " に保存します。x で削除できます）");
            }
        }

        public int Run(Dictionary<string, string> opts)
        {
            string v;
            if (opts.TryGetValue("save", out v) && v != "1") savePath = v;   // 自動保存先を変える（試験用）
            if (opts.TryGetValue("load", out v))
            {
                g = new Game(data, SaveIo.Load(v == "1" ? savePath : v));
                Say("セーブデータを読み込みました（第" + g.S.Week + "週）。");
            }
            else
            {
                ulong seed = opts.TryGetValue("seed", out v) ? ulong.Parse(v, CultureInfo.InvariantCulture) : (ulong)DateTime.Now.Ticks;
                g = Game.NewRun(data, seed);
                string aiName = opts.TryGetValue("ai", out v) ? v : "off";
                Say("『ブルームノート』（仮） — コンソール版・" + (aiName == "demo" ? "自由入力（開発用の簡易分類）" : aiName == "ollama" ? "自由入力（Ollama）" : "AIオフ"));
                Say("担当: " + data.Character.Name + "　シード: " + seed);
                Say("どの画面でも q で中断（自動保存済み）、n で手帳、s で状態を表示します。");
            }

            string aiMode;
            SetupAi(opts.TryGetValue("ai", out aiMode) ? aiMode : "off", opts);

            Phase last = (Phase)(-1);
            while (g.S.Phase != Phase.Finished)
            {
                if (g.S.Phase != last) { SaveIo.Save(savePath, g.S); last = g.S.Phase; }
                try
                {
                    if (!StepPhase()) { Say("中断しました。続きは: dotnet run --project tools/sim/Bloom.Sim -- play --load"); return 0; }
                }
                catch (ArgumentException e) { Say("その操作はできません: " + e.Message); }
                catch (InvalidOperationException e) { Say("その操作はできません: " + e.Message); }
            }
            Say("おつかれさまでした。");
            return 0;
        }

        bool StepPhase()
        {
            var s = g.S;
            switch (s.Phase)
            {
                case Phase.WeekStart: return WeekStart();
                case Phase.Planning: return Planning();
                case Phase.Cheer: return CheerScreen();
                case Phase.Battle: return BattleScreen();
                case Phase.Reward: return RewardScreen();
                case Phase.AfterChoice: return AfterChoice();
                case Phase.Weekend: return Weekend();
                case Phase.PromiseConfirm: return PromiseConfirm();
                case Phase.TermEnd: return TermEnd();
            }
            return true;
        }

        // ---------------------------------------------------------------

        bool WeekStart()
        {
            var s = g.S;
            Line();
            string special = s.Week == 5 ? "【ステージ審査】" : (s.Week == 10 ? "【学期末ライブ】" : "");
            Say("■ 第" + s.Week + "週 " + special);
            ShowStatus();
            if (s.Week == 4)
            {
                foreach (var j in data.Judges) if (j.Id == s.JudgeId) Say("審査の告知: 担当は" + j.Name + "。「" + j.Line + "」");
            }
            foreach (var e in s.Events) if (e.Week == s.Week && e.Kind == "thought_bloomed") Say("想いが開花した: 「" + e.Get("name") + "」");
            if (s.Week == 8 && s.RemedialWeek9) Say("学業チェック: 学業が足りないため、第9週の平日は補習になります。");
            if (s.Week >= 2) ShowReflection(s.Week - 1);

            if (s.Proposal != null && !s.ProposalAnswered)
            {
                Say("文:「" + s.Proposal.Line + "」");
                int c = Ask(new[] { "受ける", "別案を出す（理由を添える）", "断る" });
                if (c < 0) return false;
                g.AnswerProposal((ProposalReply)c);
            }
            else
            {
                if (!Pause()) return false;
                g.ProceedToPlanning();
            }
            return true;
        }

        bool Planning()
        {
            var s = g.S;
            var plan = new WeekPlan();
            var wd = g.WeekdayOptions();
            if (wd.Count == 1) { plan.Weekday = wd[0]; Say("平日: " + Names.Of(wd[0]) + "（固定）"); }
            else
            {
                Say("平日枠を選んでください");
                var labels = new List<string>();
                foreach (var a in wd) labels.Add(Names.Of(a) + Hint(a));
                int c = Ask(labels.ToArray());
                if (c < 0) return false;
                plan.Weekday = wd[c];
            }
            if (plan.Weekday == WeekdayAction.Studio)
            {
                var t = g.CurrentStudioTargets();
                Say("重点を選んでください（目標点 " + t[0] + " / " + t[1] + " / " + t[2] + "）");
                int c = Ask(new[] { "歌（いま " + s.Idol.Sing + "）", "踊り（いま " + s.Idol.Dance + "）" });
                if (c < 0) return false;
                plan.StudioFocus = c == 0 ? Stat.Sing : Stat.Dance;
            }
            if (plan.Weekday == WeekdayAction.Job)
            {
                var labels = new List<string>();
                foreach (var id in s.JobCandidates)
                {
                    var j = data.Jobs[id];
                    labels.Add(j.Name + "（" + JobText(j) + "）");
                }
                int c = Ask(labels.ToArray());
                if (c < 0) return false;
                plan.JobId = s.JobCandidates[c];
            }
            var af = g.AfterOptions();
            if (af.Count > 0)
            {
                Say("放課後枠を選んでください");
                var labels = new List<string>();
                foreach (var a in af) labels.Add(Names.Of(a) + Hint(a));
                int c = Ask(labels.ToArray());
                if (c < 0) return false;
                plan.After = af[c];
                if (plan.After == AfterAction.SelfPractice)
                {
                    int c2 = Ask(new[] { "歌を自主練", "踊りを自主練" });
                    if (c2 < 0) return false;
                    plan.SelfPracticeStat = c2 == 0 ? Stat.Sing : Stat.Dance;
                }
            }
            g.SubmitPlan(plan);
            return true;
        }

        static string Hint(WeekdayAction a)
        {
            switch (a)
            {
                case WeekdayAction.Studio: return "　…能力が大きく伸びる。体調 -15〜-25";
                case WeekdayAction.Class: return "　…学業 +12、メニュー獲得 or 強化。体調 -5";
                case WeekdayAction.Job: return "　…度胸・共鳴が伸びる、持ち物がもらえる。体調 -10";
                default: return "";
            }
        }

        static string Hint(AfterAction a)
        {
            switch (a)
            {
                case AfterAction.SideTrip: return "　…心模様が良くなる、小さな出来事。体調 +5";
                case AfterAction.SelfPractice: return "　…歌か踊り +3。体調 -10（雨だと失敗することも）";
                case AfterAction.Rest: return "　…体調 +30";
                case AfterAction.Clubroom: return "　…練習ノートから1枚外せる。体調 +10";
                default: return "";
            }
        }

        static string JobText(JobDef j)
        {
            var p = new List<string>();
            if (j.Sing > 0) p.Add("歌+" + j.Sing);
            if (j.Dance > 0) p.Add("踊り+" + j.Dance);
            if (j.Composure > 0) p.Add("度胸+" + j.Composure);
            if (j.Resonance > 0) p.Add("共鳴+" + j.Resonance);
            p.Add("体調-" + j.StaminaCost);
            return string.Join(" ", p);
        }

        bool CheerScreen()
        {
            Line();
            Say("— 舞台袖 —　緊張 " + Dots(g.TensionBeforeCheer(), 5));
            Say("文:「" + Content.CheerOpener + "」");
            Say("ひとこと、声をかけてください");
            var ch = g.CheerChoices();
            var labels = new List<string>();
            foreach (var c in ch) labels.Add(c.Text);
            bool free = driver != null && driver.AiAvailable;
            if (free) labels.Add("（自分の言葉で声をかける）");
            int k = Ask(labels.ToArray());
            if (k < 0) return false;
            if (free && k == ch.Count)
            {
                string text = ReadFree();
                if (text == null) return false;
                if (text.Length == 0) return true;   // 何も書かなければ、もう一度この画面
                var o = Turn(ct => driver.SubmitCheerTextAsync(text, ct));
                if (o.Kind == TurnKind.NeedsClarify) o = Clarify(o);
                if (o == null) return false;
                if (o.Kind == TurnKind.UseChoices)
                {
                    Say(!driver.AiAvailable ? "（AI との接続が切れたので、選択肢で続けます）" : lastTurnAbandoned ? "（選択肢から選んでください）" : "（うまく受け取れませんでした。選択肢から選んでください）");
                    int k2 = Ask(labels.GetRange(0, ch.Count).ToArray());
                    if (k2 < 0) return false;
                    ShowCheerBonus(g.Cheer(ch[k2].Intent));
                    return true;
                }
                if (o.PersonalInfoMasked) Say("（個人情報らしき部分は伏せて扱いました。ノートには書かないでね）");
                Say("文:「" + o.Reply + "」");
                ShowCheerBonus(o.Cheer);
                return true;
            }
            ShowCheerBonus(g.Cheer(ch[k].Intent));
            return true;
        }

        void ShowCheerBonus(CheerBonus bonus)
        {
            var fx = new List<string>();
            if (bonus.TensionDelta != 0) fx.Add("緊張 " + Signed(bonus.TensionDelta));
            if (bonus.HeatDelta != 0) fx.Add("熱量 +" + bonus.HeatDelta.ToString("0.00", CultureInfo.InvariantCulture));
            if (bonus.FirstTurnBreath != 0) fx.Add("1ターン目の息 +" + bonus.FirstTurnBreath);
            if (bonus.FirstCardMult) fx.Add("最初のメニュー x1.5");
            if (bonus.MoodDelta != 0) fx.Add("心模様 " + Signed(bonus.MoodDelta));
            Say(fx.Count > 0 ? "（" + string.Join("、", fx) + "）" : "（特に変化はなかった）");
        }

        bool BattleScreen()
        {
            var s = g.S;
            var b = s.Battle;
            Line();
            string title = b.Kind == BattleKind.Studio ? "スタジオ練習" : (b.Kind == BattleKind.Audition ? "ステージ審査" : "学期末ライブ");
            string goal;
            if (b.Kind == BattleKind.Studio) { var t = g.CurrentStudioTargets(); goal = "目標 " + t[0] + "/" + t[1] + "/" + t[2]; }
            else if (b.Kind == BattleKind.Audition) goal = "合格 " + data.Balance.AuditionPass;
            else goal = "蕾 " + data.Balance.LiveBud + " / 咲 " + data.Balance.LiveBloom + " / 満開 " + data.Balance.LiveFullBloom;
            Say(title + "　ターン " + b.Turn + "/" + b.MaxTurns + "　得点 " + Math.Round(b.Score) + "（" + goal + "）");
            var info = "息 " + Dots(b.Breath, 5) + "　流れ " + b.Flow + "（直前: " + Names.Of(b.LastTag) + "）";
            if (b.IsPerformance) info += "　注目 " + Names.Of(b.CurrentFocus) + "（次: " + Names.Of(b.NextFocus) + "）　緊張 " + Dots(b.Tension, 5);
            if (b.Kind == BattleKind.Live) info += "　熱量 x" + b.Heat.ToString("0.00", CultureInfo.InvariantCulture);
            Say(info);
            for (int i = 0; i < b.Hand.Count; i++)
            {
                var inst = b.Hand[i];
                var c = data.Cards[inst.Id];
                var pv = g.Preview(i);
                string tags = string.Join("・", Array.ConvertAll(c.Tags, x => Names.Of(x)));
                Say("  " + (i + 1) + ") [" + tags + " 息" + c.Cost + "] " + c.Name + (inst.Upgraded ? "+" : "") +
                    "　見込み " + Math.Round(pv.Score) + (pv.BreaksFlow ? "（流れ→0）" : "") + (pv.Playable ? "" : "（息が足りない）") +
                    (c.Text.Length > 0 ? "　" + c.Text : ""));
            }
            if (s.Snacks.Count > 0)
            {
                var sn = new List<string>();
                for (int i = 0; i < s.Snacks.Count; i++) sn.Add("i" + (i + 1) + ") " + data.Items[s.Snacks[i]].Name);
                Say("  差し入れ: " + string.Join("　", sn));
            }
            Say("  番号でメニューを使う、i番号で差し入れ、e でターン終了、d で山札と捨て札");
            string input = Prompt();
            if (input == null || input == "q") return false;
            if (input == "e" || input == "") { g.EndTurn(); if (b.Over) ShowBattleResult(b); return true; }
            if (input == "d") { Say("山札 " + b.DrawPile.Count + " 枚 / 捨て札 " + b.Discard.Count + " 枚"); return true; }
            if (Common(input)) return true;
            int n;
            if (input.StartsWith("i", StringComparison.Ordinal) && int.TryParse(input.Substring(1), out n))
            {
                if (!g.UseSnack(n - 1)) Say("今は使えません。");
                return true;
            }
            if (int.TryParse(input, out n))
            {
                if (!g.PlayCard(n - 1)) Say("使えません（息が足りないか、番号が違います）。");
            }
            return true;
        }

        void ShowBattleResult(BattleState b)
        {
            var s = g.S;
            Line();
            switch (b.Kind)
            {
                case BattleKind.Studio:
                    var e = LastEvent("studio");
                    string[] stageName = { "目標に届かず", "段階1", "段階2", "Perfect" };
                    Say("練習の結果: " + b.FinalScore + " 点　" + stageName[int.Parse(e.Get("stage"), CultureInfo.InvariantCulture)] +
                        (b.Interrupted ? "（不調で中断、得点半減）" : ""));
                    Say("能力: " + Names.Of(s.Plan.StudioFocus) + " +" + e.Get("main_gain") + "、もう一方 +" + e.Get("sub_gain"));
                    break;
                case BattleKind.Audition:
                    Say("ステージ審査: " + b.FinalScore + " 点 — " + (b.FinalScore >= data.Balance.AuditionPass ? "合格！" : "不合格。悔しさが度胸になった（度胸 +10）"));
                    break;
                case BattleKind.Live:
                    Say("学期末ライブ: " + b.FinalScore + " 点（合計 " + Math.Round(b.Score) + " × 熱量 " + b.Heat.ToString("0.00", CultureInfo.InvariantCulture) + "）");
                    break;
            }
        }

        GameEvent LastEvent(string kind)
        {
            for (int i = g.S.Events.Count - 1; i >= 0; i--) if (g.S.Events[i].Kind == kind) return g.S.Events[i];
            return new GameEvent();
        }

        bool RewardScreen()
        {
            var s = g.S;
            var r = s.Reward;
            Say("報酬: 練習ノートに加えるメニューを選んでください（いま " + s.Deck.Count + "/" + data.Balance.DeckMax + " 枚）");
            var labels = new List<string>();
            foreach (var id in r.CardIds) labels.Add(CardLine(data.Cards[id], false));
            if (r.AllowUpgrade) labels.Add("代わりに、手持ちのメニューを1枚強化する（基礎点 +30%）");
            labels.Add("受け取らない");
            int c = Ask(labels.ToArray());
            if (c < 0) return false;
            if (c < r.CardIds.Count) g.ChooseReward(c);
            else if (r.AllowUpgrade && c == r.CardIds.Count)
            {
                var deck = new List<string>();
                foreach (var inst in s.Deck) deck.Add(CardLine(data.Cards[inst.Id], inst.Upgraded));
                Say("強化するメニュー");
                int d = Ask(deck.ToArray());
                if (d < 0) return false;
                g.UpgradeCard(d);
            }
            else g.ChooseReward(-1);
            return true;
        }

        static string CardLine(CardDef c, bool up)
        {
            string tags = string.Join("・", Array.ConvertAll(c.Tags, x => Names.Of(x)));
            return "[" + tags + " 息" + c.Cost + " 基礎" + BattleEngine.CardBase(c, up) + "] " + c.Name + (up ? "+" : "") + (c.Text.Length > 0 ? "　" + c.Text : "");
        }

        bool AfterChoice()
        {
            var s = g.S;
            if (s.Plan.After == AfterAction.SideTrip)
            {
                Say("寄り道の場所を選んでください");
                var labels = new List<string>();
                foreach (var id in s.SideTripCandidates) labels.Add(data.SideTrips[id].Place);
                int c = Ask(labels.ToArray());
                if (c < 0) return false;
                var t = data.SideTrips[s.SideTripCandidates[c]];
                g.ChooseSideTrip(t.Id);
                Say(t.Place + "で、" + t.Event + "。");
            }
            else
            {
                Say("部室で練習ノートを整理します。外すメニューを選んでください");
                var labels = new List<string>();
                foreach (var inst in s.Deck) labels.Add(CardLine(data.Cards[inst.Id], inst.Upgraded));
                labels.Add("外さない");
                int c = Ask(labels.ToArray());
                if (c < 0) return false;
                g.ClubroomRemove(c < s.Deck.Count && s.Deck.Count > data.Balance.DeckMin ? c : -1);
            }
            return true;
        }

        bool Weekend()
        {
            var s = g.S;
            var conv = s.Conversation;
            if (conv.Finished)
            {
                Say("文:「" + (lastReply ?? conv.LastResponse) + "」");
                lastReply = null;
                Say("（面談の結果: 信頼 " + Signed(conv.TrustDelta) + "、心模様 " + Signed(conv.MoodDelta) + "、度胸 " + Signed(conv.ComposureDelta) + "、共鳴 " + Signed(conv.ResonanceDelta) + "）");
                foreach (var e in s.Events) if (e.Week == s.Week && e.Kind == "thought_formed") Say("文はノートの端に書いた。「" + e.Get("name") + "」（第" + e.Get("bloom") + "週に開花）");
                if (!Pause()) return false;
                g.EndWeek();
                return true;
            }
            if (conv.Exchange == 0)
            {
                Line();
                Say("— 週末ノート —" + (s.Week == 1 ? "（顔合わせ）" : "　話題: " + Names.Of(conv.Topic)));
                foreach (var e in s.Events)
                    if (e.Week == s.Week && (e.Kind == "promise_kept" || e.Kind == "promise_broken"))
                        Say((e.Kind == "promise_kept" ? "約束を守った: " : "約束を守れなかった: ") + e.Get("text"));
            }
            Say("文:「" + (driver != null ? driver.CurrentIdolLine() : conv.IdolLine) + "」");
            var labels = new List<string>();
            foreach (var c in conv.Choices) labels.Add(c.Text);
            bool free = driver != null && driver.AiAvailable;
            if (free) labels.Add("（自分の言葉で書く）");
            Say("（往復 " + (conv.Exchange + 1) + "/" + conv.MaxExchanges + "）");
            int k = Ask(labels.ToArray());
            if (k < 0) return false;
            if (driver == null) { g.Answer(k); return true; }

            TurnOutcome o;
            if (free && k == conv.Choices.Count)
            {
                string text = ReadFree();
                if (text == null) return false;
                if (text.Length == 0) return true;
                o = Turn(ct => driver.SubmitWeekendTextAsync(text, ct));
                if (o.Kind == TurnKind.NeedsClarify) o = Clarify(o);
                if (o == null) return false;
                if (o.Kind == TurnKind.UseChoices)
                {
                    Say(!driver.AiAvailable ? "（AI との接続が切れたので、選択肢で続けます）" : lastTurnAbandoned ? "（選択肢から選んでください）" : "（うまく受け取れませんでした。選択肢から選んでください）");
                    int k2 = Ask(labels.GetRange(0, conv.Choices.Count).ToArray());
                    if (k2 < 0) return false;
                    o = Turn(ct => driver.SubmitWeekendChoiceAsync(k2, ct));
                }
            }
            else o = Turn(ct => driver.SubmitWeekendChoiceAsync(k, ct));

            if (o.PersonalInfoMasked) Say("（個人情報らしき部分は伏せて扱いました。ノートには書かないでね）");
            lastReply = o.Reply;
            // 面談が続くときは、次の画面が「アイドルの直前の発言」として返事を出す（driver.CurrentIdolLine）
            if (!g.S.Conversation.Finished && g.S.Phase == Phase.Weekend) lastReply = null;
            return true;
        }

        bool PromiseConfirm()
        {
            var conv = g.S.Conversation;
            Say("文:「" + (lastReply ?? conv.LastResponse) + "」");
            lastReply = null;
            Say("この約束を手帳に書きますか？「" + Names.Of(conv.PendingPromise) + "」");
            int c = Ask(new[] { "書く", "やめる" });
            if (c < 0) return false;
            g.ConfirmPromise(c == 0);
            if (driver != null) driver.SyncMemory();
            return true;
        }

        /// <summary>設定の「会話ログを削除する」（24 UI-08）。</summary>
        void DeleteConversationData()
        {
            Say("会話ログと、記憶に残したあなたの言葉を削除します。出来事の記憶は残ります。よろしいですか？（y で削除）");
            Console.Write("> ");
            string a = Console.ReadLine();
            if (a == null || a.Trim() != "y") { Say("削除しませんでした。"); return; }
            int quotes;
            bool ok = driver.DeleteConversationData(out quotes);
            SaveIo.Save(savePath, g.S);   // 言葉を消した状態をすぐセーブに反映する
            Say(ok ? "削除しました（記憶の言葉 " + quotes + " 件）。" : "一部のファイルを削除できませんでした。");
        }

        /// <summary>確認UI（22 9.3-3）。null なら中断。</summary>
        TurnOutcome Clarify(TurnOutcome o)
        {
            var labels = new List<string>();
            foreach (var i in o.Candidates) labels.Add("「" + ConversationPipeline.ClarifyPhrase(i) + "」ということ");
            labels.Add("選択肢で答える");
            Say("文:「……えっと。それは、どういう意味ですか？」");
            int k = Ask(labels.ToArray());
            if (k < 0) return null;
            return Turn(ct => driver.ResolveClarifyAsync(k, ct));
        }

        /// <summary>自由入力（120文字まで。UI で超過を入力させない、22 9.1）。空なら戻る、null なら中断。</summary>
        string ReadFree()
        {
            Say("自分の言葉で書いてください（" + InputFilter.MaxChars + "文字まで。空のまま Enter で戻る）");
            while (true)
            {
                Console.Write("> ");
                string t = Console.ReadLine();
                if (t == null) return null;
                t = t.Trim();
                if (t == "q") return null;
                if (t.Length > InputFilter.MaxChars) { Say(InputFilter.MaxChars + "文字以内にしてください（いま " + t.Length + " 文字）。"); continue; }
                return t;
            }
        }


        static T Await<T>(Task<T> t) { return t.GetAwaiter().GetResult(); }

        /// <summary>
        /// 1往復を待ち表示つきで行う（M4-7、24 5章）。少し待つと「ノートに書いています」、
        /// 3秒を超えたら「Enter: もう少し待つ / c: 選択肢で答える」をたずねる。入力が端末でない（パイプ）ときは自動で待つ。
        /// </summary>
        TurnOutcome Turn(Func<CancellationToken, Task<TurnOutcome>> turn)
        {
            lastTurnAbandoned = false;
            bool interactive = !Console.IsInputRedirected;
            using (var w = TurnWaiter.Start(turn, driver))
            {
                bool shownWriting = false, asked = false;
                while (true)
                {
                    var st = w.Poll();
                    if (st == WaitState.Done) break;
                    if (!shownWriting && w.ElapsedMs >= 300) { Say("（" + data.Character.Name + "がノートに書いています……）"); shownWriting = true; }
                    if (st == WaitState.Slow)
                    {
                        if (!interactive) { Say("（時間がかかっています。もう少し待ちます）"); w.WaitMore(); }
                        else
                        {
                            if (!asked)
                            {
                                Say(w.Stage == TurnStage.Replying
                                    ? "（時間がかかっています。Enter: もう少し待つ / c: 返事を待たずに進む）"
                                    : "（時間がかかっています。Enter: もう少し待つ / c: 選択肢で答える）");
                                asked = true;
                            }
                            if (Console.KeyAvailable)
                            {
                                var key = Console.ReadKey(true);
                                if (key.KeyChar == 'c' || key.KeyChar == 'C') w.AnswerWithChoices();
                                else if (key.Key == ConsoleKey.Enter) { w.WaitMore(); asked = false; Say("（もう少し待ちます）"); }
                            }
                        }
                    }
                    Thread.Sleep(50);
                }
                if (w.TimedOut) Say("（時間がかかりすぎたので、待つのをやめました）");
                lastTurnAbandoned = w.AbandonedByPlayer || w.TimedOut;
                return w.Task.GetAwaiter().GetResult();
            }
        }

        bool TermEnd()
        {
            var s = g.S;
            Line();
            Say("■ 学期評価: " + Names.Of(s.FinalRank));
            Say("文:「" + Content.LiveLine(s.FinalRank) + "」");
            var e = LastEvent("term_end");
            Say("学期スコア " + s.TermScore + "（ライブ " + e.Get("live") + "、審査 " + e.Get("audition") + " ×0.5、能力の伸び " + e.Get("growth") + " ×2、信頼 " + e.Get("trust") + " ×3）");
            ShowReflection(s.Week);
            ShowNotebook();
            g.Finish();
            SaveIo.Save(savePath, s);
            return true;
        }

        // ---------------------------------------------------------------

        void ShowStatus()
        {
            var i = g.S.Idol;
            Say("体調 " + i.Stamina + "　心模様 " + Names.Of(i.Mood) + "　信頼 " + i.Trust + "　学業 " + i.Study);
            Say("歌 " + i.Sing + "　踊り " + i.Dance + "　度胸 " + i.Composure + "　共鳴 " + i.Resonance);
            var th = new List<string>();
            foreach (var t in g.S.Thoughts) th.Add(Names.Of(t.Id) + (t.Bloomed ? "（開花）" : "（第" + t.BloomWeek + "週に開花）"));
            if (th.Count > 0) Say("想い: " + string.Join("、", th));
            var pr = new List<string>();
            foreach (var p in g.S.Promises) pr.Add(Names.Of(p.Type) + (p.DueWeek <= data.Balance.Weeks ? "（第" + p.DueWeek + "週）" : "（次の学期）"));
            if (pr.Count > 0) Say("約束: " + string.Join("、", pr));
            var items = new List<string>();
            foreach (var c in g.S.Charms) items.Add(data.Items[c].Name);
            if (items.Count > 0) Say("お守り: " + string.Join("、", items));
            var sn = new List<string>();
            foreach (var c in g.S.Snacks) sn.Add(data.Items[c].Name);
            if (sn.Count > 0) Say("差し入れ: " + string.Join("、", sn));
            Say("練習ノート: " + g.S.Deck.Count + " 枚");
        }

        /// <summary>手帳・振り返りの文を書く（M4-6。AI が使えるときだけ書き直し、時間がかかれば知らせる）。</summary>
        void WriteNotebook()
        {
            if (driver == null) return;
            if (driver.Notebook == null) { driver.SyncMemory(); return; }
            Console.Write("（文がノートを書いています…）");
            var rep = Await(driver.WriteNotebookAsync(CancellationToken.None));
            Console.WriteLine();
            if (rep.Skipped.Length == 0 && rep.SummaryTried + rep.ReflectionTried > rep.SummaryAi + rep.ReflectionAi)
                Say("（うまく書けなかったページは、いつもの書き方で残しました）");
        }

        /// <summary>その週の振り返り（S-02）。記憶がない週は出さない。</summary>
        void ShowReflection(int week)
        {
            if (driver == null) return;
            WriteNotebook();
            var r = driver.Memory.Reflections(data.Character.Id).FirstOrDefault(x => x.Week == week);
            if (r == null) return;
            // 配信モードでは、配信用の禁止語を含む AI の文は出さない（定型文は元の文が残っていないため、その週は表示しない）
            if (driver.StreamingMode && r.TextSource == "ai" && !NotebookWriter.PassesStreaming(r.Text)) return;
            Say((week == data.Balance.Weeks ? "— 学期の振り返り —" : "— 第" + week + "週の振り返り —"));
            Say("文のノート:「" + r.Text + "」");
        }

        void ShowNotebook()
        {
            Say("— 手帳 —");
            var list = Notebook.Build(g.S);
            if (list.Count == 0) Say("（まだ何も書かれていない）");
            foreach (var n in list)
            {
                string text = n.Text;
                // AI の文（検査に合格したもの）があれば、その文を出す。どの出来事を載せるかは変えない
                if (driver != null)
                {
                    var m = driver.Memory.Memories(data.Character.Id).FirstOrDefault(x => x.EventSeq == n.EventSeq);
                    if (m != null && m.SummarySource == "ai" && (!driver.StreamingMode || NotebookWriter.PassesStreaming(m.Summary))) text = m.Summary;
                }
                Say("第" + n.Week + "週　" + text);
            }
        }

        bool Common(string input)
        {
            if (input == "n") { ShowNotebook(); return true; }
            if (input == "s") { ShowStatus(); return true; }
            if (input == "x" && driver != null) { DeleteConversationData(); return true; }
            return false;
        }

        /// <summary>選択肢を表示して 0 始まりの番号を返す。q なら -1。</summary>
        int Ask(string[] labels)
        {
            for (int i = 0; i < labels.Length; i++) Say("  " + (i + 1) + ") " + labels[i]);
            while (true)
            {
                string input = Prompt();
                if (input == null || input == "q") return -1;
                if (Common(input)) continue;
                int n;
                if (int.TryParse(input, out n) && n >= 1 && n <= labels.Length) return n - 1;
                Say("1〜" + labels.Length + " の番号を入力してください。");
            }
        }

        bool Pause()
        {
            Say("（Enter で進む）");
            while (true)
            {
                string input = Prompt();
                if (input == null || input == "q") return false;
                if (!Common(input)) return true;
            }
        }

        static string Prompt()
        {
            Console.Write("> ");
            string s = Console.ReadLine();
            return s == null ? null : s.Trim();
        }

        static void Say(string s) { Console.WriteLine(s); }
        static void Line() { Console.WriteLine(new string('-', 60)); }
        static string Dots(int n, int max) { return new string('●', Math.Min(n, max)) + new string('○', Math.Max(0, max - n)); }
        static string Signed(int v) { return v >= 0 ? "+" + v : v.ToString(CultureInfo.InvariantCulture); }
    }
}
