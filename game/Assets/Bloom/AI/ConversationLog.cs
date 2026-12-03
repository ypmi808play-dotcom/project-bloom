using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Bloom.AI
{
    /// <summary>会話ログ1行（M4-8）。プレイヤーの言葉は入力フィルタを通した文（個人情報は伏せ字）だけを残す。</summary>
    public sealed class ConversationLogEntry
    {
        public string Time = "";
        public int Week;
        /// <summary>"weekend" / "cheer"</summary>
        public string Kind = "";
        public string Mode = "";
        public string PlayerText = "";
        public string Decision = "";
        public string Intent = "";
        public double Confidence;
        public string Tone = "";
        public string Reply = "";
        public bool ReplyFromAi;
        /// <summary>検証・検査で落ちた理由（品質の確認用、07「会話ログによる品質評価」）。</summary>
        public List<string> Problems = new List<string>();

        public string ToJsonLine()
        {
            var d = new Dictionary<string, object>
            {
                { "time", Time }, { "week", Week }, { "kind", Kind }, { "mode", Mode },
                { "player", PlayerText }, { "decision", Decision }, { "intent", Intent },
                { "confidence", Confidence }, { "tone", Tone }, { "reply", Reply }, { "reply_from_ai", ReplyFromAi },
                { "problems", Problems.Cast<object>().ToList() },
            };
            return MiniJson.Serialize(d);
        }
    }

    public interface IConversationLog
    {
        bool Enabled { get; set; }
        void Append(ConversationLogEntry entry);
        /// <summary>このログが作ったファイルをすべて消す。消せなかったファイルがあれば false。</summary>
        bool DeleteAll();
    }

    /// <summary>記録しないログ（既定・テスト用）。</summary>
    public sealed class NullConversationLog : IConversationLog
    {
        public bool Enabled { get; set; }
        public void Append(ConversationLogEntry entry) { }
        public bool DeleteAll() { return true; }
    }

    /// <summary>
    /// 会話ログをローカルの JSONL に追記する（50 4章）。外部には送らない。
    /// 安全のため、削除は「このクラスの名前の規則に合うファイル」だけを消し、空になったフォルダを消す（再帰削除はしない）。
    /// 書き込みの失敗でゲームを止めない（例外は外に出さない）。
    /// </summary>
    public sealed class JsonlConversationLog : IConversationLog
    {
        public const string FolderName = "conversation_logs";
        public const string FilePrefix = "conversation_";
        public const long MaxFileBytes = 2 * 1024 * 1024;
        public const int MaxFiles = 5;

        readonly string dir;
        public bool Enabled { get; set; } = true;
        public string LastError { get; private set; } = "";

        /// <param name="parentDir">ログを置く親フォルダ（Unity なら Application.persistentDataPath）。この下に conversation_logs を作る。</param>
        public JsonlConversationLog(string parentDir)
        {
            if (string.IsNullOrEmpty(parentDir)) throw new ArgumentException("parentDir");
            dir = Path.Combine(parentDir, FolderName);
        }

        public string Directory { get { return dir; } }

        static bool IsOurs(string path)
        {
            string name = Path.GetFileName(path);
            return name.StartsWith(FilePrefix, StringComparison.Ordinal) && name.EndsWith(".jsonl", StringComparison.Ordinal);
        }

        public List<string> Files()
        {
            if (!System.IO.Directory.Exists(dir)) return new List<string>();
            return System.IO.Directory.GetFiles(dir).Where(IsOurs).OrderBy(f => f, StringComparer.Ordinal).ToList();
        }

        string NewFilePath(int n)
        {
            return Path.Combine(dir, FilePrefix + n.ToString("D4", CultureInfo.InvariantCulture) + ".jsonl");
        }

        public void Append(ConversationLogEntry entry)
        {
            if (!Enabled || entry == null) return;
            try
            {
                System.IO.Directory.CreateDirectory(dir);
                var files = Files();
                string path = files.Count > 0 ? files[files.Count - 1] : NewFilePath(1);
                if (File.Exists(path) && new FileInfo(path).Length >= MaxFileBytes)
                {
                    int n;
                    string num = Path.GetFileNameWithoutExtension(path).Substring(FilePrefix.Length);
                    n = int.TryParse(num, NumberStyles.Integer, CultureInfo.InvariantCulture, out n) ? n + 1 : files.Count + 1;
                    path = NewFilePath(n);
                    files.Add(path);
                    // 古いものから消して、ファイル数の上限を守る
                    while (files.Count > MaxFiles) { File.Delete(files[0]); files.RemoveAt(0); }
                }
                if (string.IsNullOrEmpty(entry.Time)) entry.Time = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
                File.AppendAllText(path, entry.ToJsonLine() + "\n", new UTF8Encoding(false));
                LastError = "";
            }
            catch (Exception e)
            {
                LastError = e.GetType().Name + ": " + e.Message;
            }
        }

        public bool DeleteAll()
        {
            bool ok = true;
            try
            {
                foreach (var f in Files())
                {
                    try { File.Delete(f); }
                    catch (Exception e) { ok = false; LastError = e.GetType().Name + ": " + e.Message; }
                }
                // ほかのファイルが置かれていなければフォルダも消す（自分のもの以外は消さない）
                if (System.IO.Directory.Exists(dir) && !System.IO.Directory.EnumerateFileSystemEntries(dir).Any())
                    System.IO.Directory.Delete(dir);
            }
            catch (Exception e)
            {
                ok = false;
                LastError = e.GetType().Name + ": " + e.Message;
            }
            return ok && Files().Count == 0;
        }
    }
}
