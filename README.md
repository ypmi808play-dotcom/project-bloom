# PROJECT BLOOM（仮称）— 『ブルームノート』

記憶と言葉で育てる、オリジナル学園アイドル育成シミュレーション。

- 企画: C-1『ブルームノート』段階拡張案（[docs/DECISIONS.md](docs/DECISIONS.md) D-001）
- 現在: Phase 1 / M4 AI統合（系統A: 実モデルなしで進む開発を先行。進捗はロードマップの M4 節）
- ロードマップ: [docs/phase1/10_PHASE1_ROADMAP.md](docs/phase1/10_PHASE1_ROADMAP.md)
- Phase 0 調査: [docs/phase0/](docs/phase0/)

## 構成

| パス | 内容 |
|---|---|
| `docs/` | 企画・設計文書、意思決定ログ |
| `game/` | Unityプロジェクト（Unity 6000.6.5f1, 2D URP）※M0-4で作成予定。ゲームロジック `game/Assets/Bloom/Core` は先行して実装済み |
| `tools/sim/` | コンソール版・バランスシミュレータ・自己テスト（M3） |
| `tools/llm_bench/` | ローカルLLM計測ハーネス（M1） |
| `tools/check_resources.ps1` | 高負荷作業前のリソース確認 |
| `data/eval/` | 評価用データ（意図分類テスト文、仮キャラシート） |
| `art_rough/` | AI生成を含むラフ素材（**Git管理外**） |

## 運用ルール

AIエージェント向けの追加指示（報告は日本語、系統A／B の扱いなど）は [CLAUDE.md](CLAUDE.md)。


1. 高負荷作業（LLM推論、Unity起動・ビルド、画像生成）の前に必ず実行:
   ```powershell
   powershell -ExecutionPolicy Bypass -File tools\check_resources.ps1 -RequiredRamGB 4 -RequiredVramGB 6
   ```
   終了コード1（不足）の場合は作業を始めない。
2. 他プロジェクトのプロセス（Blenderレンダリング、他のAI推論）は終了しない。
3. 新規モデル・大容量ファイルのダウンロードは、容量と保存先の承認を得てから。
4. 既存作品のキャラクター・画像・音声・楽曲・UI・固有用語を流用しない。
5. 自動コミット・push・デプロイはしない。
