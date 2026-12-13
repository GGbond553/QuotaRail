using System.Windows;

namespace QuotaRail;

internal sealed class UpdatesPage(DashboardContext context) : DashboardPageView(context)
{
    public override DashboardPage Kind => DashboardPage.Updates;
    public override string Title => "软件更新";
    public override string Description => "检查并校验 GitHub 正式发行版";

    public override FrameworkElement CreateContent() => new UpdateView(App.Demo);
}
