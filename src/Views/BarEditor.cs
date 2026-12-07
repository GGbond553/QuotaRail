using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace QuotaRail;

internal sealed class BarEditor : StackPanel
{
    private readonly BarGlyph _preview = new(editor: true) { Height = 132, Focusable = true, Cursor = Cursors.SizeAll };
    private readonly ComboBox _band = DashboardWindow.Combo([], 0);
    private readonly ComboBox _period = DashboardWindow.Combo(["自动", "5 小时", "周额度", "月额度"], 0);
    private readonly ComboBox _count;
    private readonly CheckBox _labels, _numbers, _rounded;
    private readonly TextBox _fill = new() { MaxLength = 7, ToolTip = "#RRGGBB" };
    private readonly TextBox _track = new() { MaxLength = 7, ToolTip = "#RRGGBB" };
    private readonly (Slider Slider, TextBlock Value)[] _geometry = new (Slider, TextBlock)[4];
    private readonly bool _showUsed;
    private int _selected;
    private bool _syncing;
    private Vector? _grab;

    public BarLayout Draft { get; private set; }
    public bool Edited { get; private set; }
    public bool ColorsValid => ValidColor(_fill.Text) && ValidColor(_track.Text);

    public BarEditor(BarLayout layout, bool showUsed)
    {
        Draft = layout;
        _showUsed = showUsed;
        var header = Ui.Columns(Ui.Star, GridLength.Auto);
        header.Children.Add(Ui.Label("进度条样式", 15, Ui.Text, true));
        _count = DashboardWindow.Combo(["一条", "两条", "三条"], layout.Count - 1);
        _count.Width = 110;
        Ui.Name(_count, L.T("进度条数量", "Number of bars"));
        Ui.Add(header, _count, 1);
        Children.Add(header);

        var columns = Ui.Columns(Ui.Star, new GridLength(16), new GridLength(1.12, GridUnitType.Star));
        columns.Margin = new Thickness(0, 12, 0, 0);
        var preview = new StackPanel();
        preview.Children.Add(new Border { Background = Ui.Canvas, BorderBrush = Ui.Line, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10), Child = _preview });
        var hint = Ui.Wrapped("拖动预览中的进度条，或用滑杆微调。", 11);
        hint.Margin = new Thickness(0, 7, 0, 5);
        preview.Children.Add(hint);
        _labels = DashboardWindow.Check("显示标签", layout.ShowLabel);
        _numbers = DashboardWindow.Check("显示百分比", layout.ShowValue);
        _rounded = DashboardWindow.Check("圆润端点", layout.Rounded);
        var options = new WrapPanel();
        foreach (var check in new[] { _labels, _numbers, _rounded })
        {
            check.Margin = new Thickness(0, 4, 12, 4);
            check.Click += (_, _) =>
            {
                Draft = Draft with { ShowLabel = _labels.IsChecked == true, ShowValue = _numbers.IsChecked == true, Rounded = _rounded.IsChecked == true };
                Edited = true;
                Draw();
            };
            options.Children.Add(check);
        }
        preview.Children.Add(options);
        var reset = Ui.Button("恢复默认布局", () =>
        {
            Draft = Draft with { Bands = BarLayout.Defaults(Draft.Count), ShowLabel = true, ShowValue = true, Rounded = true };
            _labels.IsChecked = _numbers.IsChecked = _rounded.IsChecked = true;
            Edited = true;
            Sync();
        }, "Plain");
        reset.HorizontalAlignment = HorizontalAlignment.Left;
        preview.Children.Add(reset);
        columns.Children.Add(preview);

        var controls = new StackPanel();
        controls.Children.Add(RingEditor.Field("所选进度条", _band));
        controls.Children.Add(RingEditor.Field("绑定周期", _period));
        AddTrack(0, "横向", band => band.X, (band, value) => band with { X = value });
        AddTrack(1, "纵向", band => band.Y, (band, value) => band with { Y = value });
        AddTrack(2, "长度", band => band.Length, (band, value) => band with { Length = value });
        AddTrack(3, "轨道粗细", band => band.Thickness, (band, value) => band with { Thickness = value });
        var colors = Ui.Columns(Ui.Star, new GridLength(8), Ui.Star);
        colors.Children.Add(RingEditor.Field("填充色", _fill));
        Ui.Add(colors, RingEditor.Field("轨道色", _track), 2);
        controls.Children.Add(colors);
        controls.Children.Add(Ui.Wrapped(L.T("颜色用 #RRGGBB，留空使用主题色。", "Use #RRGGBB or leave blank for theme colors."), 11));
        Ui.Add(columns, controls, 2);
        Children.Add(columns);

        _count.SelectionChanged += (_, _) =>
        {
            if (_syncing || _count.SelectedIndex < 0) return;
            Draft = Draft.SwitchCount(_count.SelectedIndex + 1);
            _selected = Math.Min(_selected, Draft.Count - 1);
            Edited = true;
            Sync();
        };
        _band.SelectionChanged += (_, _) =>
        {
            if (_syncing || _band.SelectedIndex < 0) return;
            _selected = _band.SelectedIndex;
            Sync();
        };
        _period.SelectionChanged += (_, _) =>
        {
            if (!_syncing && _period.SelectedIndex >= 0) SetBand(Current with { Period = RingLayout.Periods[_period.SelectedIndex] });
        };
        _fill.TextChanged += (_, _) => SetColor(_fill, true);
        _track.TextChanged += (_, _) => SetColor(_track, false);
        Ui.Name(_preview, "进度条拖拽预览");
        _preview.MouseLeftButtonDown += (_, args) =>
        {
            var point = args.GetPosition(_preview);
            int hit = _preview.HitBand(point);
            if (hit < 0) return;
            _selected = hit;
            _grab = _preview.ToArt(point) - new Point(Current.X, Current.Y);
            _preview.Focus();
            _preview.CaptureMouse();
            args.Handled = true;
            Sync();
        };
        _preview.MouseMove += (_, args) =>
        {
            if (_grab is not Vector offset || args.LeftButton != MouseButtonState.Pressed) return;
            var point = _preview.ToArt(args.GetPosition(_preview)) - offset;
            SetBand(Current with { X = Math.Round(point.X, 1), Y = Math.Round(point.Y, 1) });
        };
        _preview.MouseLeftButtonUp += (_, _) => _preview.ReleaseMouseCapture();
        _preview.LostMouseCapture += (_, _) => _grab = null;
        Sync();

        void AddTrack(int index, string name, Func<BarBand, double> get, Func<BarBand, double, BarBand> set)
        {
            var slider = new Slider { TickFrequency = 1, IsSnapToTickEnabled = true };
            var current = Ui.Label("", 11, Ui.Muted);
            _geometry[index] = (slider, current);
            controls.Children.Add(RingEditor.Track(name, slider, current));
            slider.ValueChanged += (_, _) =>
            {
                if (_syncing || get(Current) == slider.Value) return;
                SetBand(set(Current, slider.Value));
            };
        }
    }

    private BarBand Current => Draft.Bands[_selected];

    private void SetColor(TextBox input, bool fill)
    {
        if (_syncing) return;
        string color = input.Text.Trim();
        bool valid = ValidColor(color);
        input.BorderBrush = valid ? Ui.Line : Ui.Danger;
        if (valid) SetBand(fill ? Current with { Fill = color } : Current with { Track = color }, sync: false);
    }

    private static bool ValidColor(string color) => string.IsNullOrWhiteSpace(color) || BarBand.Hex(color.Trim());

    private void SetBand(BarBand next, bool sync = true)
    {
        var band = next.Validate();
        if (band == Current) return;
        var bands = Draft.Bands.ToArray();
        bands[_selected] = band;
        Draft = Draft with { Bands = bands };
        Edited = true;
        if (sync) Sync(); else Draw();
    }

    private void Sync()
    {
        _syncing = true;
        if (_band.Items.Count != Draft.Count)
            _band.ItemsSource = Enumerable.Range(1, Draft.Count).Select(n => L.T($"进度条 {n}", $"Bar {n}")).ToArray();
        _band.SelectedIndex = _selected;
        _period.SelectedIndex = Array.IndexOf(RingLayout.Periods, Current.Period);
        _fill.Text = Current.Fill;
        _track.Text = Current.Track;
        _fill.BorderBrush = _track.BorderBrush = Ui.Line;
        SetTrack(0, 0, BarLayout.ArtWidth - Current.Length, Current.X);
        SetTrack(1, 0, BarLayout.ArtHeight - BarLayout.CaptionHeight - Current.Thickness, Current.Y);
        SetTrack(2, 34, 220, Current.Length);
        SetTrack(3, 2, 16, Current.Thickness);
        _syncing = false;
        Draw();
    }

    private void SetTrack(int index, double min, double max, double value)
    {
        var (slider, label) = _geometry[index];
        slider.Minimum = min;
        slider.Maximum = max;
        slider.Value = value;
        label.Text = $"{value:0.#}";
    }

    private void Draw()
    {
        double[] values = [.24, .48, .64];
        var readings = Draft.Bands.Select((band, index) =>
        {
            int period = Array.IndexOf(RingLayout.Periods, band.Period) - 1;
            int slot = period is >= 0 and < 3 ? period : index;
            string[] labels = [L.T("5 小时", "5h"), L.T("周"), L.T("月")];
            double value = _showUsed ? values[slot] : 1 - values[slot];
            return new BarReading(labels[slot], $"{value * 100:0}%", value);
        }).ToArray();
        _preview.Present(Draft, readings, selected: _selected);
    }
}
