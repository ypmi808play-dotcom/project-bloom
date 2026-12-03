using System;
using System.Collections.Generic;
using System.Globalization;

namespace Bloom.Core
{
    /// <summary>メニュー（カード）の定義。data/cards.csv の1行。</summary>
    public sealed class CardDef
    {
        public string Id = "";
        public string Name = "";
        public Tag[] Tags = new Tag[0];
        public string Rarity = "common";
        public int Cost;
        public int Base;
        public Stat ScaleStat;
        public double ScaleRate;
        public string Effect = "none";
        public double EffectValue;
        public double Heat;
        public bool Starter;
        public string Text = "";

        public bool IsSpecial { get { return Rarity == "special"; } }
        public bool HasTag(Tag t) { return Array.IndexOf(Tags, t) >= 0; }
        public Tag PrimaryTag { get { return Tags.Length > 0 ? Tags[0] : Tag.None; } }
    }

    /// <summary>お守り・差し入れの定義。data/items.csv の1行。</summary>
    public sealed class ItemDef
    {
        public string Id = "";
        public string Kind = "charm"; // charm | snack
        public string Name = "";
        public string Effect = "";
        public double Value;
        public string Condition = "";
        public string Text = "";
        public bool IsCharm { get { return Kind == "charm"; } }
    }

    /// <summary>現場仕事（25 5.3）。</summary>
    public sealed class JobDef
    {
        public string Id = "";
        public string Name = "";
        public int Sing, Dance, Composure, Resonance, Study;
        public int StaminaCost = 10;
        public string Reward = "";   // snack | charm | charm_pref:O06 | ""
        public int Importance = 5;
    }

    /// <summary>寄り道の場所（25 5.4）。</summary>
    public sealed class SideTripDef
    {
        public string Id = "";
        public string Place = "";
        public string Event = "";
        public int Sing, Dance, Composure, Resonance, Study;
        public bool ShrineTension;     // 次の本番の緊張 -1
        public string SnackId = "";    // 差し入れをもらう
    }

    /// <summary>審査員パターン（25 4章）。</summary>
    public sealed class JudgeDef
    {
        public string Id = "";
        public string Name = "";
        public string Line = "";
        public double Song, Dance, Heart;
        public bool NoRepeat;
    }

    /// <summary>アイドル1人分の定義（30_CHARACTER_01）。</summary>
    public sealed class CharacterDef
    {
        public string Id = "";
        public string Name = "";
        public int Sing, Dance, Composure, Resonance, Trust, Stamina, Study;
        public Mood Mood = Mood.Cloudy;
    }

    /// <summary>
    /// ゲーム全体の定義データ。CSV はホストが読み込んだ文字列を渡す（ファイルI/OはCoreに持たない）。
    /// CSV 以外の表は、M3 の段階では本ファイルに直接書く（25 の表と同じ値）。
    /// </summary>
    public sealed class GameData
    {
        public readonly Dictionary<string, CardDef> Cards = new Dictionary<string, CardDef>();
        public readonly List<CardDef> CardList = new List<CardDef>();
        public readonly Dictionary<string, ItemDef> Items = new Dictionary<string, ItemDef>();
        public readonly List<ItemDef> ItemList = new List<ItemDef>();
        public readonly Dictionary<string, JobDef> Jobs = new Dictionary<string, JobDef>();
        public readonly Dictionary<string, SideTripDef> SideTrips = new Dictionary<string, SideTripDef>();
        public readonly List<JudgeDef> Judges = new List<JudgeDef>();
        public CharacterDef Character = new CharacterDef();
        public Balance Balance = new Balance();

        public static GameData Load(string cardsCsv, string itemsCsv)
        {
            var d = new GameData();
            foreach (var row in Csv.Parse(cardsCsv))
            {
                var c = new CardDef
                {
                    Id = row["id"],
                    Name = row["name"],
                    Tags = ParseTags(row["tags"]),
                    Rarity = row["rarity"],
                    Cost = ParseInt(row["cost"]),
                    Base = ParseInt(row["base"]),
                    ScaleStat = ParseStat(row["scale_stat"]),
                    ScaleRate = ParseDouble(row["scale_rate"]),
                    Effect = row["effect"],
                    EffectValue = ParseDouble(row["effect_value"]),
                    Heat = ParseDouble(row["heat"]),
                    Starter = row["starter"] == "1",
                    Text = row["text"]
                };
                d.Cards[c.Id] = c;
                d.CardList.Add(c);
            }
            foreach (var row in Csv.Parse(itemsCsv))
            {
                var it = new ItemDef
                {
                    Id = row["id"],
                    Kind = row["kind"],
                    Name = row["name"],
                    Effect = row["effect"],
                    Value = ParseDouble(row["value"]),
                    Condition = row["condition"],
                    Text = row["text"]
                };
                d.Items[it.Id] = it;
                d.ItemList.Add(it);
            }
            d.AddBuiltInTables();
            d.Validate();
            return d;
        }

        void AddBuiltInTables()
        {
            AddJob("J01", "校内放送のパーソナリティ", res: 6, com: 3, study: 3, reward: "", imp: 5);
            AddJob("J02", "商店街イベントの司会補助", com: 6, res: 3, reward: "snack", imp: 6);
            AddJob("J03", "地域FMのゲスト出演", res: 8, sing: 3, reward: "charm_pref:O06", imp: 6);
            AddJob("J04", "港の観光イベントのミニステージ", sing: 8, com: 6, stamina: 15, reward: "charm", imp: 7);
            AddJob("J05", "地元の配信番組のアシスタント", res: 5, dance: 5, reward: "snack", imp: 5);

            AddTrip("Y01", "坂の上の公園", "町を見下ろして、ライブの客席を想像した", res: 3);
            AddTrip("Y02", "商店街の古本屋", "古い歌集を見つけた", sing: 3);
            AddTrip("Y03", "港の防波堤", "波の音に合わせてステップを踏んだ", dance: 3);
            AddTrip("Y04", "駅前の広場", "路上ミュージシャンの演奏を聴いた", com: 2, res: 2);
            AddTrip("Y05", "小さな神社", "本番の成功を祈った", shrine: true);
            AddTrip("Y06", "図書館", "一緒に課題を片付けた", study: 8);
            AddTrip("Y07", "海辺の遊歩道", "子どもたちに声をかけられた", res: 4);
            AddTrip("Y08", "商店街のコロッケ屋", "店主から応援された", snack: "I05");

            Judges.Add(new JudgeDef { Id = "E01", Name = "声楽出身の講師", Line = "まずは声を聴かせてください。", Song = 0.50, Dance = 0.20, Heart = 0.30 });
            Judges.Add(new JudgeDef { Id = "E02", Name = "振付家の講師", Line = "体がどう語るかを見ます。", Song = 0.20, Dance = 0.55, Heart = 0.25 });
            Judges.Add(new JudgeDef { Id = "E03", Name = "舞台演出家の講師", Line = "同じ景色が続く舞台は退屈です。", Song = 0.30, Dance = 0.30, Heart = 0.40, NoRepeat = true });

            Character = new CharacterDef
            {
                Id = "C01", Name = "汐入 文",
                Sing = 70, Dance = 35, Composure = 25, Resonance = 45,
                Trust = 25, Stamina = 90, Study = 60, Mood = Mood.Cloudy
            };
        }

        void AddJob(string id, string name, int sing = 0, int dance = 0, int com = 0, int res = 0, int study = 0, int stamina = 10, string reward = "", int imp = 5)
        {
            Jobs[id] = new JobDef { Id = id, Name = name, Sing = sing, Dance = dance, Composure = com, Resonance = res, Study = study, StaminaCost = stamina, Reward = reward, Importance = imp };
        }

        void AddTrip(string id, string place, string ev, int sing = 0, int dance = 0, int com = 0, int res = 0, int study = 0, bool shrine = false, string snack = "")
        {
            SideTrips[id] = new SideTripDef { Id = id, Place = place, Event = ev, Sing = sing, Dance = dance, Composure = com, Resonance = res, Study = study, ShrineTension = shrine, SnackId = snack };
        }

        void Validate()
        {
            foreach (var c in CardList)
            {
                if (c.Tags.Length == 0 && c.Effect != "reset_flow")
                    throw new FormatException("card without tag: " + c.Id);
                if (c.Cost < 0 || c.Cost > 3) throw new FormatException("card cost out of range: " + c.Id);
            }
            if (!Cards.ContainsKey("X01") || !Cards.ContainsKey("X02"))
                throw new FormatException("special cards X01/X02 are missing");
        }

        public List<CardDef> StarterCards()
        {
            var list = new List<CardDef>();
            foreach (var c in CardList) if (c.Starter) list.Add(c);
            return list;
        }

        static Tag[] ParseTags(string s)
        {
            if (string.IsNullOrEmpty(s) || s == "none") return new Tag[0];
            var parts = s.Split('|');
            var tags = new Tag[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                switch (parts[i])
                {
                    case "song": tags[i] = Tag.Song; break;
                    case "dance": tags[i] = Tag.Dance; break;
                    case "heart": tags[i] = Tag.Heart; break;
                    default: throw new FormatException("unknown tag: " + parts[i]);
                }
            }
            return tags;
        }

        static Stat ParseStat(string s)
        {
            switch (s)
            {
                case "sing": return Stat.Sing;
                case "dance": return Stat.Dance;
                case "composure": return Stat.Composure;
                case "resonance": return Stat.Resonance;
                default: return Stat.None;
            }
        }

        static int ParseInt(string s) { return string.IsNullOrEmpty(s) ? 0 : int.Parse(s, CultureInfo.InvariantCulture); }
        static double ParseDouble(string s) { return string.IsNullOrEmpty(s) ? 0 : double.Parse(s, CultureInfo.InvariantCulture); }
    }

    /// <summary>
    /// 調整用の数値（25 v0.2）。シミュレータの --bal で一時的に上書きして試せる。
    /// </summary>
    public sealed class Balance
    {
        public int HandSize = 4;
        public int BreathRecover = 3;
        public int BreathRecoverUnwell = 2;
        public int BreathMax = 5;
        public int BreathCarryMax = 2;
        public int FlowMax = 5;
        public double FlowStep = 0.2;                 // v0.2: 0.1→0.2（流れの価値を上げる）
        public double FocusMult = 1.5;
        public double HeatMax = 3.0;
        public double HeatGainMult = 0.7;             // v0.2: 熱量の上昇を抑え、ライブ得点のぶれを小さくする
        public int StudioTurns = 6, AuditionTurns = 8, LiveTurns = 10;
        public int AuditionPass = 640;                 // v0.2: 220→640
        public int LiveBud = 1150, LiveBloom = 1500, LiveFullBloom = 1900; // v0.2: 500/900/1400→
        public int TermBloomScore = 2300, TermFullBloomScore = 3300, TermFullBloomTrust = 70; // v0.2: 1500/2200→
        public int[] StudioTargets = { 120, 180, 250 };  // v0.2: 60/100/150→
        public int[] StudioMainGain = { 3, 6, 10, 15 };   // 段階0（目標未達）〜3。v0.2: 8/14/22→6/10/15
        public int[] StudioSubGain = { 1, 2, 3, 4 };      // v0.2: 2/4/6→2/3/4
        public double StudioGrowthEarly = 1.12, StudioGrowthLate = 1.15;
        public int DeckMax = 20, DeckMin = 8;
        public int StatMax = 400;
        public int ConvInnerTermCap = 30;              // v0.2: 60→30
        public int ConvTrustCap = 4;                   // v0.2: 1回の面談の信頼の変化 ±8→±4
        public int SelfPracticeGain = 3;               // v0.2: 5→3
        public double JobGainMult = 0.7;              // v0.2: 現場仕事の能力上昇 x0.7
        public int CharmMax = 4, SnackMax = 3;
        public int MaxPromises = 3, MaxThoughts = 2;
        public int ThoughtBloomWeeks = 3;
        public int StudyCheckWeek = 8, StudyCheckLine = 40;
        public int Weeks = 10;
    }

    /// <summary>ヘッダー付きCSVの最小パーサ（ダブルクォート対応）。</summary>
    public static class Csv
    {
        public static List<Dictionary<string, string>> Parse(string text)
        {
            var rows = new List<List<string>>();
            var cur = new List<string>();
            var field = new System.Text.StringBuilder();
            bool inQuotes = false;
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (inQuotes)
                {
                    if (ch == '"')
                    {
                        if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                        else inQuotes = false;
                    }
                    else field.Append(ch);
                }
                else if (ch == '"') inQuotes = true;
                else if (ch == ',') { cur.Add(field.ToString()); field.Length = 0; }
                else if (ch == '\r') { }
                else if (ch == '\n') { cur.Add(field.ToString()); field.Length = 0; rows.Add(cur); cur = new List<string>(); }
                else if (ch == '﻿' && i == 0) { }
                else field.Append(ch);
            }
            if (field.Length > 0 || cur.Count > 0) { cur.Add(field.ToString()); rows.Add(cur); }

            var result = new List<Dictionary<string, string>>();
            if (rows.Count == 0) return result;
            var header = rows[0];
            for (int r = 1; r < rows.Count; r++)
            {
                var row = rows[r];
                if (row.Count == 1 && row[0].Length == 0) continue;
                if (row.Count != header.Count)
                    throw new FormatException("CSV row " + r + " has " + row.Count + " fields, expected " + header.Count);
                var dict = new Dictionary<string, string>();
                for (int c = 0; c < header.Count; c++) dict[header[c]] = row[c];
                result.Add(dict);
            }
            return result;
        }
    }
}
