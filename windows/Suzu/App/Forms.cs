using Suzu.Core;

namespace Suzu.App;

/// <summary>コントロールパネルに表示する状態</summary>
internal sealed class MascotStatus
{
    public bool Running { get; set; } = true;
    public string ActivityText { get; set; } = "";
    public bool BridgeConnected { get; set; }
    /// <summary>鈴のいるモニターのリフレッシュレート（Hz）</summary>
    public int RefreshRate { get; set; } = 60;
    /// <summary>つながっているモニターの中で最も高いリフレッシュレート（Hz）</summary>
    public int MaxRefreshRate { get; set; } = 60;
    /// <summary>実際に描画できている回数（1 秒あたり）</summary>
    public int MeasuredFps { get; set; }
    /// <summary>ボールが出ている</summary>
    public bool BallOut { get; set; }
    /// <summary>鈴の時刻（"7:05" など）と何日目か</summary>
    public string LifeTimeText { get; set; } = "";
    public int LifeDay { get; set; } = 1;
    /// <summary>生活状態</summary>
    public LifeState LifeState { get; set; } = new();
    /// <summary>置いてある物の数</summary>
    public int ObjectCount { get; set; }
    public event Action? Changed;
    public void NotifyChanged() => Changed?.Invoke();
}

/// <summary>共通の見た目（フォント・余白・アイコン）</summary>
internal class SuzuForm : Form
{
    public SuzuForm()
    {
        Font = Theme.UiFont(9.5f);
        AutoScaleMode = AutoScaleMode.Dpi;
        Icon = Theme.AppIcon();
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.White;
    }

    protected static Label MakeLabel(float size = 9.5f, FontStyle style = FontStyle.Regular, Color? color = null) => new()
    {
        AutoSize = true,
        Font = Theme.UiFont(size, style),
        ForeColor = color ?? Color.FromArgb(90, 90, 90),
        Margin = new Padding(0, 2, 0, 2),
    };

    protected static CheckBox MakeCheck() => new() { AutoSize = true, Margin = new Padding(0, 4, 0, 4) };

    protected static TableLayoutPanel MakeColumn() => new()
    {
        Dock = DockStyle.Fill,
        ColumnCount = 1,
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        Padding = new Padding(20),
    };

    protected static Control Divider() => new Label
    {
        AutoSize = false, Height = 1, Dock = DockStyle.Fill, BackColor = Color.FromArgb(225, 225, 225), Margin = new Padding(0, 8, 0, 8),
    };

    /// <summary>サインイン時の起動を変える。変えられなかったら理由を出す（チェックは Changed で本当の状態に戻る）</summary>
    protected static void SetLaunchAtLogin(IWin32Window owner, AppSettings settings, bool value)
    {
        settings.LaunchAtLogin = value;
        if (settings.LaunchAtLogin == value) return;
        var L = settings.Language;
        MessageBox.Show(owner, L.Pick("サインイン時の起動を変えられませんでした。もう一度試してください。", "Couldn't change the startup setting. Please try again."),
                        L.Pick("鈴", "Suzu"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }
}

/// <summary>大きさの行（ラベル・－・スライダー・＋・％）。設定画面とコントロールパネルで共通。</summary>
internal sealed class ScaleRow : FlowLayoutPanel
{
    private readonly AppSettings _settings;
    private readonly Label _label = new() { AutoSize = true, ForeColor = Color.FromArgb(90, 90, 90), Margin = new Padding(0, 8, 6, 0) };
    private readonly Button _smaller = new() { Text = "−", Width = 28, Height = 26, Margin = new Padding(0, 3, 0, 0) };
    private readonly TrackBar _track = new()
    {
        Minimum = (int)Math.Round(AppSettings.MinScale / AppSettings.ScaleStep),
        Maximum = (int)Math.Round(AppSettings.MaxScale / AppSettings.ScaleStep),
        TickFrequency = 4, SmallChange = 1, LargeChange = 5, AutoSize = false, Height = 32,
    };
    private readonly Button _larger = new() { Text = "+", Width = 28, Height = 26, Margin = new Padding(0, 3, 0, 0) };
    private readonly Label _value = new() { AutoSize = true, ForeColor = Color.FromArgb(90, 90, 90), Margin = new Padding(6, 8, 0, 0) };
    private readonly Button _standard = new() { AutoSize = true, Margin = new Padding(6, 3, 0, 0) };
    private readonly ToolTip _tip = new();
    private bool _updating;

    public ScaleRow(AppSettings settings, int trackWidth)
    {
        _settings = settings;
        AutoSize = true;
        WrapContents = false;
        Margin = Padding.Empty;
        _track.Width = trackWidth;
        Controls.AddRange(new Control[] {_label, _smaller, _track, _larger, _value, _standard});
        _track.ValueChanged += (_, _) => { if (!_updating) _settings.Scale = _track.Value * AppSettings.ScaleStep; };
        _smaller.Click += (_, _) => _settings.AdjustScale(-1);
        _larger.Click += (_, _) => _settings.AdjustScale(1);
        _standard.Click += (_, _) => _settings.Scale = 1.0;
        _settings.Changed += OnSettingsChanged;
        UpdateTexts();
    }

    private void OnSettingsChanged(string _) { if (!IsDisposed) UpdateTexts(); }

    public void UpdateTexts()
    {
        var L = _settings.Language;
        _updating = true;
        _label.Text = L.Pick("大きさ", "Size");
        _track.Value = Math.Clamp((int)Math.Round(_settings.Scale / AppSettings.ScaleStep), _track.Minimum, _track.Maximum);
        _value.Text = $"{(int)Math.Round(_settings.Scale * 100)}%";
        _smaller.Enabled = _settings.Scale > AppSettings.MinScale;
        _larger.Enabled = _settings.Scale < AppSettings.MaxScale;
        _tip.SetToolTip(_smaller, L.Pick("小さくする", "Smaller"));
        _tip.SetToolTip(_larger, L.Pick("大きくする", "Larger"));
        _standard.Text = L.Pick("標準", "Reset");
        _standard.Enabled = Math.Abs(_settings.Scale - 1.0) > 0.001;
        _tip.SetToolTip(_standard, L.Pick("標準の大きさ（100%）に戻す", "Reset to the standard size (100%)"));
        _track.AccessibleName = L.Pick("大きさ", "Size");
        _smaller.AccessibleName = L.Pick("小さくする", "Smaller");
        _larger.AccessibleName = L.Pick("大きくする", "Larger");
        _standard.AccessibleName = L.Pick("標準の大きさ（100%）に戻す", "Reset to the standard size (100%)");
        _updating = false;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _settings.Changed -= OnSettingsChanged; _tip.Dispose(); }
        base.Dispose(disposing);
    }
}

/// <summary>鈴の起動・停止などをまとめた操作画面</summary>
internal sealed class ControlPanelForm : SuzuForm
{
    private readonly AppSettings _settings;
    private readonly MascotStatus _status;
    private readonly Label _title = MakeLabel(16f, FontStyle.Bold, Theme.Navy);
    private readonly Label _state = MakeLabel();
    private readonly Panel _dot = new() { Size = new Size(10, 10), Margin = new Padding(0, 6, 6, 0) };
    private readonly Label _now = MakeLabel();
    private readonly Button _toggle = new() { Height = 40, Dock = DockStyle.Fill, FlatStyle = FlatStyle.Flat, ForeColor = Color.White, Margin = new Padding(0, 10, 0, 6) };
    private readonly Button _summon = new() { AutoSize = true };
    private readonly Button _chat = new() { AutoSize = true };
    private readonly Button _settingsButton = new() { AutoSize = true };
    private readonly Button _ball = new() { AutoSize = true };
    private readonly CheckBox _pause = MakeCheck();
    private readonly CheckBox _login = MakeCheck();
    private readonly CheckBox _showOnLaunch = MakeCheck();
    private readonly Label _bridge = MakeLabel(8.5f);
    private readonly Button _quit = new() { AutoSize = true, ForeColor = Color.FromArgb(200, 40, 40) };
    private readonly Updater _updater;
    private readonly UpdateBanner _updateBanner;
    private readonly LifePanel _life;
    private readonly Control _lifeDivider;
    private bool _updating;

    public ControlPanelForm(AppSettings settings, MascotStatus status, Updater updater,
                            Action onToggleRunning, Action onSummon, Action onConversation, Action onSettings, Action onQuit,
                            Action onInstallUpdate, Action onToggleBall, Action<ObjectKind> onPlace, Action onClearObjects)
    {
        _settings = settings;
        _status = status;
        _updater = updater;
        _updateBanner = new UpdateBanner(settings, updater, onInstallUpdate);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        var col = MakeColumn();
        col.MinimumSize = new Size(380, 0);

        var header = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Margin = Padding.Empty };
        var icon = new PictureBox { Image = Theme.AppIcon().ToBitmap(), SizeMode = PictureBoxSizeMode.Zoom, Size = new Size(44, 44), Margin = new Padding(0, 0, 10, 0) };
        var titleBox = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = Padding.Empty };
        var stateRow = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Margin = Padding.Empty };
        stateRow.Controls.AddRange(new Control[] {_dot, _state});
        titleBox.Controls.AddRange(new Control[] {_title, stateRow});
        header.Controls.AddRange(new Control[] {icon, titleBox});

        _toggle.FlatAppearance.BorderSize = 0;
        _toggle.Font = Theme.UiFont(11f, FontStyle.Bold);
        var buttons = new FlowLayoutPanel { AutoSize = true, Anchor = AnchorStyles.None, WrapContents = false, Margin = new Padding(0, 0, 0, 4) };
        buttons.Controls.AddRange(new Control[] {_summon, _ball, _chat, _settingsButton});

        var footer = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Dock = DockStyle.Fill, Margin = Padding.Empty };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _bridge.Anchor = AnchorStyles.Left;
        footer.Controls.Add(_bridge, 0, 0);
        footer.Controls.Add(_quit, 1, 0);

        var scaleRow = new ScaleRow(settings, 200);
        _life = new LifePanel(settings, status, onPlace, onClearObjects);
        _lifeDivider = Divider();
        col.Controls.AddRange(new Control[] {header, _updateBanner, _now, _toggle, buttons, _lifeDivider, _life, Divider(), scaleRow, _pause, _login, _showOnLaunch, Divider(), footer});
        Controls.Add(col);

        _toggle.Click += (_, _) => onToggleRunning();
        _summon.Click += (_, _) => onSummon();
        _ball.Click += (_, _) => onToggleBall();
        _chat.Click += (_, _) => onConversation();
        _settingsButton.Click += (_, _) => onSettings();
        _quit.Click += (_, _) => onQuit();
        _pause.CheckedChanged += (_, _) => { if (!_updating) _settings.Paused = _pause.Checked; };
        _login.CheckedChanged += (_, _) => { if (!_updating) SetLaunchAtLogin(this, _settings, _login.Checked); };
        _showOnLaunch.CheckedChanged += (_, _) => { if (!_updating) _settings.ShowControlPanelOnLaunch = _showOnLaunch.Checked; };
        _status.Changed += UpdateTexts;
        _settings.Changed += OnSettingsChanged;
        _updater.Changed += OnUpdateChanged;
        UpdateTexts();
    }

    private void OnSettingsChanged(string _) { if (!IsDisposed) UpdateTexts(); }

    private void OnUpdateChanged()
    {
        if (IsDisposed) return;
        SuspendLayout();
        _updateBanner.UpdateTexts();
        ResumeLayout(true);
    }

    /// <summary>状態・言語を画面に反映する</summary>
    public void UpdateTexts()
    {
        if (IsDisposed) return;
        var L = _settings.Language;
        _updating = true;
        SuspendLayout();
        Text = L.Pick("鈴 コントロールパネル", "Suzu Control Panel");
        _title.Text = L.Pick("鈴", "Suzu");
        _dot.BackColor = _status.Running ? Color.FromArgb(52, 199, 89) : Color.Gray;
        _state.Text = _status.Running
            ? (_settings.Paused ? L.Pick("表示中（一時停止）", "Visible (paused)") : L.Pick("デスクトップで活動中", "Active on the desktop"))
            : L.Pick("停止中", "Stopped");
        _now.Text = _status.Running && _status.ActivityText.Length > 0 ? L.Pick("いまの様子：", "Now: ") + _status.ActivityText : "";
        _now.Visible = _now.Text.Length > 0;
        _toggle.Text = _status.Running ? L.Pick("■  鈴を止める", "■  Stop Suzu") : L.Pick("▶  鈴を起動する", "▶  Start Suzu");
        _toggle.BackColor = _status.Running ? Color.FromArgb(142, 142, 147) : Theme.Accent;
        // 動いている間は、Enter で誤って止めないようにする
        AcceptButton = _status.Running ? null : _toggle;
        _summon.Text = L.Pick("呼ぶ", "Call");
        _summon.Enabled = _status.Running;
        _ball.Text = _status.BallOut ? L.Pick("ボールをしまう", "Put Ball Away") : L.Pick("ボールで遊ぶ", "Play Ball");
        _ball.Enabled = _status.Running;
        _chat.Text = L.Pick("話す", "Chat");
        _settingsButton.Text = L.Pick("設定", "Settings");
        _pause.Text = L.Pick("自律行動を一時停止（その場でじっとする）", "Pause autonomous behavior (stay still)");
        _pause.Checked = _settings.Paused;
        _pause.Enabled = _status.Running;
        _login.Text = L.Pick("Windows へのサインイン時に起動", "Launch when you sign in to Windows");
        _login.Checked = _settings.LaunchAtLogin;
        _showOnLaunch.Text = L.Pick("アプリ起動時にこの画面を表示", "Show this panel when the app opens");
        _showOnLaunch.Checked = _settings.ShowControlPanelOnLaunch;
        _bridge.Text = _status.BridgeConnected ? L.Pick("鈴秘書：接続中", "Suzu Secretary: connected") : L.Pick("鈴秘書：未接続", "Suzu Secretary: not connected");
        _quit.Text = L.Pick("アプリを終了", "Quit app");
        _updateBanner.UpdateTexts();
        _life.Visible = _lifeDivider.Visible = _status.Running && _settings.LifeEnabled;
        _life.UpdateTexts();
        ResumeLayout(true);
        _updating = false;
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        // 開いた直後に「止める」が選ばれていると、Enter・Space で止まってしまう
        if (_status.Running) _summon.Select();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // 閉じてもアプリは終了しない（通知領域のアイコンから再び開ける）
        if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); return; }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _status.Changed -= UpdateTexts; _settings.Changed -= OnSettingsChanged; _updater.Changed -= OnUpdateChanged; }
        base.Dispose(disposing);
    }
}

/// <summary>コントロールパネル上部の「新しいバージョン」のお知らせ（何もなければ隠れる）</summary>
internal sealed class UpdateBanner : TableLayoutPanel
{
    private readonly AppSettings _settings;
    private readonly Updater _updater;
    private readonly Label _text = new() { AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = Theme.Navy, Margin = new Padding(0, 0, 8, 0) };
    private readonly Button _action = new() { AutoSize = true, Anchor = AnchorStyles.Right, Margin = Padding.Empty };

    public UpdateBanner(AppSettings settings, Updater updater, Action onInstall)
    {
        _settings = settings;
        _updater = updater;
        AutoSize = true;
        ColumnCount = 2;
        Dock = DockStyle.Fill;
        BackColor = Theme.SuzuBubble;
        Padding = new Padding(10, 8, 10, 8);
        Margin = new Padding(0, 10, 0, 0);
        ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _text.MaximumSize = new Size(240, 0);
        Controls.Add(_text, 0, 0);
        Controls.Add(_action, 1, 0);
        _action.Click += (_, _) =>
        {
            if (_updater.State == UpdateState.Ready) onInstall();
            else if (_updater.State == UpdateState.Available) _updater.OpenReleasePage();
        };
        UpdateTexts();
    }

    public void UpdateTexts()
    {
        var L = _settings.Language;
        var st = _updater.State;
        Visible = st is UpdateState.Downloading or UpdateState.Ready or UpdateState.Available;
        _text.Text = _updater.Describe(L);
        _action.Visible = st is UpdateState.Ready or UpdateState.Available;
        _action.Text = st == UpdateState.Ready ? L.Pick("再起動して更新", "Restart to update") : L.Pick("ダウンロード…", "Download…");
    }
}

/// <summary>設定画面</summary>
internal sealed class SettingsForm : SuzuForm
{
    private readonly AppSettings _settings;
    private readonly MascotStatus _status;
    private readonly Label _fpsLabel = MakeLabel();
    private readonly ComboBox _fps = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220 };
    private readonly Label _fpsNow = MakeLabel();
    private List<int> _fpsValues = new();
    private readonly List<string> _missingAssets;
    private readonly Label _langHeader = MakeLabel(9.5f, FontStyle.Bold, Theme.Navy);
    private readonly ComboBox _language = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 160 };
    private readonly TabControl _tabs = new() { Dock = DockStyle.Fill, Padding = new Point(14, 6) };
    private readonly TabPage _appearanceTab = new();
    private readonly TabPage _behaviorTab = new();
    private readonly TabPage _appTab = new();
    private AppLanguage? _fittedLanguage;
    private readonly Label _opacityLabel = MakeLabel();
    private readonly TrackBar _opacity = new() { Minimum = 6, Maximum = 20, TickFrequency = 2, SmallChange = 1, LargeChange = 2, Width = 240, AutoSize = false, Height = 32 };
    private readonly Label _opacityValue = MakeLabel();
    private readonly CheckBox _onTop = MakeCheck();
    private readonly Label _sizeNote = MakeLabel(8.5f);
    private readonly Label _speedLabel = MakeLabel();
    private readonly TrackBar _speed = new() { Minimum = 5, Maximum = 20, TickFrequency = 5, SmallChange = 1, LargeChange = 5, Width = 240, AutoSize = false, Height = 32 };
    private readonly Label _speedValue = MakeLabel();
    private readonly Button _reset = new() { AutoSize = true, Margin = new Padding(0, 4, 0, 0) };
    private readonly Label _behaviorHeader = MakeLabel(9.5f, FontStyle.Bold, Theme.Navy);
    private readonly CheckBox _interact = MakeCheck();
    private readonly CheckBox _pause = MakeCheck();
    private readonly CheckBox _ballPlay = MakeCheck();
    private readonly Label _lifeHeader = MakeLabel(9.5f, FontStyle.Bold, Theme.Navy);
    private readonly CheckBox _lifeEnabled = MakeCheck();
    private readonly Label _lifeLengthLabel = MakeLabel();
    private readonly ComboBox _lifeLength = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
    private readonly Label _lifeCycleLabel = MakeLabel();
    private readonly NumericUpDown _lifeCycle = new() { Minimum = (decimal)LifeCycleConfig.MinCycle, Maximum = (decimal)LifeCycleConfig.MaxCycle, Increment = 5, Width = 70 };
    private readonly Label _lifeSleepLabel = MakeLabel();
    private readonly NumericUpDown _lifeSleep = new() { Minimum = 1, Maximum = 720, Width = 70 };
    private readonly FlowLayoutPanel _lifeCustomRow = new() { AutoSize = true, WrapContents = false, Margin = new Padding(0, 4, 0, 0) };
    private readonly CheckBox _lifeAdvance = MakeCheck();
    private readonly Label _lifeNote = MakeLabel(8.5f);
    private readonly Label _tempHeader = MakeLabel(9.5f, FontStyle.Bold, Theme.Navy);
    private readonly CheckBox _mirror = MakeCheck();
    private readonly CheckBox _placeholders = MakeCheck();
    private readonly Label _tempNote = MakeLabel(8.5f);
    private readonly Label _startupHeader = MakeLabel(9.5f, FontStyle.Bold, Theme.Navy);
    private readonly CheckBox _login = MakeCheck();
    private readonly Label _missingHeader = MakeLabel(9.5f, FontStyle.Bold, Theme.Navy);
    private readonly TextBox _missing = new() { ReadOnly = true, Multiline = true, BorderStyle = BorderStyle.None, BackColor = Color.White, Width = 420, Height = 48, ForeColor = Color.Gray };
    private readonly Label _appHeader = MakeLabel(9.5f, FontStyle.Bold, Theme.Navy);
    private readonly Label _version = MakeLabel();
    private readonly Label _updateState = MakeLabel(8.5f);
    private readonly Button _updateButton = new() { AutoSize = true, Margin = new Padding(0, 4, 0, 0) };
    private readonly CheckBox _autoUpdate = MakeCheck();
    private readonly Updater _updater;
    private bool _updating;

    public SettingsForm(AppSettings settings, MascotStatus status, Updater updater, List<string> missingAssets, Action onInstallUpdate)
    {
        _settings = settings;
        _status = status;
        _updater = updater;
        _missingAssets = missingAssets;
        MaximizeBox = false;
        MinimizeBox = false;

        _language.Items.AddRange(new object[] { AppLanguage.Ja.DisplayName(), AppLanguage.En.DisplayName() });
        _tempNote.MaximumSize = new Size(420, 0);

        var sizeRow = new ScaleRow(settings, 240);
        _sizeNote.MaximumSize = new Size(420, 0);
        var opacityRow = SliderRow(_opacityLabel, _opacity, _opacityValue);
        var speedRow = SliderRow(_speedLabel, _speed, _speedValue);
        var fpsRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 4, 0, 0) };
        _fpsLabel.Margin = new Padding(0, 6, 6, 0);
        _fpsNow.Margin = new Padding(8, 6, 0, 0);
        fpsRow.Controls.AddRange(new Control[] {_fpsLabel, _fps, _fpsNow});

        var lengthRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 4, 0, 0) };
        _lifeLengthLabel.Margin = new Padding(0, 6, 6, 0);
        lengthRow.Controls.AddRange(new Control[] {_lifeLengthLabel, _lifeLength});
        _lifeCycleLabel.Margin = new Padding(16, 6, 6, 0);
        _lifeSleepLabel.Margin = new Padding(12, 6, 6, 0);
        _lifeCustomRow.Controls.AddRange(new Control[] {_lifeCycleLabel, _lifeCycle, _lifeSleepLabel, _lifeSleep});
        _lifeNote.MaximumSize = new Size(420, 0);

        // 1 枚に並べると画面より縦に長くなり、下のほうに手が届かなくなる。3 つに分け、入りきらない分はスクロールする
        AddTab(_appearanceTab, sizeRow, opacityRow, _onTop, fpsRow, _sizeNote);
        AddTab(_behaviorTab, _behaviorHeader, _interact, _ballPlay, _pause, speedRow, Divider(),
               _lifeHeader, _lifeEnabled, lengthRow, _lifeCustomRow, _lifeAdvance, _lifeNote);
        var app = new List<Control>
        {
            _langHeader, _language, Divider(),
            _startupHeader, _login, Divider(),
            _appHeader, _version, _autoUpdate, _updateState, _updateButton, Divider(),
            _reset, Divider(),
            _tempHeader, _mirror, _placeholders, _tempNote,
        };
        if (_missingAssets.Count > 0) app.AddRange(new Control[] {Divider(), _missingHeader, _missing});
        AddTab(_appTab, app.ToArray());
        Controls.Add(_tabs);

        _language.SelectedIndexChanged += (_, _) => { if (!_updating) _settings.Language = _language.SelectedIndex == 1 ? AppLanguage.En : AppLanguage.Ja; };
        _opacity.ValueChanged += (_, _) => { if (!_updating) _settings.Opacity = _opacity.Value / 20.0; };
        _onTop.CheckedChanged += (_, _) => { if (!_updating) _settings.AlwaysOnTop = _onTop.Checked; };
        _speed.ValueChanged += (_, _) => { if (!_updating) _settings.MoveSpeed = _speed.Value / 10.0; };
        _reset.Click += (_, _) =>
        {
            var L = _settings.Language;
            var ok = MessageBox.Show(this,
                L.Pick("見た目と行動の設定を初期値に戻しますか？\n大きさ・速さ・生活などの設定が戻ります。言語・起動・置いた物はそのままです。",
                       "Reset appearance and behavior to defaults?\nSize, speed, daily life and similar settings go back. Language, startup and placed items stay as they are."),
                L.Pick("鈴の設定", "Suzu Settings"), MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
            if (ok == DialogResult.OK) _settings.ResetToDefaults();
        };
        _fps.SelectedIndexChanged += (_, _) =>
        {
            if (!_updating && _fps.SelectedIndex >= 0 && _fps.SelectedIndex < _fpsValues.Count) _settings.FrameRate = _fpsValues[_fps.SelectedIndex];
        };
        _status.Changed += OnStatusChanged;
        _interact.CheckedChanged += (_, _) => { if (!_updating) _settings.InteractWithWindows = _interact.Checked; };
        _ballPlay.CheckedChanged += (_, _) => { if (!_updating) _settings.AllowBallPlay = _ballPlay.Checked; };
        _lifeEnabled.CheckedChanged += (_, _) => { if (!_updating) _settings.LifeEnabled = _lifeEnabled.Checked; };
        _lifeAdvance.CheckedChanged += (_, _) => { if (!_updating) _settings.LifeAdvanceWhileClosed = _lifeAdvance.Checked; };
        _lifeLength.SelectedIndexChanged += (_, _) =>
        {
            if (_updating || _lifeLength.SelectedIndex < 0) return;
            if (_lifeLength.SelectedIndex < LifeCycleConfig.PresetMinutes.Length) _settings.SetLifePreset(LifeCycleConfig.PresetMinutes[_lifeLength.SelectedIndex]);
            else if (_settings.IsLifePreset) _settings.LifeSleepMinutes = _settings.LifeSleepMinutes + 1;   // カスタムに切り替える
        };
        _lifeCycle.ValueChanged += (_, _) => { if (!_updating) _settings.LifeCycleMinutes = (double)_lifeCycle.Value; };
        _lifeSleep.ValueChanged += (_, _) => { if (!_updating) _settings.LifeSleepMinutes = (double)_lifeSleep.Value; };
        _pause.CheckedChanged += (_, _) => { if (!_updating) _settings.Paused = _pause.Checked; };
        _mirror.CheckedChanged += (_, _) => { if (!_updating) _settings.AllowMirroring = _mirror.Checked; };
        _placeholders.CheckedChanged += (_, _) => { if (!_updating) _settings.AllowPlaceholders = _placeholders.Checked; };
        _login.CheckedChanged += (_, _) => { if (!_updating) SetLaunchAtLogin(this, _settings, _login.Checked); };
        _updateState.MaximumSize = new Size(420, 0);
        _autoUpdate.CheckedChanged += (_, _) => { if (!_updating) _settings.AutoInstallUpdates = _autoUpdate.Checked; };
        _updateButton.Click += (_, _) =>
        {
            switch (_updater.State)
            {
                case UpdateState.Ready: onInstallUpdate(); break;
                case UpdateState.Available: _updater.OpenReleasePage(); break;
                default: _updater.Check(manual: true); break;
            }
        };

        _settings.Changed += OnSettingsChanged;
        _updater.Changed += OnUpdateChanged;
        UpdateTexts();
    }

    private void OnUpdateChanged()
    {
        if (IsDisposed) return;
        SuspendLayout();
        UpdateAppSection();
        ResumeLayout(true);
    }

    /// <summary>「アプリ」の欄（バージョン・アップデート）</summary>
    private void UpdateAppSection()
    {
        var L = _settings.Language;
        var st = _updater.State;
        _appHeader.Text = L.Pick("アプリ", "App");
        _version.Text = L.Pick($"バージョン {_updater.Current}", $"Version {_updater.Current}");
        _autoUpdate.Text = L.Pick("新しいバージョンを自動で入れる（鈴が知らせてから再起動します）",
                                  "Install new versions automatically (Suzu lets you know, then restarts)");
        _autoUpdate.Checked = _settings.AutoInstallUpdates;
        var note = _updater.Describe(L);
        if (note.Length == 0)
            note = L.Pick("新しいバージョンは自動で確認し、ダウンロードします。", "New versions are checked for and downloaded automatically.");
        _updateState.Text = note;
        _updateButton.Text = st switch
        {
            UpdateState.Ready => L.Pick("再起動して更新", "Restart to update"),
            UpdateState.Available => L.Pick("ダウンロードページを開く", "Open download page"),
            _ => L.Pick("アップデートを確認", "Check for updates"),
        };
        _updateButton.Enabled = st is not (UpdateState.Checking or UpdateState.Downloading);
    }

    private static FlowLayoutPanel SliderRow(Label label, TrackBar track, Label value)
    {
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        label.Margin = new Padding(0, 8, 6, 0);
        value.Margin = new Padding(6, 8, 0, 0);
        row.Controls.AddRange(new Control[] {label, track, value});
        return row;
    }

    private void OnSettingsChanged(string _) { if (!IsDisposed) UpdateTexts(); }

    private void OnStatusChanged()
    {
        if (IsDisposed || !Visible) return;
        var values = FrameRateValues();
        if (!values.SequenceEqual(_fpsValues)) { UpdateTexts(); return; }
        UpdateFpsNow();
    }

    /// <summary>0（モニターに合わせる）＋モニターの上限までの選択肢。保存済みの値は上限を超えていても残す。</summary>
    private List<int> FrameRateValues()
    {
        int limit = Math.Max(60, _status.MaxRefreshRate);
        var list = AppSettings.FrameRateChoices.Where(v => v <= limit).ToList();
        if (_settings.FrameRate > 0 && !list.Contains(_settings.FrameRate)) { list.Add(_settings.FrameRate); list.Sort(); }
        list.Insert(0, 0);
        return list;
    }

    private void UpdateFpsNow()
    {
        var L = _settings.Language;
        _fpsNow.Text = _status.Running
            ? L.Pick($"いまの表示：{_status.MeasuredFps} fps", $"Currently: {_status.MeasuredFps} fps")
            : L.Pick("いまの表示：停止中", "Currently: stopped");
    }

    public void UpdateTexts()
    {
        var L = _settings.Language;
        _updating = true;
        SuspendLayout();
        Text = L.Pick("鈴の設定", "Suzu Settings");
        _fpsLabel.Text = L.Pick("フレームレート", "Frame rate");
        _fpsValues = FrameRateValues();
        _fps.Items.Clear();
        foreach (var v in _fpsValues)
            _fps.Items.Add(v == 0 ? L.Pick($"モニターに合わせる（{_status.RefreshRate}Hz）", $"Match monitor ({_status.RefreshRate} Hz)") : $"{v} fps");
        _fps.SelectedIndex = Math.Max(0, _fpsValues.IndexOf(_settings.FrameRate));
        UpdateFpsNow();
        _langHeader.Text = L.Pick("言語", "Language");
        _language.SelectedIndex = _settings.Language == AppLanguage.En ? 1 : 0;
        _appearanceTab.Text = L.Pick("見た目", "Appearance");
        _behaviorTab.Text = L.Pick("行動と生活", "Behavior & Life");
        _appTab.Text = L.Pick("アプリ", "App");
        _opacityLabel.Text = L.Pick("不透明度", "Opacity");
        _opacity.Value = Math.Clamp((int)Math.Round(_settings.Opacity * 20), _opacity.Minimum, _opacity.Maximum);
        _opacityValue.Text = $"{(int)Math.Round(_settings.Opacity * 100)}%";
        _onTop.Text = L.Pick("ほかのウィンドウより手前に表示", "Keep above other windows");
        _onTop.Checked = _settings.AlwaysOnTop;
        _sizeNote.Text = L.Pick("鈴の上で Ctrl キーを押しながらホイールを回しても大きさを変えられます。フレームレートは高いほど動きがなめらかになりますが、電力を少し多く使います。",
                                "You can also resize Suzu by turning the mouse wheel over Suzu while holding Ctrl. A higher frame rate makes movement smoother but uses a little more power.");
        _speedLabel.Text = L.Pick("動く速さ", "Movement speed");
        _speed.Value = Math.Clamp((int)Math.Round(_settings.MoveSpeed * 10), _speed.Minimum, _speed.Maximum);
        _speedValue.Text = "×" + _settings.MoveSpeed.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
        _reset.Text = L.Pick("見た目と行動の設定を初期値に戻す", "Reset appearance and behavior to defaults");
        _behaviorHeader.Text = L.Pick("行動", "Behavior");
        _interact.Text = L.Pick("ウィンドウの上に乗る・飛び降りる", "Climb onto and jump off windows");
        _interact.Checked = _settings.InteractWithWindows;
        _ballPlay.Text = L.Pick("ボール遊びをする（ときどき自分でボールを出して遊びます）", "Play with a ball (sometimes brings one out on her own)");
        _ballPlay.Checked = _settings.AllowBallPlay;
        _pause.Text = L.Pick("自律行動を一時停止", "Pause autonomous behavior");
        _pause.Checked = _settings.Paused;
        _lifeHeader.Text = L.Pick("生活", "Daily life");
        _lifeEnabled.Text = L.Pick("生活リズムに従って過ごす（食事・お昼寝・夜の睡眠）", "Follow a daily routine (meals, naps, sleeping at night)");
        _lifeEnabled.Checked = _settings.LifeEnabled;
        _lifeLengthLabel.Text = L.Pick("鈴の 1 日の長さ", "Length of Suzu's day");
        _lifeLength.Items.Clear();
        foreach (var m in LifeCycleConfig.PresetMinutes)
            _lifeLength.Items.Add(L.Pick($"現実の {m} 分（睡眠 {Math.Round(m / 6)} 分）", $"{m} real minutes (sleep {Math.Round(m / 6)} min)"));
        _lifeLength.Items.Add(L.Pick("カスタム", "Custom"));
        _lifeLength.SelectedIndex = _settings.IsLifePreset ? Array.IndexOf(LifeCycleConfig.PresetMinutes, _settings.LifeCycleMinutes) : LifeCycleConfig.PresetMinutes.Length;
        _lifeLength.Enabled = _settings.LifeEnabled;
        _lifeCustomRow.Visible = !_settings.IsLifePreset;
        _lifeCycleLabel.Text = L.Pick("1 日の長さ（分）", "Day length (min)");
        _lifeCycle.Value = (decimal)_settings.LifeCycleMinutes;
        _lifeSleepLabel.Text = L.Pick("夜の睡眠（分）", "Night sleep (min)");
        _lifeSleep.Maximum = (decimal)Math.Max(1, Math.Floor(_settings.LifeCycleMinutes * 0.5));
        _lifeSleep.Value = (decimal)Math.Min(_settings.LifeSleepMinutes, (double)_lifeSleep.Maximum);
        _lifeAdvance.Text = L.Pick("アプリを閉じている間も鈴の時間を進める", "Keep Suzu's time running while the app is closed");
        _lifeAdvance.Checked = _settings.LifeAdvanceWhileClosed;
        _lifeAdvance.Enabled = _settings.LifeEnabled;
        _lifeNote.Text = L.Pick("起きている間（6:00〜22:00）と夜の睡眠（22:00〜6:00）に分けて時間が進みます。机・椅子・食べ物は通知領域のメニューやコントロールパネルから置けます。",
                                "Time runs in two parts: awake (6:00–22:00) and night sleep (22:00–6:00). Place a desk, chair and food from the tray menu or the Control Panel.");
        _tempHeader.Text = L.Pick("素材が揃うまでの暫定設定", "Temporary options until the assets are ready");
        _mirror.Text = L.Pick("左向きに右向き画像を反転して使う（仮）", "Mirror the right-facing image for the left (temporary)");
        _mirror.Checked = _settings.AllowMirroring;
        _placeholders.Text = L.Pick("素材が未完成の行動も試す（立ち姿＋吹き出しで代用）", "Try behaviors with unfinished assets (standing pose + bubble)");
        _placeholders.Checked = _settings.AllowPlaceholders;
        _tempNote.Text = L.Pick("反転すると髪飾りが反対側に移るため、デザイン資料とは異なります。既定ではオフです。",
                                "Mirroring moves the hair ornament to the other side, which differs from the character sheets. Off by default.");
        _startupHeader.Text = L.Pick("起動", "Startup");
        _login.Text = L.Pick("Windows へのサインイン時に起動", "Launch when you sign in to Windows");
        _login.Checked = _settings.LaunchAtLogin;
        _missingHeader.Text = L.Pick("不足している画像素材", "Missing image assets") + $" ({_missingAssets.Count})";
        _missing.Text = string.Join(L.Pick("、", ", "), _missingAssets);
        _opacity.AccessibleName = _opacityLabel.Text;
        _speed.AccessibleName = _speedLabel.Text;
        UpdateAppSection();
        ResumeLayout(true);
        _updating = false;
        if (IsHandleCreated && _fittedLanguage != L) FitToContent();
    }

    /// <summary>見出しに、縦に並べた中身をスクロールできる形で入れる</summary>
    private void AddTab(TabPage page, params Control[] controls)
    {
        var col = MakeColumn();
        col.Dock = DockStyle.Top;
        col.Controls.AddRange(controls);
        page.BackColor = Color.White;
        page.AutoScroll = true;
        page.Controls.Add(col);
        _tabs.TabPages.Add(page);
    }

    /// <summary>窓を中身の大きさに合わせる。画面に入りきらないときは画面の高さまでにして、中をスクロールする</summary>
    private void FitToContent()
    {
        _fittedLanguage = _settings.Language;
        int width = 0, height = 0;
        foreach (TabPage page in _tabs.TabPages)
        {
            var size = page.Controls[0].GetPreferredSize(Size.Empty);
            width = Math.Max(width, size.Width);
            height = Math.Max(height, size.Height);
        }
        // 見出しと枠の分（表示の拡大率に合わせる）
        double dpi = DeviceDpi / 96.0;
        int headers = _tabs.ItemSize.Height + (int)(16 * dpi);
        var area = Screen.FromControl(this).WorkingArea;
        int chromeW = Width - ClientSize.Width, chromeH = Height - ClientSize.Height;
        MinimumSize = new Size(Math.Min((int)(400 * dpi), area.Width), Math.Min((int)(320 * dpi), area.Height));
        ClientSize = new Size(Math.Min(width + SystemInformation.VerticalScrollBarWidth + (int)(12 * dpi), area.Width - chromeW),
                              Math.Min(height + headers, area.Height - chromeH));
        Location = new Point(Math.Clamp(Left, area.Left, Math.Max(area.Left, area.Right - Width)),
                             Math.Clamp(Top, area.Top, Math.Max(area.Top, area.Bottom - Height)));
    }

    protected override void OnLoad(EventArgs e)
    {
        FitToContent();
        base.OnLoad(e);
        CenterToScreen();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); return; }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _settings.Changed -= OnSettingsChanged; _status.Changed -= OnStatusChanged; _updater.Changed -= OnUpdateChanged; }
        base.Dispose(disposing);
    }
}

/// <summary>会話画面。実際の応答は鈴秘書側が担う。</summary>
internal sealed class ConversationForm : SuzuForm
{
    private readonly AppSettings _settings;
    private readonly Label _banner = new()
    {
        Dock = DockStyle.Top, AutoSize = false, Height = 44, Padding = new Padding(8),
        BackColor = Color.FromArgb(240, 244, 255), ForeColor = Theme.Navy, TextAlign = ContentAlignment.MiddleLeft,
    };
    private readonly RichTextBox _log = new() { Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, BackColor = Color.White, DetectUrls = true };
    private readonly TextBox _input = new() { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 8, 0) };
    private readonly Button _send = new() { AutoSize = true, Margin = Padding.Empty };
    private bool _connected;

    public Action<string>? OnSend { get; set; }

    public ConversationForm(AppSettings settings)
    {
        _settings = settings;
        ClientSize = new Size(360, 420);
        MinimumSize = new Size(340, 320);

        var bottom = new TableLayoutPanel { Dock = DockStyle.Bottom, ColumnCount = 2, AutoSize = true, Padding = new Padding(10) };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.Controls.Add(_input, 0, 0);
        bottom.Controls.Add(_send, 1, 0);
        var logHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10) };
        logHost.Controls.Add(_log);

        Controls.Add(logHost);
        Controls.Add(bottom);
        Controls.Add(_banner);

        _send.Click += (_, _) => Send();
        _input.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter && !e.Shift) { e.SuppressKeyPress = true; Send(); }
        };
        _input.TextChanged += (_, _) => _send.Enabled = _input.Text.Trim().Length > 0;
        _settings.Changed += OnSettingsChanged;
        UpdateTexts();
    }

    public bool Connected
    {
        get => _connected;
        set { _connected = value; UpdateTexts(); }
    }

    private void OnSettingsChanged(string _) { if (!IsDisposed) UpdateTexts(); }

    public void UpdateTexts()
    {
        var L = _settings.Language;
        Text = L.Pick("鈴と話す", "Chat with Suzu");
        _banner.Text = L.Pick("鈴秘書はまだ接続されていません。接続すると、ここで鈴とお話しできます。",
                              "Suzu Secretary is not connected yet. Once it is, you can chat with Suzu here.");
        _banner.Visible = !_connected;
        _send.Text = L.Pick("送信", "Send");
        _send.Enabled = _input.Text.Trim().Length > 0;
        _input.PlaceholderText = L.Pick("鈴に話しかける…", "Say something to Suzu…");
    }

    public void Append(bool fromSuzu, string text)
    {
        var L = _settings.Language;
        _log.SelectionStart = _log.TextLength;
        _log.SelectionLength = 0;
        _log.SelectionAlignment = fromSuzu ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        _log.SelectionColor = fromSuzu ? Theme.Navy : Color.DimGray;
        _log.SelectionFont = Theme.UiFont(8.5f, FontStyle.Bold);
        _log.AppendText((fromSuzu ? L.Pick("鈴", "Suzu") : L.Pick("あなた", "You")) + "\n");
        _log.SelectionColor = Color.Black;
        _log.SelectionFont = Theme.UiFont(10f);
        _log.SelectionBackColor = fromSuzu ? Theme.SuzuBubble : Theme.UserBubble;
        _log.AppendText(text);
        _log.SelectionBackColor = Color.White;
        _log.AppendText("\n\n");
        _log.ScrollToCaret();
    }

    private void Send()
    {
        var t = _input.Text.Trim();
        if (t.Length == 0) return;
        Append(false, t);
        _input.Clear();
        OnSend?.Invoke(t);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); return; }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _settings.Changed -= OnSettingsChanged;
        base.Dispose(disposing);
    }
}

/// <summary>コントロールパネルの「生活」：時刻・状態のバー・家具と食べ物を置くボタン</summary>
internal sealed class LifePanel : TableLayoutPanel
{
    private readonly AppSettings _settings;
    private readonly MascotStatus _status;
    private readonly Label _time = new() { AutoSize = true, ForeColor = Theme.Navy, Margin = new Padding(0, 2, 0, 4) };
    private readonly (Label Name, ProgressBar Bar, Label Value)[] _bars;
    private readonly Button _desk = new() { AutoSize = true };
    private readonly Button _chair = new() { AutoSize = true };
    private readonly Button _food = new() { AutoSize = true };
    private readonly Button _clear = new() { AutoSize = true };
    private readonly ContextMenuStrip _foodMenu = new();
    private AppLanguage? _foodMenuLanguage;
    private readonly Label _note = new() { AutoSize = true, ForeColor = Color.Gray, Font = Theme.UiFont(8.5f), Margin = new Padding(0, 2, 0, 0) };
    private readonly Action<ObjectKind> _onPlace;

    public LifePanel(AppSettings settings, MascotStatus status, Action<ObjectKind> onPlace, Action onClear)
    {
        _settings = settings;
        _status = status;
        _onPlace = onPlace;
        AutoSize = true;
        ColumnCount = 1;
        Dock = DockStyle.Fill;
        Margin = Padding.Empty;

        var grid = new TableLayoutPanel { AutoSize = true, ColumnCount = 6, Margin = Padding.Empty };
        _bars = Enumerable.Range(0, 6).Select(_ => (
            new Label { AutoSize = true, ForeColor = Color.FromArgb(90, 90, 90), Font = Theme.UiFont(8.5f), Margin = new Padding(0, 4, 4, 0) },
            new ProgressBar { Width = 80, Height = 12, Maximum = 100, Margin = new Padding(0, 6, 4, 0) },
            new Label { AutoSize = true, ForeColor = Color.Gray, Font = Theme.UiFont(8.5f), Margin = new Padding(0, 4, 10, 0) })).ToArray();
        for (int i = 0; i < _bars.Length; i++)
        {
            int row = i / 2, c = i % 2 * 3;
            grid.Controls.Add(_bars[i].Name, c, row);
            grid.Controls.Add(_bars[i].Bar, c + 1, row);
            grid.Controls.Add(_bars[i].Value, c + 2, row);
        }
        var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 6, 0, 0) };
        buttons.Controls.AddRange(new Control[] {_desk, _chair, _food, _clear});
        Controls.Add(_time);
        Controls.Add(grid);
        Controls.Add(buttons);
        Controls.Add(_note);
        _note.MaximumSize = new Size(380, 0);

        _desk.Click += (_, _) => onPlace(ObjectKind.Desk);
        _chair.Click += (_, _) => onPlace(ObjectKind.Chair);
        _food.Click += (_, _) => _foodMenu.Show(_food, new Point(0, _food.Height));
        _clear.Click += (_, _) => onClear();
    }

    public void UpdateTexts()
    {
        var L = _settings.Language;
        var s = _status.LifeState;
        _time.Text = L.Pick($"🕒 鈴の時刻 {_status.LifeTimeText}（{_status.LifeDay} 日目）", $"🕒 Suzu's time {_status.LifeTimeText} (day {_status.LifeDay})");
        (string Ja, string En, double V)[] rows =
        [
            ("空腹", "Hunger", s.Hunger), ("満腹", "Fullness", s.Fullness), ("体力", "Energy", s.Energy),
            ("眠気", "Sleepiness", s.Sleepiness), ("機嫌", "Mood", s.Mood), ("好奇心", "Curiosity", s.Curiosity),
        ];
        for (int i = 0; i < rows.Length; i++)
        {
            _bars[i].Name.Text = L.Pick(rows[i].Ja, rows[i].En);
            _bars[i].Bar.Value = (int)Math.Round(Math.Clamp(rows[i].V, 0, 100));
            _bars[i].Value.Text = ((int)Math.Round(rows[i].V)).ToString();
            _bars[i].Bar.AccessibleName = _bars[i].Name.Text;
        }
        _desk.Text = L.Pick("机", "Desk");
        _chair.Text = L.Pick("椅子", "Chair");
        _food.Text = L.Pick("食べ物 ▾", "Food ▾");
        _clear.Text = L.Pick("片付ける", "Clear");
        _clear.Enabled = _status.ObjectCount > 0;
        // 状態は毎秒変わる。そのたびに作り直すと、開いているメニューが選べなくなる
        if (_foodMenuLanguage != L)
        {
            _foodMenuLanguage = L;
            _foodMenu.Items.Clear();
            foreach (var k in ObjectKindExtensions.Foods)
            {
                var kind = k;
                _foodMenu.Items.Add(L.ObjectName(kind), null, (_, _) => _onPlace(kind));
            }
        }
        _note.Text = L.Pick("置いた物はドラッグで動かせます。右クリックで片付けられます。", "Drag things to move them. Right-click to remove.");
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _foodMenu.Dispose();
        base.Dispose(disposing);
    }
}
