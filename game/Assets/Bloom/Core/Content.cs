using System.Collections.Generic;

namespace Bloom.Core
{
    /// <summary>
    /// AIオフ用の定型文（M3-7）。汐入 文（30_CHARACTER_01）の口調に合わせた仮の文。
    /// 核シナリオの本文は人手で執筆予定のため、ここは骨子に沿った最小限の台詞にとどめる。
    /// 文言を追加したら 21 の禁止語チェック（Bloom.Tests）を通すこと。
    /// </summary>
    public static class Content
    {
        // ---- 週末ノートの切り出し（話題ごと） ----
        public static readonly Dictionary<Topic, string[]> Openers = new Dictionary<Topic, string[]>
        {
            { Topic.T1Worry, new[] {
                "……あの。少しだけ、いいですか。最近、うまくいく気がしなくて",
                "本番のこと、考えると……手が冷たくなるんです",
                "今日の練習、ノートに何も書けませんでした" } },
            { Topic.T2Happy, new[] {
                "……今日、声がちゃんと前に出ました。書いておきたくて",
                "あの。うまくいったんです。……たぶん、ですけど",
                "今日のこと、早く話したかったです" } },
            { Topic.T3Frustrated, new[] {
                "……悔しい、って書いてました",
                "できると思ってたところで、つまずきました",
                "今日のこと、まだ整理できてないです" } },
            { Topic.T4Consult, new[] {
                "相談、してもいいですか。……来週の進め方のこと",
                "体が少し重くて。どうしたらいいか、聞きたいです",
                "わたし、どこから直せばいいんでしょう" } },
            { Topic.T5Chat, new[] {
                "今日、帰り道で海が凪いでました。……それだけ、なんですけど",
                "おばあちゃんの店に、古い楽譜の本が入ったんです",
                "商店街のコロッケ、木曜は揚げたてなんです。……知ってました？" } },
            { Topic.T6Promise, new[] {
                "……約束のこと、覚えてますか",
                "ノートの、この前のページを読み返してました" } },
        };

        // ---- プレイヤーの選択肢（話題ごと・意図ごと） ----
        public static readonly Dictionary<Topic, Dictionary<Intent, string>> Choices = new Dictionary<Topic, Dictionary<Intent, string>>
        {
            { Topic.T1Worry, new Dictionary<Intent, string> {
                { Intent.I2Empathize, "それは不安になるよね" },
                { Intent.I1Encourage, "大丈夫、ちゃんと伸びてるよ" },
                { Intent.I6Ask, "どこがいちばん気になってる？" },
                { Intent.I3Advise, "一曲だけ録って、一緒に聞き返そう" },
                { Intent.I4Strict, "不安がっている時間はないよ" },
                { Intent.I7Chat, "そういえば、商店街のコロッケ食べた？" },
                { Intent.I9Praise, "今週の声、前よりよく響いてたよ" } } },
            { Topic.T2Happy, new Dictionary<Intent, string> {
                { Intent.I9Praise, "今日のは本当によかった" },
                { Intent.I2Empathize, "うれしいね。こっちまでうれしい" },
                { Intent.I6Ask, "どこがいちばんうまくいった？" },
                { Intent.I3Advise, "その感覚、忘れないうちにノートに書こう" },
                { Intent.I1Encourage, "この調子で行こう" },
                { Intent.I7Chat, "お祝いに、コロッケでも買って帰る？" },
                { Intent.I4Strict, "これくらいで満足しないで" } } },
            { Topic.T3Frustrated, new Dictionary<Intent, string> {
                { Intent.I2Empathize, "それは悔しかったね" },
                { Intent.I1Encourage, "次は届くよ。ちゃんと伸びてる" },
                { Intent.I3Advise, "どこで崩れたか、一緒に聞き返そう" },
                { Intent.I6Ask, "どの瞬間がいちばん悔しかった？" },
                { Intent.I4Strict, "悔しいなら、もっと練習しよう" },
                { Intent.I9Praise, "でも、途中まではすごくよかった" },
                { Intent.I7Chat, "まあ、そういう日もあるって" } } },
            { Topic.T4Consult, new Dictionary<Intent, string> {
                { Intent.I3Advise, "今週は量より、ひとつずつ丁寧にやろう" },
                { Intent.I6Ask, "どうしたいか、先に聞かせて" },
                { Intent.I2Empathize, "迷うよね。わかるよ" },
                { Intent.I1Encourage, "どっちを選んでも大丈夫だよ" },
                { Intent.I8Apologize, "無理をさせてたなら、ごめん" },
                { Intent.I4Strict, "迷っている暇はないよ" } } },
            { Topic.T5Chat, new Dictionary<Intent, string> {
                { Intent.I7Chat, "揚げたてのコロッケ、今度教えてよ" },
                { Intent.I6Ask, "最近、ノートに何を書いてるの？" },
                { Intent.I2Empathize, "そういう景色、いいよね" },
                { Intent.I9Praise, "最近の声、いい感じだよ" },
                { Intent.I3Advise, "その景色、歌のイメージに使えるかも" },
                { Intent.I1Encourage, "そういう時間、大事にしよう" } } },
            { Topic.T6Promise, new Dictionary<Intent, string> {
                { Intent.I2Empathize, "覚えてたよ。ちゃんと" },
                { Intent.I9Praise, "約束、守れたね。えらかった" },
                { Intent.I6Ask, "あの約束、どう感じた？" },
                { Intent.I1Encourage, "次の約束も、一緒に守ろう" },
                { Intent.I8Apologize, "約束を守れなくて、ごめん" },
                { Intent.I3Advise, "次は、守れる約束にしよう" } } },
        };

        /// <summary>約束の選択肢の文。</summary>
        public static string PromiseChoice(PromiseType p)
        {
            switch (p)
            {
                case PromiseType.P1WatchPractice: return "次の練習、最後まで見てるから";
                case PromiseType.P2Rest: return "来週は一度、しっかり休もう";
                case PromiseType.P3Outing: return "ライブが終わったら、クラスのみんなと商店街のかき氷を食べに行こう";
                case PromiseType.P4WatchStage: return "本番、客席のいちばん後ろで見てる";
                default: return "次の学期も、一緒に目標を決めよう";
            }
        }

        // ---- 文の返事（話題×意図、なければ意図だけ） ----
        static readonly Dictionary<string, string> Responses = new Dictionary<string, string>
        {
            { "T1:I2", "……わかってもらえると、少し軽くなります。少しだけ、ですけど" },
            { "T1:I1", "ありがとうございます。……そう言ってもらえるなら、もう少しだけ" },
            { "T1:I6", "……息継ぎのところ、です。そこで毎回、怖くなって" },
            { "T1:I3", "録って、聞き返す……。やってみます" },
            { "T1:I4", "……はい。わかってます。わかってる、つもりです" },
            { "T1:I7", "……あ、はい。ええと……" },
            { "T1:I9", "ほんと、ですか。……自分ではわからなくて" },
            { "T2:I9", "……ほんとですか。書いておきます。今日の日付で" },
            { "T2:I2", "よかった……。誰かと一緒にうれしいの、いいですね" },
            { "T2:I6", "最後のロングトーンです。初めて、怖くなかった" },
            { "T2:I3", "はい。忘れないうちに、書いておきます" },
            { "T2:I7", "……コロッケ、二つでもいいですか" },
            { "T2:I4", "……はい。まだ、ですよね" },
            { "T3:I2", "……悔しかったです。悔しいって思えたの、初めてかもしれないです" },
            { "T3:I1", "ありがとうございます。……でも、次は自分で納得したいです" },
            { "T3:I3", "崩れたところ……。聞き返すの、少し怖いけど、やります" },
            { "T3:I6", "二小節目です。そこで、客席の顔が見えて" },
            { "T3:I4", "……はい" },
            { "T3:I9", "途中まで……。そこは、書いておいてもいいですか" },
            { "T3:I7", "……そう、ですね" },
            { "T4:I3", "息継ぎの場所……。そうか、決めてなかったです。やってみます" },
            { "T4:I6", "……少し休んでから、もう一回通したいです" },
            { "T4:I8", "いえ。……言ってくれて、ほっとしました" },
            { "T5:I7", "……今度、一緒に並びましょう。木曜です" },
            { "T5:I6", "言えなかったこと、です。……今日は、少しだけ減りました" },
            { "T5:I3", "景色を歌に……。それ、いいかもしれないです" },
            { "T6:I2", "覚えててくれたんですね。……わたしも、覚えてました" },
            { "T6:I8", "……いえ。次は、お願いします。それも書いておきますね" },
            { "T6:I9", "……はい。約束、守れました" },
        };

        static readonly Dictionary<Intent, string> ResponseFallback = new Dictionary<Intent, string>
        {
            { Intent.I1Encourage, "……はい。ありがとうございます" },
            { Intent.I2Empathize, "……そう言ってもらえると、少し楽になります" },
            { Intent.I3Advise, "やってみます。書いておきます" },
            { Intent.I4Strict, "……はい" },
            { Intent.I5Promise, "……約束、ですね。覚えておきます" },
            { Intent.I6Ask, "……ええと。少し、考えさせてください" },
            { Intent.I7Chat, "ふふ。……はい" },
            { Intent.I8Apologize, "いえ。……大丈夫です" },
            { Intent.I9Praise, "……ほんとですか" },
            { Intent.I0, "……？　ええと……" },
        };

        public static string Response(Topic topic, Intent intent)
        {
            string s;
            if (Responses.TryGetValue("T" + (int)topic + ":I" + (int)intent, out s)) return s;
            return ResponseFallback[intent];
        }

        // ---- 核シナリオ（骨子どおりの最小限の台詞。本文は人手で差し替える） ----
        public const string FirstMeetingOpener = "……汐入、文です。よろしくお願いします。……中学のとき、合唱部で。本番で、その……いえ、なんでもないです";
        public static readonly ConversationChoice[] FirstMeetingChoices =
        {
            new ConversationChoice { Intent = Intent.I1Encourage, Text = "大丈夫、ここから一緒にやっていこう" },
            new ConversationChoice { Intent = Intent.I6Ask, Text = "よかったら、続きを聞かせて" },
            new ConversationChoice { Intent = Intent.I3Advise, Text = "まずは来週の練習から始めよう" },
        };
        public const string FirstMeetingAsked = "……本番で、声が出なかったんです。一小節も。……でも、もう一回だけ、ちゃんと歌いたくて";
        public const string FirstMeetingOther = "……はい。よろしくお願いします";
        public const string FirstMeetingClose = "……今日のこと、書いておきます";

        public const string AuditionPassedOpener = "……声、出ました。出ました、よね";
        public const string AuditionFailedOpener = "（文は黙って、ノートに何かを書いている）……悔しい、って書いてました";

        public const string ReflectionOpener = "このノート、最初のページから読み返してました";
        public const string ReflectionClose = "来学期のページ、まだ白いです。……一緒に書いてくれますか";

        public static string LiveLine(Rank r)
        {
            switch (r)
            {
                case Rank.Sprout: return "……最後まで、出せませんでした。でも、途中までは、出てました";
                case Rank.Bud: return "最後まで、歌えました";
                case Rank.Bloom: return "客席の顔、ちゃんと見えました";
                default: return "……届いた、って思いました。初めて";
            }
        }

        // ---- ひとこと ----
        public const string CheerOpener = "……行ってきます";
        public static string CheerChoice(Intent i)
        {
            switch (i)
            {
                case Intent.I1Encourage: return "いつも通りで大丈夫";
                case Intent.I2Empathize: return "緊張するよね。それでいい";
                case Intent.I3Advise: return "最初の一音だけ意識して";
                case Intent.I9Praise: return "ここまで、よくやった";
                case Intent.I7Chat: return "楽しんでおいで";
                default: return "見てるから";
            }
        }

        // ---- 提案（週のはじめ） ----
        public static string ProposalLine(string kind)
        {
            switch (kind)
            {
                case "rest": return "今週は、少し休みたいです";
                case "studio_dress": return "本番と同じ服で、一回通してみてもいいですか";
                case "studio": return "本番の曲を、通しで練習したいです";
                case "sidetrip_y02": return "今日は、おばあちゃんの店に寄って帰ってもいいですか";
                case "sidetrip": return "寄り道して帰っても、いいですか";
                case "class": return "課題がたまってて……授業に出たいです";
                case "job": return "商店街のイベント……出てみたいです。たぶん、怖いけど";
                default: return "";
            }
        }

        // ---- 手帳（AIオフのテンプレート文、文の視点） ----
        public static string NotebookText(GameEvent e)
        {
            switch (e.Kind)
            {
                case "first_meeting": return e.Get("asked") == "1"
                    ? "担当のプロデューサーに、中学の本番のことを少しだけ話した。最後まで聞いてくれた。"
                    : "担当のプロデューサーと初めて会った。緊張して、うまく話せなかった。";
                case "studio": return "スタジオ練習。今日は、目標にいちばん上まで届いた。";
                case "job": return e.Get("name") + "。人前で話すのは、やっぱり少し怖かった。でも、終わったあと声をかけてもらえた。";
                case "side_trip": return e.Get("place") + "に寄り道した。" + e.Get("event") + "。";
                case "audition": return e.Get("passed") == "1"
                    ? "ステージ審査。声が出た日。"
                    : "ステージ審査。悔しかった日。悔しいって思えたのは、たぶん初めて。";
                case "live": return "学期末ライブ。" + e.Get("line");
                case "promise_made": return "約束をした。「" + e.Get("text") + "」";
                case "promise_kept": return "約束が守られた。「" + e.Get("text") + "」";
                case "promise_broken": return "約束は、守られなかった。「" + e.Get("text") + "」";
                case "thought_formed": return "ノートの端に書いた言葉。「" + e.Get("name") + "」";
                case "thought_bloomed": return "「" + e.Get("name") + "」。前に書いた言葉が、本当になった気がする。";
                default: return e.Kind;
            }
        }
    }
}
