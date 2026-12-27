using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Text.Json.Nodes;
using SystemBG.Data.Catalog;
using SystemBG.Data.Settings;
using SystemBG.Desktop.Binding;

namespace SystemBG.App;

/// <summary>알림 영역 아이콘. 상주 프로그램의 유일한 조작 창구다(설정 창은 이후 단계).</summary>
internal sealed class TrayIcon : IDisposable
{
    private static readonly (string Id, string Name)[] Modes = [("topdown", "위에서 보기"), ("tilt", "기울여 보기")];
    private static readonly (string Id, string Name)[] Laws = [("linear", "실제 선형"), ("piecewise", "가독성 압축")];
    private static readonly (string Id, string Name)[] Monitors = [("primary", "주 모니터만"), ("all", "모든 모니터에 따로"), ("span", "모든 모니터에 이어서")];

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
        app.StatusChanged += Refresh;
        Refresh();
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }

    private void Refresh()
    {
        _icon.Text = $"System BG - {_app.Status}";
        bool degraded = _app.Layers.State == BindingState.Degraded;
        if (degraded && !_toldDegraded)
        {
            _icon.ShowBalloonTip(
                10000, "바탕화면에 태양계를 띄우지 못했습니다", "원래 바탕화면은 그대로입니다. 5분마다 다시 시도하며, 트레이 메뉴에서 바로 시도할 수 있습니다.", ToolTipIcon.Warning);
        }

        _toldDegraded = degraded;
    }

    private void Fill(ContextMenuStrip menu)
    {
        menu.Items.Clear();
        menu.Items.Add(new ToolStripMenuItem(_app.Status) { Enabled = false });
        menu.Items.Add(new ToolStripSeparator());
        if (!_app.InSafeMode)
        {
            menu.Items.Add(Item("쉬기", () => _app.UserPaused = !_app.UserPaused, _app.UserPaused));
            menu.Items.Add(Item("바탕화면에 다시 붙이기", _app.Rebind));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(Choices("보이는 범위", SettingKeys.Preset, [.. _presets.Select(p => (p.Id, p.NameKo))]));
            menu.Items.Add(Choices("거리", "view.scaleLaw", Laws));
            menu.Items.Add(Choices("시점", "view.mode", Modes));
            menu.Items.Add(Choices("모니터", SettingKeys.Monitors, Monitors));
            bool interactive = _app.Setting<bool>(SettingKeys.Interaction);
            menu.Items.Add(Item("마우스로 천체 고르기", () => _app.Change(SettingKeys.Interaction, !interactive), interactive));
            menu.Items.Add(new ToolStripSeparator());
        }
        else
        {
            menu.Items.Add(Item("안전 모드를 끝내고 다시 시도", _app.Rebind));
        }

        menu.Items.Add(Item("기록 폴더 열기", () => Process.Start(new ProcessStartInfo(_logDir) { UseShellExecute = true })?.Dispose()));
        menu.Items.Add(Item("끝내기", _app.Quit));
    }

    private ToolStripMenuItem Choices(string name, string key, IReadOnlyList<(string Id, string Name)> choices)
    {
        string current = _app.Setting<string>(key);
        var parent = new ToolStripMenuItem(name);
        foreach ((string id, string label) in choices)
            parent.DropDownItems.Add(Item(label, () => _app.Change(key, JsonValue.Create(id)), id == current));
        return parent;
    }

    private static ToolStripMenuItem Item(string text, Action act, bool isChecked = false)
    {
        var item = new ToolStripMenuItem(text) { Checked = isChecked };
        item.Click += (_, _) => act();
        return item;
    }

    /// <summary>태양과 궤도 하나, 행성 하나. 밝은 작업 표시줄에서도 보이도록 어두운 바탕을 깐다.</summary>
    private static Icon Draw()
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
