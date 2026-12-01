using Suzu.Core;

namespace Suzu.App;

/// <summary>アプリの表示言語。設定画面から切り替えられる（既定は日本語）。</summary>
internal enum AppLanguage { Ja, En }

internal static class LanguageExtensions
{
    public static string Code(this AppLanguage l) => l == AppLanguage.Ja ? "ja" : "en";

    public static AppLanguage FromCode(string? code) => code == "en" ? AppLanguage.En : AppLanguage.Ja;

    /// <summary>選択肢としての表示名（どちらの言語でも読めるよう自言語で表記）</summary>
    public static string DisplayName(this AppLanguage l) => l == AppLanguage.Ja ? "日本語" : "English";

    /// <summary>日本語と英語の文言から、現在の言語のものを選ぶ</summary>
    public static string Pick(this AppLanguage l, string ja, string en) => l == AppLanguage.Ja ? ja : en;

    /// <summary>鈴の頭上に出す記号の表示文字列</summary>
    public static string? EmoteText(this AppLanguage l, Emote e) => e switch
    {
        Emote.None => null,
        Emote.Stretch => l.Pick("ん〜", "Mmm~"),
        Emote.Munch => l.Pick("もぐもぐ", "Nom nom"),
        Emote.Yummy => l.Pick("おいしい♪", "Yummy♪"),
        Emote.Hungry => l.Pick("ぐぅ…", "Grumble…"),
        Emote.Yawn => l.Pick("ふぁ…", "Yawn…"),
        _ => e.RawText(),
    };

    /// <summary>コントロールパネルに出す「いまの様子」</summary>
    public static string ActivityText(this AppLanguage l, Activity a) => a switch
    {
        Activity.Idle => l.Pick("のんびり立っている", "Standing around"),
        Activity.Walk => l.Pick("お散歩中", "Taking a walk"),
        Activity.LookAround => l.Pick("きょろきょろしている", "Looking around"),
        Activity.TurnAway => l.Pick("あっちを見ている", "Looking the other way"),
        Activity.Doze => l.Pick("うとうとしている", "Dozing off"),
        Activity.Sit => l.Pick("座っている", "Sitting"),
        Activity.Sleep => l.Pick("眠っている", "Sleeping"),
        Activity.Stretch => l.Pick("伸びをしている", "Stretching"),
        Activity.Joy => l.Pick("ごきげん", "In a good mood"),
        Activity.GoToEdge => l.Pick("画面の端へ向かっている", "Heading to the screen edge"),
        Activity.CrossScreen => l.Pick("隣の画面へお出かけ中", "Heading over to the other screen"),
        Activity.PlayBall => l.Pick("ボールで遊んでいる", "Playing with a ball"),
        Activity.JumpUp => l.Pick("窓に跳び乗ろうとしている", "About to hop onto a window"),
        Activity.JumpDown => l.Pick("飛び降りようとしている", "About to jump down"),
        Activity.Climb => l.Pick("よじ登っている", "Climbing"),
        Activity.Hang => l.Pick("ぶら下がっている", "Hanging"),
        Activity.React => l.Pick("反応している", "Reacting"),
        Activity.Dragged => l.Pick("つままれている", "Being carried"),
        Activity.Falling => l.Pick("落ちている", "Falling"),
        Activity.Rest => l.Pick("ひと休みしている", "Taking a break"),
        Activity.Interact => l.Pick("置いてある物を見に行っている", "Checking out something nearby"),
        Activity.Eat => l.Pick("ごはんを食べている", "Eating"),
        Activity.PrepareMeal => l.Pick("ごはんの用意をしている", "Getting a meal ready"),
        Activity.Nap => l.Pick("お昼寝中", "Taking a nap"),
        Activity.WakeUp => l.Pick("起きたところ", "Just woke up"),
        Activity.Groom => l.Pick("身支度をしている", "Getting ready for the day"),
        _ => "",
    };

    /// <summary>置く物の名前</summary>
    public static string ObjectName(this AppLanguage l, ObjectKind k) =>
        k.Food() is { } f ? l.Pick(f.NameJa, f.NameEn) : k == ObjectKind.Desk ? l.Pick("机", "Desk") : l.Pick("椅子", "Chair");

    /// <summary>生活の出来事に合わせた鈴のひとこと（null なら何も言わない）</summary>
    public static string? LifeNoticeText(this AppLanguage l, MascotSimulation.LifeNotice n) => n.Kind switch
    {
        MascotSimulation.NoticeKind.GoingToSleep => l.Pick("そろそろ寝ますね。おやすみなさい…", "Time for bed. Good night…"),
        MascotSimulation.NoticeKind.WokeUp => l.Pick("ふぁ…おはようございます！", "Yawn… Good morning!"),
        MascotSimulation.NoticeKind.Grooming => l.Pick("身支度しなきゃ", "Let me get ready"),
        MascotSimulation.NoticeKind.Napping => l.Pick("ちょっとだけ、お昼寝…", "Just a little nap…"),
        MascotSimulation.NoticeKind.Preparing => n.Object.Food()?.IsSnack == true
            ? l.Pick("おやつにしようかな♪", "Snack time♪") : l.Pick("ごはんの用意をしますね", "Let me get a meal ready"),
        MascotSimulation.NoticeKind.StartedEating => l.Pick("いただきます！", "Let's eat!"),
        MascotSimulation.NoticeKind.Ate => n.Favorite
            ? l.Pick("おいしかった〜！ごちそうさまでした♪", "That was delicious! Thank you♪") : l.Pick("ごちそうさまでした", "Thanks for the meal"),
        MascotSimulation.NoticeKind.SkippedMeal => n.Slot == LifeEvent.Snack
            ? l.Pick("おやつは…まだいいかな", "No snack for me yet") : l.Pick("まだお腹いっぱいです", "I'm still full"),
        MascotSimulation.NoticeKind.MealInterrupted => l.Pick("あっ、まだ食べてたのに…", "Hey, I was still eating…"),
        MascotSimulation.NoticeKind.FoundFood => n.Favorite
            ? l.Pick($"わぁ、{l.ObjectName(n.Object)}！", $"Wow, {l.ObjectName(n.Object)}!")
            : l.Pick($"あ、{l.ObjectName(n.Object)}だ", $"Oh, {l.ObjectName(n.Object)}"),
        _ => null,
    };
}
