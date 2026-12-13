using System.Windows;
using System.Windows.Controls;

namespace QuotaRail;

/// <summary>Sources page. The old edit dialog is now an inline accordion: an editor expands under the
/// selected account (or above the list for a new one), one at a time, and collapses again on save,
/// cancel or removal. No second window is created.</summary>
internal sealed class SourcesPage(DashboardContext context) : DashboardPageView(context)
{
    private readonly List<(Button Button, DateTimeOffset At)> _cooldowns = [];
    private readonly Dictionary<Guid, RevealPanel> _editors = [];
    private StackPanel? _list;
    private RevealPanel? _newEditor;
    private RevealPanel? _open;
    private SourceEditor? _editor;
    private string _lastKey = "";

    public override DashboardPage Kind => DashboardPage.Connections;
    public override string Title => "服务连接";
    public override string Description => "在页面内直接添加、编辑与测试额度来源";

    // While an editor is open the list must not be rebuilt underneath it. Returning the last key the
    // shell saw keeps the no-op comparison stable even if a scheduled upstream read lands meanwhile.
    public override string DataKey(DateTimeOffset now) => _editor is not null ? _lastKey : _lastKey = AccountKey(App, now);

    public override FrameworkElement CreateContent()
    {
        _editor?.Dispose();
        _editor = null;
        _open = null;
        _cooldowns.Clear();
        _editors.Clear();

        var root = new StackPanel();
        _newEditor = new RevealPanel { Margin = new Thickness(0, 0, 0, 9) };
        root.Children.Add(_newEditor);
        _list = new StackPanel();
        root.Children.Add(_list);

        var now = DateTimeOffset.UtcNow;
        foreach (var view in App.Views)
        {
            var item = new StackPanel { Margin = new Thickness(0, 0, 0, 9) };
            item.Children.Add(BuildAccountCard(view, now));
            var reveal = new RevealPanel { Margin = new Thickness(0, 8, 0, 0) };
            item.Children.Add(reveal);
            _editors[view.Account.Id] = reveal;
            _list.Children.Add(item);
        }
        if (_list.Children.Count == 0)
        {
            var empty = new StackPanel();
            empty.Children.Add(Ui.Label("还没有连接额度来源", 17, Ui.Text, true));
            var hint = Ui.Wrapped("添加一个本地快照、CLI 登录或上游接口，额度就会出现在任务栏和概览中。", 12, Ui.Muted);
            hint.Margin = new Thickness(0, 5, 0, 12);
            empty.Children.Add(hint);
            var add = Ui.Button("添加服务", () => BeginEdit(null), "Primary");
            add.HorizontalAlignment = HorizontalAlignment.Left;
            empty.Children.Add(add);
            _list.Children.Add(Ui.Card(empty));
        }
        return root;
    }

    public override void CreateHeader(Panel actions)
    {
        if (App.Demo) return;
        actions.Children.Add(Ui.Button("添加服务", () => BeginEdit(null), "Primary"));
    }

    public override void UpdateClock(DateTimeOffset now)
    {
        _cooldowns.RemoveAll(cooldown =>
        {
            if (cooldown.At > now) return false;
            cooldown.Button.IsEnabled = true;
            return true;
        });
    }

    public override bool Dismiss()
    {
        if (_editor is null) return false;
        CompleteEditor(refresh: false);
        return true;
    }

    public override void Dispose() => _editor?.Dispose();

    public void BeginEdit(Account? account)
    {
        if (App.Demo) return;
        if (_editor is not null) CloseEditor(animate: false, refresh: false);
        RevealPanel? host = account is null ? _newEditor : _editors.GetValueOrDefault(account.Id);
        if (host is null) return;
        var editor = new SourceEditor(App, account,
            saved: () => CompleteEditor(refresh: true),
            cancelled: () => CompleteEditor(refresh: false),
            removed: () => CompleteEditor(refresh: true));
        _editor = editor;
        _open = host;
        host.Show(editor.Root, animate: true, shown: () =>
        {
            editor.FocusField();
            host.BringIntoView();
        });
    }

    private void CompleteEditor(bool refresh)
    {
        var editor = _editor;
        var host = _open;
        _editor = null;
        _open = null;
        if (host is null)
        {
            editor?.Dispose();
            if (refresh) Context.Refresh();
            return;
        }
        host.Hide(animate: true, hidden: () =>
        {
            editor?.Dispose();
            if (refresh) Context.Refresh();
        });
    }

    private void CloseEditor(bool animate, bool refresh)
    {
        var editor = _editor;
        var host = _open;
        _editor = null;
        _open = null;
        if (host is null)
        {
            editor?.Dispose();
            if (refresh) Context.Refresh();
            return;
        }
        host.Hide(animate, () => { editor?.Dispose(); if (refresh) Context.Refresh(); });
    }

    private Border BuildAccountCard(AccountView view, DateTimeOffset now)
    {
        var account = view.Account;
        var line = Ui.Columns(GridLength.Auto, Ui.Star, GridLength.Auto);
        var mark = Ui.Mark(account.Definition.Mark, Ui.Color(account.Definition.Color), 38);
        mark.Margin = new Thickness(0, 0, 10, 0);
        line.Children.Add(mark);
        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        labels.Children.Add(Ui.Label(account.DisplayName, 14, Ui.Text, true));
        var online = account.Upstream;
        string source = online is not null
            ? L.T("上游接口") + " · " + UpstreamQuotaSource.Destination(account.Provider, online)
            : L.T(account.Definition.Connection);
        labels.Children.Add(Ui.Wrapped($"{source}  ·  {L.T(view.Status(now, App.Preferences.RefreshMinutes))}" +
            (account.Pinned && account.Enabled ? $"  ·  {L.T("常驻")}" : ""), 11, Ui.Muted));
        if (online is not null)
        {
            string schedule = online.Scheduled
                ? L.T($"每 {online.IntervalMinutes} 分钟", $"Every {online.IntervalMinutes} min") : L.T("仅手动查询");
            var last = view.LastRequestAt ?? view.Reading?.ObservedAt;
            if (last is DateTimeOffset previous)
                schedule += L.T($" · 上次 {previous.ToLocalTime():M/d HH:mm}", $" · Last {previous.ToLocalTime():M/d HH:mm}");
            if (account.Enabled && online.Scheduled && !view.Refreshing && view.Due < DateTimeOffset.MaxValue)
                schedule += L.T($" · 下次 {view.Due.ToLocalTime():M/d HH:mm}", $" · Next {view.Due.ToLocalTime():M/d HH:mm}");
            labels.Children.Add(Ui.Wrapped(schedule, 11));
            if (view.Message.Length > 0) labels.Children.Add(Ui.Wrapped(L.T(view.Message), 11, Ui.Warm));
        }
        Ui.Add(line, labels, 1);
        if (!App.Demo)
        {
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 0, 0, 0) };
            if (online is not null)
            {
                var query = Ui.Button(view.Refreshing ? "正在查询…" : "查询上游", () => App.QueryUpstream(account.Id));
                query.IsEnabled = account.Enabled && !view.Refreshing;
                if (query.IsEnabled && view.RetryNotBefore is DateTimeOffset retry && retry > now)
                {
                    query.IsEnabled = false;
                    _cooldowns.Add((query, retry));
                }
                query.Margin = new Thickness(0, 0, 7, 0);
                actions.Children.Add(query);
            }
            actions.Children.Add(Ui.Button("编辑", () => BeginEdit(account)));
            Ui.Add(line, actions, 2);
        }
        var card = Ui.Card(line, 13);
        return card;
    }
}
