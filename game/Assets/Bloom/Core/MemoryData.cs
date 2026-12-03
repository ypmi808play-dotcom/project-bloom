using System.Collections.Generic;

namespace Bloom.Core
{
    // 記憶（M4-3）のセーブ用データ。05 3.1 の memories / reflections に当たる。
    // ここには「入れ物」だけを置き、作る・検証する・探す処理は Bloom.AI（Memory/）が持つ。
    // ★ ゲームの規則（Game / Battle / ConversationRules）は、この記憶を一切読まない。
    //   数値は events と規則表だけで決まる（テスト「記憶は規則に影響しない」で確認）。
    //   約束（promises）は規則が判定するため、従来どおり RunState.Promises にある。

    /// <summary>アイドルの視点の記憶1件。必ず実在のイベント（EventSeq）を参照する。</summary>
    public sealed class MemoryRecord
    {
        public string Id = "";
        /// <summary>どのアイドルの記憶か（CharacterDef.Id）。キャラクターごとの分離に使う。</summary>
        public string IdolId = "";
        public int EventSeq;
        public int Week;
        public string Kind = "";
        /// <summary>1〜10。イベントの重要度をそのまま使う（AI は変えられない）。</summary>
        public int Importance;
        /// <summary>規則で決める感情の種類（happy / frustrated / warm / anxious / calm）。</summary>
        public string Emotion = "";
        /// <summary>アイドルの視点の短い文。既定は定型文、検査に通った AI の文に差し替えられる。</summary>
        public string Summary = "";
        /// <summary>"template" または "ai"。</summary>
        public string SummarySource = "template";
        /// <summary>検索用の語（規則で付ける）。</summary>
        public List<string> Keywords = new List<string>();
        /// <summary>面談でのプレイヤーの言葉（入力フィルタ済み・トーン違反でないもの）。会話ログの削除（M4-8）で消せる。</summary>
        public string Quote = "";
    }

    /// <summary>振り返り（S-02）。元になった記憶の Id を必ず持つ。</summary>
    public sealed class ReflectionRecord
    {
        public string Id = "";
        public string IdolId = "";
        public int Week;
        public List<string> SourceMemoryIds = new List<string>();
        public string Text = "";
        public string TextSource = "template";
    }

    public sealed class MemoryBook
    {
        public int Version = 1;
        /// <summary>記憶に取り込み済みのイベントの最後の Seq。</summary>
        public int LastEventSeq;
        public List<MemoryRecord> Memories = new List<MemoryRecord>();
        public List<ReflectionRecord> Reflections = new List<ReflectionRecord>();
    }
}
