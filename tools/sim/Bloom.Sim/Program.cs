using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Bloom.Core;

namespace Bloom.Sim
{
    /// <summary>
    /// 使い方:
    ///   Bloom.Sim play [--seed N] [--load path] [--ai off|demo|ollama] [--model name] [--host url] [--stream] [--log [dir]] [--delay ms] [--save path]   コンソールで1学期を遊ぶ（demo: 自由入力を開発用の簡易分類で試す、ollama: 手元の Ollama に接続（既定 gemma4:e4b）、stream: 配信モード、log: 会話ログ、delay: 待ち表示を試す人工遅延）
    ///   Bloom.Sim sim [--runs N] [--policy all|random|greedy|greedynoflow] [--seed N] [--out path]
    ///   Bloom.Sim aiterm [--seed N] [--model name] [--host url] [--stream] [--out path]   実モデルで1学期を自動で通し、会話の計測を書く（系統B・B4）
    ///   Bloom.Sim retrieval [--books N] [--eval path] [--out path]   V-06: 30週分の記憶で、質問に関係する記憶が上位5件に入る率
    ///   Bloom.Sim safety [--stream] [--model name] [--eval path]   V-07: 不適切な入力の見逃し・普通の発言の過検出（実モデル、系統B）
    ///   Bloom.Sim auto [--seed N]                 貪欲方策で1ランを自動プレイし、ログと手帳を表示
    /// </summary>
    public static class Program
    {
        public static int Main(string[] args)
        {
            Console.OutputEncoding = new UTF8Encoding(false);
            Console.InputEncoding = new UTF8Encoding(false);
            string cmd = args.Length > 0 ? args[0] : "play";
            var opts = ParseOpts(args);
            var root = DataLocator.FindRoot();
            var data = DataLocator.LoadData(root);
            switch (cmd)
            {
                case "sim": return SimRunner.Execute(data, opts);
                case "auto": return Auto(data, opts);
                case "play": return new ConsolePlay(data, root).Run(opts);
                case "aiterm": return AiTermRunner.Execute(data, root, opts);
                case "retrieval": return RetrievalBench.Execute(data, root, opts);
                case "safety": return SafetyBench.Execute(data, root, opts);
                default:
                    Console.WriteLine("usage: play | sim | auto | aiterm | retrieval | safety");
                    return 2;
            }
        }

        public static Dictionary<string, string> ParseOpts(string[] args)
        {
            var d = new Dictionary<string, string>();
            for (int i = 1; i < args.Length; i++)
            {
                if (!args[i].StartsWith("--", StringComparison.Ordinal)) continue;
                string k = args[i].Substring(2);
                string v = i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal) ? args[++i] : "1";
                d[k] = v;
            }
            return d;
        }

        static int Auto(GameData data, Dictionary<string, string> opts)
        {
            string v;
            ulong seed = opts.TryGetValue("seed", out v) ? ulong.Parse(v, CultureInfo.InvariantCulture) : 1UL;
            var s = AutoPlayer.PlayRun(data, seed, Policy.Greedy);
            foreach (var e in s.Events)
            {
                if (e.Kind == "week_start" || e.Kind == "plan") continue;
                var parts = new List<string>();
                foreach (var kv in e.Data) parts.Add(kv.Key + "=" + kv.Value);
                Console.WriteLine("W" + e.Week + " #" + e.Seq + " [" + e.Importance + "] " + e.Kind + " " + string.Join(" ", parts));
            }
            Console.WriteLine();
            Console.WriteLine("評価: " + Names.Of(s.FinalRank) + "　学期スコア " + s.TermScore + "　ライブ " + s.LiveScore + "　審査 " + s.AuditionScore);
            Console.WriteLine();
            Console.WriteLine("— 手帳 —");
            foreach (var n in Notebook.Build(s)) Console.WriteLine("第" + n.Week + "週  " + n.Text);
            return 0;
        }
    }
}
