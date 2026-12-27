using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Text.Json.Nodes;
using OrcusSolarSystemWallpaperMachine.Data.Catalog;
using OrcusSolarSystemWallpaperMachine.Data.Settings;
using OrcusSolarSystemWallpaperMachine.Desktop.Binding;
using OrcusSolarSystemWallpaperMachine.Desktop.Input;

namespace OrcusSolarSystemWallpaperMachine.App;

/// <summary>알림 영역 아이콘. 자주 쓰는 설정은 메뉴에서 바로 바꾸고, 나머지는 설정 창에서 바꾼다.</summary>
internal sealed class TrayIcon : IDisposable
{
    private static readonly (string Id, string Ko, string En)[] Modes = [("topdown", "위에서 보기", "From above"), ("tilt", "기울여 보기", "Tilted")];
    private static readonly (string Id, string Ko, string En)[] Laws = [("linear", "실제 선형", "True linear"), ("piecewise", "가독성 압축", "Compressed for legibility")];
    private static readonly (string Id, string Ko, string En)[] Monitors =
        [("primary", "주 모니터만", "Primary monitor only"), ("all", "모든 모니터에 따로", "Every monitor separately"), ("span", "모든 모니터에 이어서", "Across all monitors")];

    private readonly DesktopApp _app;
    private readonly IReadOnlyList<ScalePreset> _presets;
    private readonly string _logDir;
    private readonly NotifyIcon _icon;
    private bool _toldDegraded;

    public TrayIcon(DesktopApp app, IReadOnlyList<ScalePreset> presets, string logDir)
    {
        (_app, _presets, _logDir) = (app, presets, logDir);
        var menu = new ContextMenuStrip();
        menu.Opening += (_, e) =>
        {
            Fill(menu);
            e.Cancel = false; // 비어 있던 메뉴는 기본으로 열리지 않는다
        };
        _icon = new NotifyIcon { Icon = Draw(), ContextMenuStrip = menu, Visible = true };
        _icon.MouseDoubleClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
                app.OpenSettings();
        };
        app.StatusChanged += Refresh;
        app.Noticed += (title, text) => _icon.ShowBalloonTip(5000, title, text, ToolTipIcon.Warning);
        Refresh();
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }

    private void Refresh()
    {
        _icon.Text = $"Orcus SolarSystem WallpaperMachine - {_app.Status}";
        bool degraded = _app.Layers.State == BindingState.Degraded;
        if (degraded && !_toldDegraded)
        {
            AppText text = _app.Text;
            _icon.ShowBalloonTip(
                10000, text["바탕화면에 태양계를 띄우지 못했습니다", "The solar system could not be shown on the desktop"],
                text["원래 바탕화면은 그대로입니다. 5분마다 다시 시도하며, 트레이 메뉴에서 바로 시도할 수 있습니다.",
                    "Your desktop is unchanged. It is retried every 5 minutes, or right away from the tray menu."], ToolTipIcon.Warning);
        }

        _toldDegraded = degraded;
    }

    private void Fill(ContextMenuStrip menu)
    {
        AppText text = _app.Text;
        menu.Items.Clear();
        menu.Items.Add(new ToolStripMenuItem(_app.Status) { Enabled = false });
        menu.Items.Add(new ToolStripSeparator());
        ToolStripMenuItem settings = Item(text["설정…", "Settings…"], _app.OpenSettings);
        settings.Font = new Font(menu.Font, FontStyle.Bold); // 아이콘을 두 번 눌렀을 때와 같은 일이다
        menu.Items.Add(settings);
        if (!_app.InSafeMode)
        {
            bool adjusting = _app.Adjusting is not null;
            string combination = _app.Setting<string>(SettingKeys.AdjustHotkey);
            ToolStripMenuItem adjust = Item(text["시점 조절 모드", "View adjust mode"], () => _app.SetAdjusting(!adjusting), adjusting);
            adjust.ShortcutKeyDisplayString = combination == Hotkey.None ? "" : Hotkey.Describe(combination);
            menu.Items.Add(adjust);
            menu.Items.Add(Item(text["시점 초기화", "Reset view"], _app.ResetView));
            if (_app.IsSimulating)
                menu.Items.Add(Item(text["현재 시각으로 돌아가기", "Return to the current time"], _app.ReturnToNow));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(Item(text["쉬기", "Pause"], () => _app.UserPaused = !_app.UserPaused, _app.UserPaused));
            menu.Items.Add(Item(text["바탕화면에 다시 붙이기", "Reattach to the desktop"], _app.Rebind));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(Choices(text["보이는 범위", "Range"], SettingKeys.Preset, [.. _presets.Select(p => (p.Id, p.NameKo, p.NameEn))]));
            menu.Items.Add(Choices(text["거리", "Distance"], SettingKeys.ScaleLaw, Laws));
            menu.Items.Add(Choices(text["보는 각도", "Angle"], "view.mode", Modes));
            menu.Items.Add(Choices(text["모니터", "Monitors"], SettingKeys.Monitors, Monitors));
            bool interactive = _app.Setting<bool>(SettingKeys.Interaction);
            menu.Items.Add(Item(text["마우스로 천체 고르기", "Pick bodies with the mouse"], () => _app.Change(SettingKeys.Interaction, !interactive), interactive));
            menu.Items.Add(new ToolStripSeparator());
        }
        else
        {
            menu.Items.Add(Item(text["안전 모드를 끝내고 다시 시도", "Leave safe mode and try again"], _app.Rebind));
        }

        menu.Items.Add(Item(text["기록 폴더 열기", "Open the log folder"], () => Process.Start(new ProcessStartInfo(_logDir) { UseShellExecute = true })?.Dispose()));
        menu.Items.Add(Item(text["끝내기", "Quit"], _app.Quit));
    }

    private ToolStripMenuItem Choices(string name, string key, IReadOnlyList<(string Id, string Ko, string En)> choices)
    {
        string current = _app.Setting<string>(key);
        AppText text = _app.Text;
        var parent = new ToolStripMenuItem(name);
        foreach ((string id, string korean, string english) in choices)
            parent.DropDownItems.Add(Item(text[korean, english], () => _app.Change(key, JsonValue.Create(id)), id == current));
        return parent;
    }

    private static ToolStripMenuItem Item(string text, Action act, bool isChecked = false)
    {
        var item = new ToolStripMenuItem(text) { Checked = isChecked };
        item.Click += (_, _) => act();
        return item;
    }

    /// <summary>태양과 궤도 하나, 행성 하나. 밝은 작업 표시줄에서도 보이도록 어두운 바탕을 깐다.</summary>
    internal static Icon Draw()
    {
        using var bitmap = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var back = new SolidBrush(Color.FromArgb(16, 18, 26));
            using var sun = new SolidBrush(Color.FromArgb(255, 205, 96));
            using var planet = new SolidBrush(Color.FromArgb(110, 170, 255));
            using var orbit = new Pen(Color.FromArgb(150, 160, 185), 1.6f);
            g.FillEllipse(back, 0, 0, 31, 31);
            g.DrawEllipse(orbit, 5, 5, 21, 21);
            g.FillEllipse(sun, 11, 11, 9, 9);
            g.FillEllipse(planet, 21, 5, 7, 7);
        }

        return Icon.FromHandle(bitmap.GetHicon()); // 프로그램이 끝날 때까지 쓰므로 따로 해제하지 않는다
    }
}
