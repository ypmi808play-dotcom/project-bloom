using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Bloom.Core;

namespace Bloom.Sim
{
    /// <summary>セーブ／ロード（M3-6）。RunState をそのまま JSON にする。</summary>
    public static class SaveIo
    {
        static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        {
            IncludeFields = true,
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            Converters = { new JsonStringEnumConverter() }
        };

        public static string ToJson(RunState s) { return JsonSerializer.Serialize(s, Options); }

        public static RunState FromJson(string json)
        {
            var s = JsonSerializer.Deserialize<RunState>(json, Options);
            if (s == null) throw new InvalidDataException("empty save");
            if (s.Version != 1) throw new InvalidDataException("unsupported save version " + s.Version);
            return s;
        }

        /// <summary>一時ファイルに書いてから置き換える（書き込み中の中断で壊れないように）。</summary>
        public static void Save(string path, RunState s)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, ToJson(s), new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
        }

        public static RunState Load(string path) { return FromJson(File.ReadAllText(path, Encoding.UTF8)); }
    }

    public static class DataLocator
    {
        /// <summary>カレントから上にたどって data/cards.csv のあるリポジトリのルートを探す。</summary>
        public static string FindRoot()
        {
            foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
            {
                var dir = new DirectoryInfo(start);
                while (dir != null)
                {
                    if (File.Exists(Path.Combine(dir.FullName, "data", "cards.csv"))) return dir.FullName;
                    dir = dir.Parent;
                }
            }
            throw new FileNotFoundException("data/cards.csv not found");
        }

        public static GameData LoadData(string root)
        {
            return GameData.Load(
                File.ReadAllText(Path.Combine(root, "data", "cards.csv"), Encoding.UTF8),
                File.ReadAllText(Path.Combine(root, "data", "items.csv"), Encoding.UTF8));
        }
    }
}
