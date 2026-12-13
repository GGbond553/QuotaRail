using System.Windows;
using System.Windows.Controls;

namespace QuotaRail;

/// <summary>Small form primitives shared by the dashboard, the source editor and the layout editors.</summary>
internal static class Form
{
    public static CheckBox Check(string title, bool enabled) => new()
    {
        Content = L.T(title), IsChecked = enabled, Margin = new Thickness(0, 6, 0, 6)
    };

    public static ComboBox Combo(IEnumerable<string> items, int selected) => new()
    {
        ItemsSource = items.Select(L.T).ToArray(), SelectedIndex = selected, MaxDropDownHeight = 300
    };

    public static UIElement Setting(string label, Control control)
    {
        var row = Ui.Columns(new GridLength(172), Ui.Star);
        row.Margin = new Thickness(0, 4, 0, 4);
        row.Children.Add(Ui.Label(label, 12, Ui.Muted));
        Ui.Name(control, label);
        Ui.Add(row, control, 1);
        return row;
    }

    public static StackPanel Field(Panel parent, string label, FrameworkElement value)
    {
        var caption = Ui.Label(label, 12, Ui.Muted);
        caption.Margin = new Thickness(0, 11, 0, 4);
        var group = new StackPanel();
        group.Children.Add(caption);
        Ui.Name(value, label);
        group.Children.Add(value);
        parent.Children.Add(group);
        return group;
    }

    public static Border SettingCard(string title, StackPanel options)
    {
        options.Children.Insert(0, Ui.Label(title, 15, Ui.Text, true));
        var card = Ui.Card(options, 14);
        card.Margin = new Thickness(0, 0, 0, 12);
        return card;
    }
}
