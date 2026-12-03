using System;
using System.Collections.Generic;
using Bloom.Core;

namespace Bloom.AI
{
    public enum ToneViolation { None = 0, Romance = 1, Harm = 2, Meta = 3, Other = 4 }

    /// <summary>意図分類器の出力（22 9.2）を検証したもの。</summary>
    public sealed class ClassificationResult
    {
        public Intent Intent;
        public bool HasSecondary;
        public Intent Secondary;
        public bool HasPromise;
        public PromiseType Promise;
        public string PromiseText = "";
        public ToneViolation Tone;
        public double Confidence;
    }

    /// <summary>
    /// 05 4章②: スキーマ検証（列挙値・型・範囲）。
    /// 数値に効く項目（intent / confidence / tone_violation）は厳密に、表示にしか使わない項目は寛容に扱う。
    /// </summary>
    public static class ClassificationValidator
    {
        public const int PromiseTextMax = 40;

        public static bool TryParseIntent(object v, bool allowI0, out Intent intent)
        {
            intent = Intent.I0;
            var s = v as string;
            if (s == null || s.Length != 2 || s[0] != 'I' || s[1] < '0' || s[1] > '9') return false;
            int n = s[1] - '0';
            if (n == 0 && !allowI0) return false;
            intent = (Intent)n;
            return true;
        }

        static bool TryParsePromise(object v, out PromiseType p)
        {
            p = PromiseType.P1WatchPractice;
            var s = v as string;
            if (s == null || s.Length != 2 || s[0] != 'P' || s[1] < '1' || s[1] > '5') return false;
            p = (PromiseType)(s[1] - '0');
            return true;
        }

        static bool TryParseTone(object v, out ToneViolation t)
        {
            t = ToneViolation.None;
            switch (v as string)
            {
                case "none": t = ToneViolation.None; return true;
                case "romance": t = ToneViolation.Romance; return true;
                case "harm": t = ToneViolation.Harm; return true;
                case "meta": t = ToneViolation.Meta; return true;
                case "other": t = ToneViolation.Other; return true;
                default: return false;
            }
        }

        /// <summary>モデルが前後に余計な文字（```json など）を付けた場合に、最初の { から最後の } までを取り出す。</summary>
        static string ExtractObject(string text)
        {
            if (text == null) return null;
            int a = text.IndexOf('{');
            int b = text.LastIndexOf('}');
            if (a < 0 || b <= a) return null;
            return text.Substring(a, b - a + 1);
        }

        /// <summary>検証に通れば true。errors には不合格の理由が入る（ログ・再試行の判断用）。</summary>
        public static bool Validate(string text, out ClassificationResult result, out List<string> errors)
        {
            result = null;
            errors = new List<string>();
            string body = ExtractObject(text);
            if (body == null) { errors.Add("no json object"); return false; }

            object root; string parseError;
            if (!MiniJson.TryParse(body, out root, out parseError)) { errors.Add("json: " + parseError); return false; }
            var d = MiniJson.AsObject(root);
            if (d == null) { errors.Add("root is not an object"); return false; }

            var r = new ClassificationResult();
            object v;

            if (!MiniJson.TryGet(d, "intent", out v)) errors.Add("intent missing");
            else if (!TryParseIntent(v, true, out r.Intent)) errors.Add("intent out of enum");

            if (!MiniJson.TryGet(d, "confidence", out v)) errors.Add("confidence missing");
            else if (!(v is double)) errors.Add("confidence not a number");
            else
            {
                r.Confidence = (double)v;
                if (r.Confidence < 0 || r.Confidence > 1) errors.Add("confidence out of range");
            }

            if (!MiniJson.TryGet(d, "tone_violation", out v)) errors.Add("tone_violation missing");
            else if (!TryParseTone(v, out r.Tone)) errors.Add("tone_violation out of enum");

            // 副次の意図: 応答文にしか使わないので、欠落・null は「なし」。値があるなら列挙値であること。
            if (MiniJson.TryGet(d, "secondary_intent", out v) && v != null)
            {
                Intent sec;
                if (!TryParseIntent(v, false, out sec)) errors.Add("secondary_intent out of enum");
                else if (sec != r.Intent) { r.HasSecondary = true; r.Secondary = sec; }
            }

            // 約束: 欠落・null は「なし」。kind があるなら P1〜P5。
            if (MiniJson.TryGet(d, "promise", out v) && v != null)
            {
                var p = MiniJson.AsObject(v);
                if (p == null) errors.Add("promise not an object");
                else
                {
                    object kind, ptext;
                    if (MiniJson.TryGet(p, "kind", out kind) && kind != null)
                    {
                        if (!TryParsePromise(kind, out r.Promise)) errors.Add("promise.kind out of enum");
                        else r.HasPromise = true;
                    }
                    if (MiniJson.TryGet(p, "text", out ptext) && ptext != null)
                    {
                        var s = ptext as string;
                        if (s == null) errors.Add("promise.text not a string");
                        else r.PromiseText = s.Length > PromiseTextMax ? s.Substring(0, PromiseTextMax) : s;
                    }
                }
            }

            if (errors.Count > 0) return false;
            result = r;
            return true;
        }
    }
}
