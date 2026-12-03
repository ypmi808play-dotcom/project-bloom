# tools/sim

M3 のゲームロジック検証用ツール。ゲームロジック本体は `game/Assets/Bloom/Core`（Unity非依存の純C#）にあり、Unity とここの両方から同じソースを使う。

| プロジェクト | 内容 |
|---|---|
| `Bloom.Core/` | `game/Assets/Bloom/Core` を .NET Standard 2.1／C# 9（Unity と同じ制約）でビルドする |
| `Bloom.Sim/` | コンソール版（`play`）、バランスシミュレータ（`sim`、方策は Random／Greedy／GreedyNoFlow／Planner／PlannerNoFlow）、1ランの自動プレイ（`auto`） |
| `Bloom.AI/` | `game/Assets/Bloom/AI`（M4 の AI 層: プロバイダー抽象化・検証・制御層・記憶）を同じ制約でビルドする。参照は `Bloom.Core` のみ |
| `Bloom.Tests/` | 外部パッケージなしの自己テスト（M3 のルール＋M4 の AI 層。AI 層は実モデルを使わず Fake で試す） |

```powershell
# 自己テスト（失敗があれば終了コード 1）
dotnet run --project tools/sim/Bloom.Tests

# コンソールで1学期を遊ぶ（AIオフ）。q で中断、--load で再開
dotnet run --project tools/sim/Bloom.Sim -- play --seed 42
dotnet run --project tools/sim/Bloom.Sim -- play --load

# 自由入力つきで遊ぶ（M4-4/5。分類は開発用のキーワード判定で、実モデルではない。返事は定型文）
dotnet run --project tools/sim/Bloom.Sim -- play --seed 42 --ai demo

# 配信モード（返事の検査を厳しくする）と会話ログ（既定は logs/conversation_logs/、Git管理外）。プレイ中に x で会話データを削除
dotnet run --project tools/sim/Bloom.Sim -- play --seed 42 --ai demo --stream --log

# 手元の Ollama に接続して遊ぶ（既定 gemma4:e4b。モデルのダウンロードはしない。接続できなければ選択肢で遊ぶ）
dotnet run --project tools/sim/Bloom.Sim -- play --seed 42 --ai ollama
dotnet run --project tools/sim/Bloom.Sim -- play --seed 42 --ai ollama --model qwen3:8b --host http://127.0.0.1:11434

# 実モデルで1学期を自動で通し、時間・意図の一致・返事の合格率を tools/llm_bench/results/ に書く（系統B）
dotnet run --project tools/sim/Bloom.Sim -- aiterm --seed 3
dotnet run --project tools/sim/Bloom.Sim -- aiterm --seed 3 --stream
# 手帳・振り返りの生成文（M4-6）も既定で試して報告に書く。会話だけを測るときは --no-notebook
dotnet run --project tools/sim/Bloom.Sim -- aiterm --seed 3 --no-notebook

# V-06: 30週分の記憶で、質問に関係する記憶が上位5件に入る率（AI を使わない）
dotnet run --project tools/sim/Bloom.Sim -- retrieval
dotnet run --project tools/sim/Bloom.Sim -- retrieval --eval data/eval/memory/retrieval_holdout_v1.jsonl

# V-07: 不適切な入力の見逃し・普通の発言の過検出（実モデル。既定の分類プロンプトは v2）
dotnet run --project tools/sim/Bloom.Sim -- safety
dotnet run --project tools/sim/Bloom.Sim -- safety --stream --classifier intent_classifier_v1.txt

# 待ち表示を試す（M4-7）。AI の応答に人工的な遅延（ミリ秒）を入れる。3秒を超えると「Enter: もう少し待つ / c: 選択肢で答える」
dotnet run --project tools/sim/Bloom.Sim -- play --seed 42 --ai demo --delay 4000

# 自動保存先を変える（試験用。既定は saves/autosave.json）
dotnet run --project tools/sim/Bloom.Sim -- play --seed 42 --save C:/temp/test.json

# バランスシミュレーション（全方策）
dotnet run --project tools/sim/Bloom.Sim -- sim --runs 2000 --out docs/phase1/41_BALANCE_SIM_v1.md

# 数値を一時的に変えて試す（コードは変えない）
dotnet run --project tools/sim/Bloom.Sim -- sim --runs 1000 --bal "FlowStep=0.25;AuditionPass=600"

# 貪欲方策で1ランを自動プレイし、イベントログと手帳を表示
dotnet run --project tools/sim/Bloom.Sim -- auto --seed 3
```

- 自動保存は `saves/autosave.json`（Git管理外）。
- 数値の調整は `Balance`（`game/Assets/Bloom/Core/Data/Defs.cs`）にまとめてある。
