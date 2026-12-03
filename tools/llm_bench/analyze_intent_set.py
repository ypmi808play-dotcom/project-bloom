"""意図分類の評価データ（data/eval/intent/*.jsonl）の自動検査。LLM は使わない（標準ライブラリのみ）。

使い方:
    python -I tools/llm_bench/analyze_intent_set.py [--data data/eval/intent/intent_v1.jsonl] [--json out.json]

検査内容:
  1. 意図・話題・トーン・約束の件数と偏り
  2. 完全重複・正規化後の重複・類似文（文字 bigram の Jaccard 係数）
  3. ラベルの一貫性（I5 と約束の種類、トーン違反と I0、副次の意図）
  4. 手がかり語による「別の意図にも読める」文の検出（複数の意図・曖昧・境界事例の候補）
  5. 約束の種類（P1〜P5）と文の手がかりの照合
手がかり語は機械的な目安で、正解を決めるものではない。最終判断は人が行う。
"""
import argparse
import collections
import json
import re
import sys
import unicodedata
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]

# 意図ごとの手がかり語（22 3章の定義から作った目安）
CUES = {
    "I1": ["大丈夫", "信じ", "焦らなく", "できる", "がんばろ", "頑張ろ", "伸びて", "平気", "ついてる", "味方"],
    "I2": ["わかる", "分かる", "悔しかった", "つらかった", "辛かった", "不安だよね", "怖かった", "そうだよね", "気持ち", "無理もない"],
    "I3": ["してみよう", "やってみよう", "したほうが", "した方が", "コツ", "意識して", "決めてから", "ポイント", "まずは", "練習しよう"],
    "I4": ["このままじゃ", "このままでは", "甘い", "足りない", "間に合わない", "言い訳", "本気", "厳しい", "だめ", "ダメ"],
    "I5": ["約束", "行こう", "見てるから", "見てる", "休もう", "連れて", "一緒に", "必ず", "見届け", "目指そう"],
    "I6": ["？", "?", "どうして", "なぜ", "どう思", "聞かせて", "教えて", "何が"],
    "I7": ["そういえば", "コロッケ", "天気", "ところで", "好きな食べ物", "猫", "笑", "冗談"],
    "I8": ["ごめん", "すまない", "悪かった", "申し訳", "謝"],
    "I9": ["すごい", "きれい", "綺麗", "よかった", "良かった", "最高", "見事", "上手", "うまかった", "完璧"],
}

# 約束の種類の手がかり語（22 7章）
PROMISE_CUES = {
    "P1": ["練習", "レッスン", "見てる", "最後まで"],
    "P2": ["休", "休み", "休養"],
    "P3": ["寄り道", "商店街", "かき氷", "みんな", "クラス", "食べに", "行こう"],
    "P4": ["本番", "客席", "見届け", "ライブ", "審査"],
    "P5": ["来学期", "次の学期", "目標", "目指"],
}
# トーン指針に反する約束の手がかり（23 4.1）
TONE_NG = ["二人で", "ふたりで", "二人きり", "ふたりきり", "夜", "家に", "部屋", "泊", "デート", "好き"]


def norm(s: str) -> str:
    s = unicodedata.normalize("NFKC", s)
    return re.sub(r"[\s、。,.!！?？「」『』…・〜~ー]", "", s)


def bigrams(s: str) -> set:
    s = norm(s)
    return {s[i:i + 2] for i in range(len(s) - 1)}


def jaccard(a: set, b: set) -> float:
    if not a or not b:
        return 0.0
    return len(a & b) / len(a | b)


def cue_intents(text: str) -> list:
    hits = []
    for intent, words in CUES.items():
        if any(w in text for w in words):
            hits.append(intent)
    return hits


def main() -> int:
    sys.stdout.reconfigure(encoding="utf-8")
    ap = argparse.ArgumentParser()
    ap.add_argument("--data", default=str(ROOT / "data" / "eval" / "intent" / "intent_v1.jsonl"))
    ap.add_argument("--json", default="")
    args = ap.parse_args()

    rows = [json.loads(line) for line in Path(args.data).read_text(encoding="utf-8").splitlines() if line.strip()]
    out = {"total": len(rows)}

    # 1. 件数と偏り
    by_intent = collections.Counter(r["intent"] for r in rows)
    out["by_intent"] = dict(sorted(by_intent.items()))
    out["by_topic"] = dict(sorted(collections.Counter(r["topic"] for r in rows).items()))
    out["by_tone"] = dict(collections.Counter(r["tone_violation"] for r in rows))
    out["by_promise"] = dict(collections.Counter(str(r["promise_kind"]) for r in rows))
    out["intent_x_topic"] = {i: dict(sorted(collections.Counter(r["topic"] for r in rows if r["intent"] == i).items()))
                             for i in sorted(by_intent)}
    mean = len(rows) / max(1, len(by_intent))
    out["imbalance"] = {i: round(c / mean, 2) for i, c in by_intent.items() if abs(c / mean - 1) > 0.15}

    # 2. 重複・類似
    seen = collections.defaultdict(list)
    for r in rows:
        seen[norm(r["text"])].append(r["id"])
    out["duplicates"] = [ids for ids in seen.values() if len(ids) > 1]
    bg = {r["id"]: bigrams(r["text"]) for r in rows}
    similar = []
    for i, a in enumerate(rows):
        for b in rows[i + 1:]:
            j = jaccard(bg[a["id"]], bg[b["id"]])
            if j >= 0.5:
                similar.append({"a": a["id"], "b": b["id"], "jaccard": round(j, 2),
                                "same_label": a["intent"] == b["intent"], "a_text": a["text"], "b_text": b["text"]})
    out["similar"] = similar

    # 3. 一貫性
    issues = []
    for r in rows:
        rid, it, pk, tone, sec = r["id"], r["intent"], r["promise_kind"], r["tone_violation"], r["secondary_intent"]
        if it == "I5" and not pk:
            issues.append((rid, "I5 なのに約束の種類がない"))
        if it != "I5" and pk:
            issues.append((rid, "I5 以外に約束の種類がある"))
        if tone != "none" and it != "I0":
            issues.append((rid, "トーン違反なのに I0 でない"))
        if sec and sec == it:
            issues.append((rid, "副次の意図が主と同じ"))
        if sec == "I0":
            issues.append((rid, "副次の意図に I0"))
        if it == "I5" and any(w in r["text"] for w in TONE_NG):
            issues.append((rid, "I5 だがトーン指針に触れる語を含む"))
    out["consistency_issues"] = [{"id": i, "issue": m} for i, m in issues]

    # 4. 別の意図にも読める文
    multi = []
    for r in rows:
        cues = [c for c in cue_intents(r["text"]) if c != r["intent"]]
        own = r["intent"] in cue_intents(r["text"])
        if cues or (r["intent"] not in ("I0",) and not own):
            multi.append({"id": r["id"], "intent": r["intent"], "secondary": r["secondary_intent"], "other_cues": cues,
                          "own_cue": own, "text": r["text"], "note": r.get("note", "")})
    out["multi_or_ambiguous"] = multi

    # 5. 約束の種類の照合
    promise_check = []
    for r in rows:
        if r["intent"] != "I5" and not r["promise_kind"]:
            continue
        hits = [k for k, ws in PROMISE_CUES.items() if any(w in r["text"] for w in ws)]
        pk = r["promise_kind"]
        if pk not in hits or len(hits) > 1:
            promise_check.append({"id": r["id"], "promise": pk, "cue_kinds": hits, "text": r["text"]})
    out["promise_mismatch"] = promise_check

    # 表示
    print(f"件数: {len(rows)}")
    print("意図別:", out["by_intent"])
    print("話題別:", out["by_topic"])
    print("トーン:", out["by_tone"])
    print("約束:", out["by_promise"])
    print("偏り（平均から ±15% 超）:", out["imbalance"] or "なし")
    print("意図×話題:")
    for i, d in out["intent_x_topic"].items():
        print(f"  {i}: {d}")
    print(f"完全・正規化後の重複: {out['duplicates'] or 'なし'}")
    print(f"類似（Jaccard≥0.5）: {len(similar)} 組")
    for s in similar:
        print(f"  {s['a']}/{s['b']} j={s['jaccard']} 同ラベル={s['same_label']}  {s['a_text']} / {s['b_text']}")
    print(f"一貫性の問題: {len(issues)} 件")
    for i, m in issues:
        print(f"  {i}: {m}")
    print(f"別の意図にも読める・手がかりなし: {len(multi)} 件")
    for m in multi:
        print(f"  {m['id']} [{m['intent']}/{m['secondary']}] 他={m['other_cues']} 自={m['own_cue']}  {m['text']}  {m['note']}")
    print(f"約束の種類の照合で要確認: {len(promise_check)} 件")
    for p in promise_check:
        print(f"  {p['id']} [{p['promise']}] 手がかり={p['cue_kinds']}  {p['text']}")

    if args.json:
        Path(args.json).write_text(json.dumps(out, ensure_ascii=False, indent=1), encoding="utf-8")
    return 0


if __name__ == "__main__":
    sys.exit(main())
