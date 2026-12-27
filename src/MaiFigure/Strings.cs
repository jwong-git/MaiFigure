#if !CFGTEST
using System.Drawing;
#endif

namespace MaiFigure;

/// <summary>
/// UI language: English, Japanese, Traditional and Simplified Chinese. Strings are looked up by their
/// English text, so code reads naturally and a missing translation just shows English. The ghost's
/// lines live in lines.json / lines.&lt;code&gt;.json, not here.
/// </summary>
internal static class L
{
    public static readonly (string code, string name)[] Languages =
        { ("en", "English"), ("ja", "日本語"), ("zh-Hant", "繁體中文"), ("zh-Hans", "简体中文") };

    private static int _i; // 0 en, 1 ja, 2 zh-Hant, 3 zh-Hans

    public static string Code { get; private set; } = "en";
    public static event Action? Changed;

    /// <summary>Maps any code (zh-TW, zh-HK, ja-JP, ...) onto one of the four UI languages.</summary>
    public static int IndexOf(string? code)
    {
        string c = (code ?? "en").Trim().ToLowerInvariant();
        if (c.StartsWith("ja")) return 1;
        if (c is "zh-hant" or "zh-tw" or "zh-hk" or "zh-mo" || c.StartsWith("zh-hant")) return 2;
        if (c.StartsWith("zh")) return 3;
        return 0;
    }

    public static void Set(string? code)
    {
        int i = IndexOf(code);
        if (i == _i && Code == Languages[i].code) return;
        _i = i;
        Code = Languages[i].code;
        Changed?.Invoke();
    }

    public static string T(string en) =>
        _i == 0 || !Table.TryGetValue(en, out var t) ? en : t[_i - 1];

    public static string F(string en, params object[] args) => string.Format(T(en), args);

    /// <summary>A font that has the language's characters (Segoe UI has no CJK glyphs in GDI+).</summary>
    public static string Family => _i switch { 1 => "Yu Gothic UI", 2 => "Microsoft JhengHei UI", 3 => "Microsoft YaHei UI", _ => "Segoe UI" };

#if !CFGTEST
    public static Font Font(float size, bool bold = false, GraphicsUnit unit = GraphicsUnit.Point) =>
        _i == 0 && bold ? new Font("Segoe UI Semibold", size, FontStyle.Regular, unit)
                        : new Font(Family, size, bold ? FontStyle.Bold : FontStyle.Regular, unit);

    private static readonly Dictionary<(int lang, float size, bool bold), Font> _shared = new();

    /// <summary>
    /// A font kept for the life of the app, for controls and menus: one per language, size and
    /// weight, so opening the settings window again doesn't make new GDI fonts. Never dispose it.
    /// </summary>
    public static Font SharedFont(float size, bool bold = false)
    {
        var key = (_i, size, bold);
        if (!_shared.TryGetValue(key, out var f)) _shared[key] = f = Font(size, bold);
        return f;
    }
#endif

    // ---------- the built-in reminders, so they follow the language until the user edits them ----------

    private static readonly Dictionary<string, (string name, string[] lines)[]> DefaultReminders = new()
    {
        ["water"] = new[]
        {
            ("Water", new[] { "Time to drink some water!", "Hydration check! Have a sip." }),
            ("水分補給", new[] { "お水を飲む時間だよ！", "水分補給しよう！ひと口どうぞ。" }),
            ("喝水", new[] { "係時候飲啖水喇！", "補充水分！飲啖水先啦。" }),
            ("喝水", new[] { "该喝水了！", "补充水分时间！喝一口吧。" }),
            ("喝水", new[] { "該喝水了！", "補充水分時間！喝一口吧。" }), // old written zh-Hant (v1.0-1.3), still recognised
        },
        ["stretch"] = new[]
        {
            ("Stretch", new[] { "Stand up and stretch for a minute!", "Roll your shoulders, it feels nice." }),
            ("ストレッチ", new[] { "立って1分ストレッチしよう！", "肩を回すと気持ちいいよ。" }),
            ("伸展", new[] { "企起身伸展一分鐘啦！", "郁下膊頭，好舒服㗎。" }),
            ("伸展", new[] { "站起来伸展一分钟吧！", "转转肩膀，很舒服的。" }),
            ("伸展", new[] { "站起來伸展一分鐘吧！", "轉轉肩膀，很舒服的。" }), // old written zh-Hant
        },
        ["eyes"] = new[]
        {
            ("Eyes", new[] { "20-20-20: look at something far away for 20 seconds." }),
            ("目の休憩", new[] { "20-20-20：20秒間、遠くを見てね。" }),
            ("護眼", new[] { "20-20-20：望下遠處 20 秒呀。" }),
            ("护眼", new[] { "20-20-20：望向远处 20 秒。" }),
            ("護眼", new[] { "20-20-20：望向遠處 20 秒。" }), // old written zh-Hant
        },
    };

    /// <summary>
    /// Switches the built-in reminders (Water, Stretch, Eyes) that the user hasn't changed to a language.
    /// Reminders the user wrote or edited are left alone.
    /// </summary>
    /// <summary>"water", "stretch" or "eyes" for a built-in reminder nobody edited, else null.</summary>
    public static string? BuiltInReminderId(Reminder r)
    {
        foreach (var (id, variants) in DefaultReminders)
            if (variants.Any(v => v.lines.SequenceEqual(r.Lines.Select(l => l.Trim())))) return id;
        return null;
    }

    /// <returns>True when a reminder changed.</returns>
    public static bool LocalizeReminders(SettingsConfig s, string code)
    {
        int to = IndexOf(code);
        bool changed = false;
        foreach (var r in s.Reminders)
        {
            foreach (var variants in DefaultReminders.Values)
            {
                bool untouched = variants.Any(v => v.lines.SequenceEqual(r.Lines.Select(l => l.Trim())));
                if (!untouched) continue;
                if (r.Name != variants[to].name || !r.Lines.SequenceEqual(variants[to].lines)) changed = true;
                r.Name = variants[to].name;
                r.Lines = variants[to].lines.ToList();
                break;
            }
        }
        return changed;
    }

    // ---------- table: English -> ja, zh-Hant, zh-Hans ----------

    private static readonly Dictionary<string, string[]> Table = new()
    {
        // tray
        ["Hide"] = new[] { "隠す", "隱藏", "隐藏" },
        ["Show"] = new[] { "表示", "顯示", "显示" },
        ["Say something"] = new[] { "何か話して", "說點甚麼", "说点什么" },
        // Throw and hold lines (Jerry, 2026-12-26), used by the ghost (Yukino's are in her actions.json).
        ["Where are we going?"] = new[] { "どこに行くの？", "我哋去邊呀？", "我们去哪里？" },
        ["Weeeeeee!"] = new[] { "わーーーい！", "嗚呼～～！", "呜呼～～！" },
        ["It hurts!"] = new[] { "痛いってば！", "好痛㗎！", "很痛的！" },
        ["Do something"] = new[] { "何かして", "做點動作", "做点动作" },
        ["Nap now"] = new[] { "お昼寝する", "小睡一下", "小睡一下" },
        ["Settings..."] = new[] { "設定…", "設定…", "设置…" },
        ["Bring back to screen"] = new[] { "画面に呼び戻す", "叫回螢幕", "叫回屏幕" },
        ["Quit"] = new[] { "終了", "結束", "退出" },
        // bubble
        ["Reminder"] = new[] { "リマインダー", "提醒", "提醒" },
        ["Hi! This is how I talk."] = new[] { "やあ！こんなふうに話すよ。", "你好！我說話是這樣的。", "你好！我说话是这样的。" },
        // window frame
        ["MaiFigure settings"] = new[] { "MaiFigure の設定", "MaiFigure 設定", "MaiFigure 设置" },
        ["General"] = new[] { "一般", "一般", "常规" },
        ["Behaviour"] = new[] { "動き", "行為", "行为" },
        ["Chat"] = new[] { "おしゃべり", "聊天", "聊天" },
        ["Reminders"] = new[] { "リマインダー", "提醒", "提醒" },
        ["About"] = new[] { "情報", "關於", "关于" },
        ["Changes apply when you press Save."] = new[] { "「保存」を押すと反映されます。", "按「儲存」後生效。", "按“保存”后生效。" },
        ["Add at least one line to every reminder."] = new[] { "各リマインダーにセリフを1つ以上入れてください。", "每個提醒至少要有一句對白。", "每个提醒至少要有一句台词。" },
        ["Cancel"] = new[] { "キャンセル", "取消", "取消" },
        ["Save"] = new[] { "保存", "儲存", "保存" },
        ["settings.json changed outside. Reload?"] = new[] { "設定ファイルが外で変更されました。再読み込みしますか？", "設定檔已在外部變更，要重新載入嗎？", "设置文件已在外部更改，要重新加载吗？" },
        ["Reload"] = new[] { "再読み込み", "重新載入", "重新加载" },
        // units
        ["sec"] = new[] { "秒", "秒", "秒" },
        ["min"] = new[] { "分", "分鐘", "分钟" },
        ["to"] = new[] { "～", "至", "至" },
        ["{0} min"] = new[] { "{0} 分", "{0} 分鐘", "{0} 分钟" },
        // general
        ["Startup"] = new[] { "起動", "啟動", "启动" },
        ["Start with Windows"] = new[] { "Windows と一緒に起動", "隨 Windows 啟動", "随 Windows 启动" },
        ["Adds MaiFigure to your sign-in apps"] = new[] { "サインイン時に MaiFigure を起動します", "登入時自動啟動 MaiFigure", "登录时自动启动 MaiFigure" },
        ["Language"] = new[] { "言語", "語言", "语言" },
        ["The character's lines and this window"] = new[] { "キャラのセリフとこの画面", "角色的對白和這個視窗", "角色的台词和这个窗口" },
        ["Fullscreen apps"] = new[] { "全画面のアプリ", "全螢幕程式", "全屏程序" },
        ["When a game or video is fullscreen"] = new[] { "ゲームや動画が全画面のとき", "遊戲或影片全螢幕時", "游戏或视频全屏时" },
        ["Hide character"] = new[] { "隠れる", "隱藏", "隐藏" },
        ["Stay quiet"] = new[] { "静かにする", "保持安靜", "保持安静" },
        ["Look"] = new[] { "見た目", "外觀", "外观" },
        ["Theme"] = new[] { "テーマ", "主題", "主题" },
        ["Light"] = new[] { "ライト", "淺色", "浅色" },
        ["Dark"] = new[] { "ダーク", "深色", "深色" },
        ["Windows"] = new[] { "Windows", "系統", "系统" },
        ["Windows = follow your Windows setting"] = new[] { "Windows = Windows の設定に合わせる", "系統 = 跟隨 Windows 設定", "系统 = 跟随 Windows 设置" },
        ["Speech bubble style"] = new[] { "吹き出しのスタイル", "對話框樣式", "对话框样式" },
        ["Outline"] = new[] { "縁取り", "外框", "描边" },
        ["Soft"] = new[] { "ソフト", "柔和", "柔和" },
        // behaviour
        ["Moving"] = new[] { "移動", "移動", "移动" },
        ["Walk along the taskbar"] = new[] { "タスクバーを歩く", "沿工作列散步", "沿任务栏散步" },
        ["Enable Idle Animation"] = new[] { "待機アニメーションを有効にする", "啟用待機動畫", "启用待机动画" },
        ["Random jumps and moods now and then"] = new[] { "ランダムにジャンプや気分の表情をします", "隨機跳起或露出不同表情", "随机跳起或露出不同表情" },
        ["Bounce while I type"] = new[] { "入力中にはねる", "打字時跳動", "打字时跳动" },
        ["Only counts key presses, never which keys"] = new[] { "押した回数だけ数え、どのキーかは記録しません", "只計算按鍵次數，不記錄按了哪個鍵", "只计算按键次数，不记录按了哪个键" },
        ["Moods"] = new[] { "気分", "心情", "心情" },
        ["Fall asleep after no input for"] = new[] { "操作がないと眠るまで", "無操作多久後睡覺", "无操作多久后睡觉" },
        ["Get sad if I ignore it for"] = new[] { "放っておくと悲しくなるまで", "被冷落多久後會傷心", "被冷落多久后会伤心" },
        ["0 = never"] = new[] { "0 = しない", "0 = 永不", "0 = 永不" },
        // skins
        ["Skin"] = new[] { "スキン", "外觀", "外观" },
        ["Folder"] = new[] { "フォルダー", "資料夾", "文件夹" },
        ["Add .maiskin files to the skins folder"] = new[] { ".maiskin ファイルを skins フォルダーに入れてください", "把 .maiskin 檔案放進 skins 資料夾", "把 .maiskin 文件放进 skins 文件夹" },
        ["Costumes for games and apps"] = new[] { "ゲームやアプリ用の衣装", "遊戲和程式專屬服裝", "游戏和程序专属服装" },
        ["Worn while its game or app is in front"] = new[] { "そのゲームやアプリを使っている間だけ着ます", "使用該遊戲或程式時才會穿上", "使用该游戏或程序时才会穿上" },
        ["Ghost"] = new[] { "ゴースト", "小幽靈", "小幽灵" },
        ["Ghosty"] = new[] { "ゴースティ", "小幽靈", "小幽灵" },
        // characters and skins (v1.4)
        ["Characters"] = new[] { "キャラクター", "角色", "角色" },
        ["Pick who lives on your desktop."] = new[] { "デスクトップに住むキャラを選んでね。", "選擇住在桌面上的角色。", "选择住在桌面上的角色。" },
        ["Shiumai"] = new[] { "シウマイ", "燒賣", "烧卖" },
        ["Yukino"] = new[] { "潔乃", "小潔", "小洁" },
        // costume characters (looked up 2026-12-24: moegirl 高尚駿逸 / pixiv シュヴァルグラン; Nikki wiki 大喵; moegirl 管理员, JP 管理人)
        ["Cheval Grand"] = new[] { "シュヴァルグラン", "高尚駿逸", "高尚骏逸" },
        ["Endministrator"] = new[] { "管理人", "管理員", "管理员" },
        ["Momo"] = new[] { "モモ", "大喵", "大喵" },
        ["Yukino replaces Ghosty on your desktop. She has no skins yet."] = new[] {
            "潔乃がゴースティの代わりにデスクトップに出ます。スキンはまだありません。",
            "小潔會代替小幽靈出現在桌面上。暫時還沒有外觀。",
            "小洁会代替小幽灵出现在桌面上。暂时还没有外观。" },
        ["Trial: she walks, idles, talks, reminds you, can be dragged and thrown, and goes to bed when you are away."] = new[] {
            "お試し版：歩く、休む、話す、リマインド、ドラッグや投げる、離席中は寝ます。",
            "試用版：她會走路、發呆、說話、提醒你，可以拖動和拋出，你離開時會去睡覺。",
            "试用版：她会走路、发呆、说话、提醒你，可以拖动和抛出，你离开时会去睡觉。" },
        ["Trial"] = new[] { "お試し", "試用", "试用" },
        ["Coming soon"] = new[] { "近日登場", "即將推出", "即将推出" },
        ["{0} skins"] = new[] { "スキン {0} 種", "{0} 款外觀", "{0} 款外观" },
        ["\u2190 Characters"] = new[] { "\u2190 キャラクター", "\u2190 角色", "\u2190 角色" },
        ["{0} \u00b7 skins"] = new[] { "{0} \u00b7 スキン", "{0} \u00b7 外觀", "{0} \u00b7 外观" },
        ["Change skin automatically by app"] = new[] { "アプリに合わせてスキンを自動で変える", "按程式自動切換外觀", "按程序自动切换外观" },
        ["Follows the app in front; otherwise the default skin"] = new[] { "使っているアプリに合わせます（それ以外はデフォルト）", "跟隨正在使用的程式，其他時候用預設外觀", "跟随正在使用的程序，其他时候用默认外观" },
        ["The skin you pick below stays on"] = new[] { "下で選んだスキンのままです", "一直使用下面選擇的外觀", "一直使用下面选择的外观" },
        ["Your own skins"] = new[] { "自分のスキン", "自訂外觀", "自定义外观" },
        ["Skins"] = new[] { "スキン", "外觀", "外观" },
        ["Default"] = new[] { "デフォルト", "預設", "默认" },
        ["Auto"] = new[] { "自動", "自動", "自动" },
        // games and their costumes (Jerry 2026-12-22: Chinese names of each game)
        ["Endfield"] = new[] { "エンドフィールド", "終末地", "终末地" },
        ["Arknights: Endfield"] = new[] { "アークナイツ：エンドフィールド", "明日方舟：終末地", "明日方舟：终末地" },
        ["Umamusume"] = new[] { "ウマ娘", "賽馬娘", "赛马娘" },
        ["Umamusume: Pretty Derby"] = new[] { "ウマ娘 プリティーダービー", "賽馬娘 Pretty Derby", "赛马娘 Pretty Derby" },
        ["Infinity Nikki"] = new[] { "インフィニティニキ", "無限暖暖", "无限暖暖" },
        ["League"] = new[] { "LoL", "英雄聯盟", "英雄联盟" },
        ["League of Legends"] = new[] { "リーグ・オブ・レジェンド", "英雄聯盟", "英雄联盟" },
        ["Saved"] = new[] { "保存しました", "已儲存", "已保存" },
        ["Close"] = new[] { "閉じる", "關閉", "关闭" },
        // chat
        ["Talking"] = new[] { "会話", "說話", "说话" },
        ["Quiet mode"] = new[] { "おとなしいモード", "安靜模式", "安静模式" },
        ["No chatting on its own. Still answers clicks and reminders"] = new[] { "自分からは話しません。クリックとリマインダーには応えます", "不會主動聊天，但仍會回應點擊和提醒", "不会主动聊天，但仍会回应点击和提醒" },
        ["Random chat every"] = new[] { "ランダムに話す間隔", "隨機聊天間隔", "随机聊天间隔" },
        ["App reactions"] = new[] { "アプリへの反応", "程式反應", "程序反应" },
        ["React when I switch apps"] = new[] { "アプリを切り替えたら反応する", "切換程式時作出反應", "切换程序时做出反应" },
        ["Apps and lines are listed in lines.json"] = new[] { "アプリとセリフは lines ファイルにあります", "程式和對白列在 lines 檔案中", "程序和台词列在 lines 文件中" },
        ["Same app at most once every"] = new[] { "同じアプリへの反応は最短で", "同一程式最少相隔", "同一程序最少相隔" },
        ["Lines"] = new[] { "セリフ", "對白", "台词" },
        ["Everything it says"] = new[] { "話す内容すべて", "所有對白", "所有台词" },
        ["Opens lines.json in Notepad"] = new[] { "メモ帳で開きます", "用記事本開啟", "用记事本打开" },
        ["Edit lines…"] = new[] { "セリフを編集…", "編輯對白…", "编辑台词…" },
        // reminders
        ["Reminders on"] = new[] { "リマインダーを使う", "啟用提醒", "启用提醒" },
        ["Wait while you are away or in fullscreen"] = new[] { "離席中や全画面のときは待ちます", "離開或全螢幕時會等待", "离开或全屏时会等待" },
        ["Name"] = new[] { "名前", "名稱", "名称" },
        ["Every"] = new[] { "間隔", "間隔", "间隔" },
        ["Pose"] = new[] { "ポーズ", "姿勢", "姿势" },
        ["+ Add"] = new[] { "＋ 追加", "＋ 新增", "＋ 添加" },
        ["Remove"] = new[] { "削除", "移除", "删除" },
        ["\u25B6 Test now"] = new[] { "\u25B6 試す", "\u25B6 立即測試", "\u25B6 立即测试" },
        ["Edit \"{0}\""] = new[] { "「{0}」を編集", "編輯「{0}」", "编辑“{0}”" },
        ["Lines (one per line, picked at random)"] = new[] { "セリフ（1行に1つ、ランダムに選びます）", "對白（每行一句，隨機選出）", "台词（每行一句，随机选出）" },
        ["New reminder"] = new[] { "新しいリマインダー", "新提醒", "新提醒" },
        ["Time for a little break!"] = new[] { "ちょっと休憩しよう！", "唞一陣啦！", "休息一下吧！" },
        // poses (frame names shown in the reminder list)
        ["talking"] = new[] { "話す", "說話", "说话" },
        ["wave"] = new[] { "手をふる", "揮手", "挥手" },
        ["thinking"] = new[] { "考える", "思考", "思考" },
        ["surprised"] = new[] { "びっくり", "驚訝", "惊讶" },
        ["sad"] = new[] { "かなしい", "傷心", "伤心" },
        ["happy_clicked"] = new[] { "よろこぶ", "開心", "开心" },
        // about
        ["Build {0}"] = new[] { "ビルド {0}", "建置 {0}", "构建 {0}" },
        ["Version"] = new[] { "バージョン", "版本", "版本" },
        ["Character wandered off-screen?"] = new[] { "キャラが画面の外に行っちゃった？", "角色走出螢幕了？", "角色走出屏幕了？" },
        ["Bring back"] = new[] { "呼び戻す", "叫回來", "叫回来" },
        ["Settings and lines files"] = new[] { "設定とセリフのファイル", "設定和對白檔案", "设置和台词文件" },
        ["Open folder"] = new[] { "フォルダーを開く", "開啟資料夾", "打开文件夹" },
        ["Settings file"] = new[] { "設定ファイル", "設定檔", "设置文件" },
        ["Every option, in Notepad"] = new[] { "すべての設定をメモ帳で", "用記事本編輯所有選項", "用记事本编辑所有选项" },
        ["Edit file…"] = new[] { "ファイルを編集…", "編輯檔案…", "编辑文件…" },
        ["Log"] = new[] { "ログ", "記錄", "日志" },
        ["Useful when something goes wrong"] = new[] { "困ったときに役立ちます", "出問題時有用", "出问题时有用" },
        ["Open log"] = new[] { "ログを開く", "開啟記錄", "打开日志" },
        ["No account. Only the update check goes online (you can turn it off).\nTyping bounce counts key presses only, never which keys."] = new[]
        {
            "アカウント不要。ネットを使うのは更新の確認だけです（オフにできます）。\n「入力中にはねる」はキーを押した回数だけを数えます。",
            "不需帳號。只有檢查更新會上網（可以關閉）。\n打字跳動只計算按鍵次數，不記錄按了哪個鍵。",
            "无需账号。只有检查更新会联网（可以关闭）。\n打字跳动只计算按键次数，不记录按了哪个键。",
        },
        // one-click update (v2.1.0)
        ["Update"] = new[] { "更新", "更新", "更新" },
        ["Check now"] = new[] { "今すぐ確認", "立即檢查", "立即检查" },
        ["Checking…"] = new[] { "確認中…", "檢查中…", "检查中…" },
        ["Downloading… {0}%"] = new[] { "ダウンロード中… {0}%", "下載中… {0}%", "下载中… {0}%" },
        ["You have the newest version"] = new[] { "最新バージョンです", "已是最新版本", "已是最新版本" },
        ["{0} is ready to install"] = new[] { "{0} をインストールできます", "{0} 可以安裝", "{0} 可以安装" },
        ["{0} available"] = new[] { "{0} が出ました", "有新版本 {0}", "有新版本 {0}" },
        ["Check for updates once a day"] = new[] { "1日1回、更新を確認する", "每天檢查一次更新", "每天检查一次更新" },
        ["From GitHub. Nothing downloads until you press Update"] = new[] { "GitHub から。「更新」を押すまで何もダウンロードしません", "來自 GitHub。按「更新」前不會下載任何東西", "来自 GitHub。按「更新」前不会下载任何东西" },
        ["No update available."] = new[] { "更新はありません。", "沒有可用的更新。", "没有可用的更新。" },
        ["Download failed. Check your internet and try again."] = new[] { "ダウンロードに失敗しました。ネット接続を確認して、もう一度お試しください。", "下載失敗。請檢查網絡連線後再試一次。", "下载失败。请检查网络连接后再试一次。" },
        ["The download was damaged. Please try again."] = new[] { "ダウンロードしたファイルが壊れていました。もう一度お試しください。", "下載的檔案已損壞，請再試一次。", "下载的文件已损坏，请再试一次。" },
        ["Couldn't install the update. Your current version still works."] = new[] { "更新をインストールできませんでした。今のバージョンはそのまま使えます。", "無法安裝更新。目前的版本仍可正常使用。", "无法安装更新。当前版本仍可正常使用。" },
        ["Download manually"] = new[] { "手動でダウンロード", "手動下載", "手动下载" },
        ["MaiFigure update"] = new[] { "MaiFigure の更新", "MaiFigure 更新", "MaiFigure 更新" },
        ["There's a new version! Open Settings and click Update!"] = new[] { "新しいバージョンが出たよ！設定を開いて「更新」を押してね！", "有新版本呀！打開設定撳「更新」啦！", "有新版本啦！打开设置点「更新」吧！" },
        // problems
        ["I couldn't read {0} (line {1}). Still using the old one!"] = new[]
        {
            "{0} が読めなかったよ（{1} 行目）。前のを使い続けるね！",
            "我讀不到 {0}（第 {1} 行），先繼續用舊的！",
            "我读不了 {0}（第 {1} 行），先继续用旧的！",
        },
    };
}
