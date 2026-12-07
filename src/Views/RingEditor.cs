using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace QuotaRail;

internal sealed class RingEditor : StackPanel
{
    private readonly RingGlyph _preview = new(editor: true) { Height = 144, Focusable = true, Cursor = Cursors.SizeAll };
    private readonly ComboBox _layer = new();
    private readonly ComboBox _period;
    private readonly Button[] _presets = new Button[3];
    private readonly Slider _x = new() { TickFrequency = 1, IsSnapToTickEnabled = true };
    private readonly Slider _y = new() { TickFrequency = 1, IsSnapToTickEnabled = true };
    private readonly Slider _size = new() { Minimum = 3, Maximum = 22, TickFrequency = 0.25, IsSnapToTickEnabled = true };
    private readonly TextBlock _xValue = Ui.Label("", 11, Ui.Muted);
    private readonly TextBlock _yValue = Ui.Label("", 11, Ui.Muted);
    private readonly TextBlock _sizeValue = Ui.Label("", 11, Ui.Muted);
    private readonly TextBlock _caption = Ui.Label("", 11, Ui.Muted);
    private readonly bool _showUsed;
    private RingLayout _draft;
    private int _selected;
    private bool _syncing;
    private Vector? _grab;

    public RingLayout Draft => _draft;
    public bool Edited { get; private set; }

    public RingEditor(RingLayout layout, bool showUsed)
    {
        _draft = layout;
        _showUsed = showUsed;
        var header = Ui.Columns(Ui.Star, GridLength.Auto);
        header.Children.Add(Ui.Label("圆环样式", 15, Ui.Text, true));
        var presets = new StackPanel { Orientation = Orientation.Horizontal };
        for (int i = 0; i < _presets.Length; i++)
        {
            int count = i + 1;
            var button = Ui.Button(RingLayout.Name(count), () =>
            {
                if (_draft.Count == count) return;
                _draft = _draft.SwitchCount(count);
                _selected = Math.Min(_selected, count - 1);
                Edited = true;
                Sync();
            }, "Plain");
            button.MinWidth = 52;
            button.Padding = new Thickness(8, 3, 8, 3);
            _presets[i] = button;
            presets.Children.Add(button);
        }
        Ui.Add(header, new Border { Background = Ui.Raised, CornerRadius = new CornerRadius(8), Child = presets }, 1);
        Children.Add(header);

        var columns = Ui.Columns(Ui.Star, new GridLength(14), new GridLength(1.05, GridUnitType.Star));
        columns.Margin = new Thickness(0, 12, 0, 5);
        var preview = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var canvas = new Border
        {
            Child = _preview, Background = Ui.Canvas, BorderBrush = Ui.Line, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10), Padding = new Thickness(4)
        };
        preview.Children.Add(canvas);
        _caption.Margin = new Thickness(0, 5, 0, 0);
        _caption.HorizontalAlignment = HorizontalAlignment.Center;
        preview.Children.Add(_caption);
        columns.Children.Add(preview);
        var controls = new StackPanel();
        _period = DashboardWindow.Combo(["自动", "5 小时", "周额度", "月额度"], 0);
        controls.Children.Add(Field("所选圆环", _layer));
        controls.Children.Add(Field("绑定周期", _period));
        controls.Children.Add(Track("横向", _x, _xValue));
        controls.Children.Add(Track("纵向", _y, _yValue));
        controls.Children.Add(Track("直径", _size, _sizeValue));
        Ui.Add(columns, controls, 2);
        Children.Add(columns);
        var footer = Ui.Columns(Ui.Star, GridLength.Auto);
        footer.Children.Add(Ui.Wrapped("拖动预览中的圆环，或用滑杆微调。", 11));
        Ui.Add(footer, Ui.Button("恢复同心", () =>
        {
            var bands = RingLayout.Defaults();
            for (int i = 0; i < bands.Length; i++) bands[i] = bands[i] with { Period = _draft.Bands[i].Period };
            _draft = _draft with { Bands = bands };
            Edited = true;
            Sync();
        }, "Plain"), 1);
        Children.Add(footer);

        Ui.Name(_preview, "圆环拖拽预览");
        _layer.SelectionChanged += (_, _) =>
        {
            if (_syncing || _layer.SelectedIndex < 0) return;
            _selected = _layer.SelectedIndex;
            Sync();
        };
        _period.SelectionChanged += (_, _) =>
        {
            if (!_syncing && _period.SelectedIndex >= 0) SetBand(Current with { Period = RingLayout.Periods[_period.SelectedIndex] });
        };
        _x.ValueChanged += (_, _) => { if (!_syncing) SetBand(Current with { X = _x.Value }); };
        _y.ValueChanged += (_, _) => { if (!_syncing) SetBand(Current with { Y = _y.Value }); };
        _size.ValueChanged += (_, _) => { if (!_syncing) SetBand(Current with { Radius = _size.Value }); };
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
        _preview.KeyDown += (_, args) =>
        {
            var difference = args.Key switch
            {
                Key.Left => new Vector(-1, 0), Key.Right => new Vector(1, 0), Key.Up => new Vector(0, -1),
                Key.Down => new Vector(0, 1), _ => new Vector()
            };
            if (difference.Length == 0) return;
            if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) difference *= 5;
            SetBand(Current with { X = Current.X + difference.X, Y = Current.Y + difference.Y });
            args.Handled = true;
        };
        Sync();
    }

    private RingBand Current => _draft.Bands[_selected];

    private void SetBand(RingBand changed)
    {
        var band = changed.Validate();
        if (band == Current) return;
        var updated = _draft.Bands.ToArray();
        updated[_selected] = band;
        _draft = _draft with { Bands = updated };
        Edited = true;
        Sync();
    }

    private void Sync()
    {
        _syncing = true;
        if (_layer.Items.Count != _draft.Count) _layer.ItemsSource = Enumerable.Range(1, _draft.Count)
            .Select(index => L.T($"圆环 {index}", $"Ring {index}")).ToArray();
        _layer.SelectedIndex = _selected;
        _period.SelectedIndex = Array.IndexOf(RingLayout.Periods, Current.Period);
        _size.Value = Current.Radius;
        Limits(_x, RingLayout.ArtWidth, Current.X);
        Limits(_y, RingLayout.ArtHeight, Current.Y);
        _xValue.Text = $"{Current.X:0.#}";
        _yValue.Text = $"{Current.Y:0.#}";
        _sizeValue.Text = $"{Current.Radius * 2:0.#}";
        for (int i = 0; i < _presets.Length; i++)
        {
            bool selected = i + 1 == _draft.Count;
            _presets[i].Foreground = selected ? Ui.Accent : Ui.Muted;
            _presets[i].Background = selected ? Ui.Canvas : Brushes.Transparent;
        }
        double[] sample = [0.24, 0.48, 0.64];
        var example = _draft.Bands.Take(_draft.Count).Select((band, index) => band.Period switch
        {
            QuotaPeriod.FiveHours => 0.24, QuotaPeriod.Weekly => 0.48, QuotaPeriod.Monthly => 0.64,
            _ => sample[index]
        }).Select(value => _showUsed ? value : 1 - value).ToArray();
        _caption.Text = $"{L.T("预览", "Preview")} · {string.Join("  /  ", example.Select(value => $"{value * 100:0}%"))}";
        _preview.Present(_draft, example, [], selected: _selected);
        _syncing = false;
    }

    private void Limits(Slider slider, double span, double value)
    {
        slider.Minimum = Current.Radius + 2;
        slider.Maximum = span - Current.Radius - 2;
        slider.Value = value;
    }

    internal static UIElement Field(string name, Control control)
    {
        var row = Ui.Columns(new GridLength(91), Ui.Star);
        row.Margin = new Thickness(0, 0, 0, 4);
        row.Children.Add(Ui.Label(name, 11, Ui.Muted));
        Ui.Name(control, name);
        Ui.Add(row, control, 1);
        return row;
    }

    internal static UIElement Track(string name, Slider slider, TextBlock value)
    {
        var row = Ui.Columns(new GridLength(72), Ui.Star, new GridLength(36));
        row.Height = 25;
        row.Children.Add(Ui.Label(name, 11, Ui.Muted));
        slider.VerticalAlignment = VerticalAlignment.Center;
        slider.Margin = new Thickness(0, 0, 6, 0);
        Ui.Name(slider, name);
        Ui.Add(row, slider, 1);
        value.HorizontalAlignment = HorizontalAlignment.Right;
        Ui.Add(row, value, 2);
        return row;
    }
}
