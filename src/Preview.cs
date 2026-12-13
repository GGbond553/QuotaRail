using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace QuotaRail;

internal static class Preview
{
    public static int Verify(string output)
    {
        var results = new List<string>();
        try
        {
            L.Apply(UiLanguage.Chinese);
            var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
            QuotaWindow[] Parse(string kind, string input, string fields = "")
            {
                using var document = JsonDocument.Parse(input);
                return UsageParser.Parse(kind, document.RootElement, now, fields);
            }

            var codex = Parse("codex", """
                {"rateLimits":{"primary":{"usedPercent":4}},"rateLimitsByLimitId":{
                    "codex":{"primary":{"usedPercent":28,"windowDurationMins":300,"resetsAt":1800003600},
                    "secondary":{"usedPercent":64,"windowDurationMins":10080,"resetsAt":1800600000}}}}
                """);
            Check(codex is [{ Remaining: 72, Label: "5 小时" }, { Remaining: 36, Label: "7 天" }] &&
                codex[0].Countdown(now) == "1小时 00分" && codex[0].Countdown(now.AddHours(2)) == "待更新", "Codex multi-window and countdown");
            Check(Parse("codex", """{"rateLimits":{"primary":{"usedPercent":100}}}""")[0].Remaining == 0, "Codex single-group compatibility");

            var claude = Parse("claude", """
                {"rate_limits":{"five_hour":{"used_percentage":55,"resets_at":1800000900},
                    "seven_day":{"used_percentage":10,"resets_at":1800400000}}}
                """);
            Check(claude is [{ Remaining: 45 }, { Remaining: 90 }] && Parse("claude", "{}").Length == 0, "Claude Code status-line payload");
            var go = Parse("go", """
                {"usage":{"rolling":{"status":"ok","percent":82,"resetsAt":"2027-01-15T10:00:00Z"},
                    "weekly":{"status":"ok","percent":46,"resetsAt":"2027-01-18T09:00:00Z"},
                    "monthly":{"status":"rate-limited","percent":91,"resetsAt":"2027-02-01T00:00:00Z"}}}
                """);
            Check(go is [{ Remaining: 18, Cycle: QuotaPeriod.FiveHours },
                { Remaining: 54, Cycle: QuotaPeriod.Weekly }, { Remaining: 9, Cycle: QuotaPeriod.Monthly, Limited: true }] &&
                go.All(window => window.ResetsAt.HasValue) && go[2].LimitState(now) == "限流",
                "OpenCode Go keeps separate 5h, weekly and monthly readings, reset timestamps and rate-limit state");
            try
            {
                Parse("go", """{"usage":{"rolling":{"percent":99},"weekly":{"percent":0}}}""");
                throw new InvalidOperationException("Accepted an incomplete Go snapshot");
            }
            catch (SourceException) { results.Add("PASS Incomplete OpenCode Go snapshots cannot overwrite valid weekly or monthly data"); }

            Check(Parse("zhipu", """
                {"data":{"limits":[{"type":"CREDIT_LIMIT","unit":3,"number":5,"percentage":17,"nextResetTime":1800003600000},
                    {"type":"TOKENS_LIMIT","unit":6,"number":1,"percentage":51,"nextResetTime":1800600000000}]}}
                """) is [{ Remaining: 83, Label: "套餐积分 · 5 小时" }, { Remaining: 49, Label: "模型用量 · 1 周" }], "GLM legacy and credit windows");
            Check(Parse("minimax", """
                {"model_remains":[{"model_name":"M","current_interval_remaining_percent":72,"remains_time":1800000,
                    "current_weekly_usage_count":350,"current_weekly_total_count":500,"weekly_end_time":1800400000000}]}
                """) is [{ Remaining: 72, ResetsAt: var miniReset }, { Remaining: 70 }] && miniReset == now.AddMinutes(30), "MiniMax percent, remaining count and reset time");
            Check(Parse("mimo", """{"quota":{"total_credits":400,"used_credits":100},"period":{"end_at":"2030-05-01T00:00:00Z"}}""")
                is [{ Remaining: 75 }], "MiMo credits and period");
            Check(Parse("router", """{"data":{"limit":null,"usage":3.25}}""") is [{ UsedPercent: null, Amount: 3.25, ResetsAt: null }], "OpenRouter spend with uncapped key");

            Check(Parse("custom", """{"windows":[{"label":"周期","used":3,"total":4,"resetsAt":1800003600}]}""") is [{ Remaining: 25 }],
                "Custom standard quota JSON");
            Check(Parse("custom", """{"data":[{"left":"40","end":1800003600000}]}""", "窗口 | $.data[0].left | $.data[0].end | remaining")
                is [{ Remaining: 40, ResetsAt: var customReset }] && customReset == now.AddHours(1), "Custom field mapping and milliseconds");

            VerifyLocalStorageAndQuotas();
            results.Add("PASS Local quota files, Codex events, DPAPI round trip, and rejection of network paths");
            VerifyUpstreamSchedule(now, new(now, go), Check);
            VerifyUpstreamRequests().GetAwaiter().GetResult();
            results.Add("PASS Mock upstream requests use the expected quota endpoints and credentials, preserve windows, and respect HTTP errors");
            VerifyMonitorRequests();
            results.Add("PASS Quota monitor queries only on demand or when due, keeps cached readings after switch-off, and encrypts them beside the app");
            VerifyCodexProtocol().GetAwaiter().GetResult();
            results.Add("PASS Codex App Server handshake, quota response and cancellation using simulated stdio");
            VerifyUpdater().GetAwaiter().GetResult();
            results.Add("PASS GitHub release lookup, trusted redirects, digest validation and manual download");

            var fixture = new AccountView(new(), new(now, codex), ConnectionState.Error, "Offline", now.AddMinutes(3), false);
            Check(fixture.Status(now, 3) == "缓存" && fixture.Reading!.Windows[0].Remaining == 72, "Cached values are marked when a refresh fails");
            var goAccount = new AccountView(new() { Provider = "go" }, new(now, go), ConnectionState.Ready, "", now.AddMinutes(1), false);
            var group = RailGroup.Current([fixture, goAccount], new Preferences());
            var (outer, inner) = group?.CompactMetrics() ?? (null, null);
            Check(group?.View == goAccount && outer?.Period == QuotaPeriod.FiveHours && inner?.Period == QuotaPeriod.Weekly &&
                group.Metrics.Any(metric => metric.Period == QuotaPeriod.Monthly) &&
                RailGroup.Current([fixture, goAccount], new Preferences { FirstRailAccount = fixture.Account.Id })?.View == fixture,
                "The rings show 5h and week, while flyout data also includes month and respects account priority");

            var primary = new Display("test", new(0, 0, 2560, 1600), new(0, 0, 2560, 1528), 1.5, true, 1,
                new(0, 1528, 2560, 1600), ScreenEdge.Bottom, false, MonitorId: "monitor/primary");
            var secondary = new Display("left", new(-1920, 211, 0, 1291), new(-1920, 211, 0, 1243), 1, false, 1,
                new(-1920, 1243, 0, 1291), ScreenEdge.Bottom, false, MonitorId: "monitor/secondary");
            var selected = (new Preferences { Version = 2, SelectedDisplays = ["MONITOR/SECONDARY", secondary.Id] }).Validate();
            Check(selected.SelectedDisplays?.Length == 1 && !selected.ShowsOn(primary) && selected.ShowsOn(secondary with { Device = "changed" }) &&
                (selected with { SelectedDisplays = [primary.Id, secondary.Id] }).ShowsOn(primary) &&
                (selected with { SelectedDisplays = [primary.Id, secondary.Id] }).ShowsOn(secondary) &&
                (new Preferences { Version = 2, AllMonitors = true }).ShowsOn(secondary),
                "Independent monitor selections are preserved when Windows renumbers a screen");
            var slot = Taskbar.FindSlot(primary.Band, [new(72, 1528, 185, 1600)], 222, 165, 65, 12, null, null);
            var left = Taskbar.FindSlot(secondary.Band, [], 148, 110, 43, 8, null, null);
            Check(primary.TaskbarVisible && slot is Pixels p && primary.Band.Contains(p) && p.Left == 197 &&
                left is Pixels l && secondary.Band.Contains(l) && l.Left == -1912 && !secondary.Work.Contains(l),
                "Independent left anchors stay inside both taskbars and avoid reserved controls");
            Check(left is Pixels screenAnchor && Taskbar.FlyoutBounds(secondary, screenAnchor, 330, 208) == new Pixels(-1912, 1027, -1582, 1235) &&
                Taskbar.FlyoutBounds(primary, slot!.Value, 330, 208).Bottom == 1516,
                "The popover follows its taskbar at different DPI and negative coordinates");
            var hidden = primary with { AutoHide = true, Work = primary.Bounds, Band = new(0, 1598, 2560, 1650) };
            var revealed = hidden with { Band = primary.Band };
            Check(!hidden.TaskbarVisible && revealed.TaskbarVisible, "Auto-hidden rails return only with the actual taskbar");
            var screens = new Dictionary<nint, Pixels> { [(nint)1] = primary.Bounds, [(nint)2] = secondary.Bounds };
            ScreenWindow Scene(nint monitor, Pixels frame, long style = 0x80000000, long exStyle = 0, bool maximized = false,
                bool cloaked = false, bool own = false, string className = "Chrome_WidgetWin_1", string process = "chrome") =>
                new(monitor, frame, style, exStyle, true, false, maximized, cloaked, own, className, process);
            Check(FullscreenScan.Decide([Scene(2, secondary.Bounds)], screens).SetEquals([2]) &&
                FullscreenScan.Decide([Scene(1, primary.Bounds with { Bottom = primary.Work.Bottom })], screens) is { Count: 0 },
                "A borderless full-screen window covers its display, while a window that leaves the taskbar visible does not");
            Check(FullscreenScan.Decide([Scene(2, secondary.Bounds), Scene(1, new(10, 10, 400, 300))], screens).SetEquals([2]),
                "A full-screen app only affects the display it occupies");
            Check(FullscreenScan.Decide([Scene(2, secondary.Bounds, exStyle: Native.ExToolWindow), Scene(2, secondary.Bounds)], screens).SetEquals([2]) &&
                FullscreenScan.Decide([Scene(2, new(-1920, 211, -1400, 700)), Scene(2, secondary.Bounds)], screens) is { Count: 0 },
                "Tool windows and overlays are ignored, but a normal window in front of a full-screen app keeps the rail visible");
            Check(FullscreenScan.Decide([Scene(2, secondary.Bounds, style: 0x00C00000, maximized: true)], screens) is { Count: 0 } &&
                FullscreenScan.Decide([Scene(2, secondary.Bounds, cloaked: true)], screens) is { Count: 0 } &&
                FullscreenScan.Decide([Scene(2, secondary.Bounds, own: true)], screens) is { Count: 0 } &&
                FullscreenScan.Decide([Scene(2, secondary.Bounds, own: true)], screens, includeOwnProcess: true).SetEquals([2]),
                "Maximized, hidden-desktop and QuotaRail's own windows never count as a full-screen app");
            Check(FullscreenScan.Decide([Scene(2, secondary.Bounds, className: "Shell_TrayWnd")], screens) is { Count: 0 } &&
                FullscreenScan.Decide([Scene(2, secondary.Bounds, process: "StartMenuExperienceHost")], screens) is { Count: 0 } &&
                FullscreenScan.Decide([Scene(2, secondary.Bounds with { Left = secondary.Bounds.Left + 4 })], screens).SetEquals([2]) &&
                FullscreenScan.Decide([Scene(2, secondary.Bounds with { Left = secondary.Bounds.Left + 80 })], screens) is { Count: 0 },
                "Shell surfaces are skipped, and only a frame reaching every edge counts as full screen");
            var ringArt = RingGlyph.ArtBounds(new RingLayout());
            var ringVisible = RingGlyph.VisibleBounds(new RingLayout());
            double StrokeGap(RingLayout layout, Display display)
            {
                double height = RailWindow.RingHeight(display, new Preferences { Rings = layout });
                return (display.Band.Height / display.Scale - height * ringVisible.Height / ringArt.Height) / 2;
            }
            var ringHeight = RailWindow.RingHeight(primary, new Preferences());
            var tripleHeight = RailWindow.RingHeight(primary, new Preferences { Rings = new RingLayout().SwitchCount(3) });
            Check(RailWindow.TaskbarHeight(primary, new Preferences()) == 64 &&
                RailWindow.TaskbarHeight(primary, new Preferences { WidgetStyle = WidgetStyle.Bars }) == 64 &&
                Math.Abs(StrokeGap(new RingLayout(), primary) * primary.Scale - 15) <= 0.5 &&
                Math.Abs(StrokeGap(new RingLayout(), secondary) - 10) <= 0.5 &&
                Math.Abs(StrokeGap(new RingLayout().SwitchCount(3), primary) * primary.Scale - 10) <= 0.5 &&
                tripleHeight > ringHeight &&
                Math.Abs(RailWindow.RingHeight(secondary, new Preferences()) - ringHeight) < 0.01,
                "A docked ring keeps proportional padding, and three rings grow slightly");
            Check(Taskbar.FindSlot(primary.Band, [new(0, 1528, 1280, 1600)], 222, 165, 65, 12, null, null) is null &&
                Taskbar.FindSlot(primary.Band, [new(196, 1528, 1280, 1600)], 222, 165, 65, 12, null, null)?.Width == 172,
                "A narrow left-side gap takes a compact rail, and a full side does not use another part of the screen");
            var lockState = new LockedSlot();
            lockState.Observe(new(true, slot));
            lockState.Observe(default);
            lockState.Observe(new(true, slot));
            Check(lockState.Bounds == slot, "Temporary taskbar focus does not dislodge a held slot");
            var replacement = slot!.Value with { Left = 460, Right = 682 };
            lockState.Observe(new(true, replacement));
            Check(lockState.Bounds is null, "An occupied slot immediately releases the taskbar hit target");
            lockState.Observe(new(true, replacement));
            Check(lockState.Bounds == replacement, "A replacement is placed only after a repeat observation within the left taskbar");
            var rings = new RingLayout();
            var single = rings.SwitchCount(1) with { Bands = [new RingBand(QuotaPeriod.Weekly, 24, 20, 18), .. rings.Bands.Skip(1)] };
            var triple = single.SwitchCount(3);
            Check(single.Metric(group, 0)?.Period == QuotaPeriod.Weekly && triple.Metric(group, 2)?.Period == QuotaPeriod.Monthly &&
                triple.SwitchCount(1).Bands[0] == single.Bands[0] && triple.SwitchCount(2).Bands.SequenceEqual(rings.Bands),
                "Single, double and triple presets keep independent shapes and quota bindings");
            var configured = new Preferences { Rings = triple, Positions = new() { [secondary.Id] = RingPosition.DesktopCorner } };
            var reloaded = JsonSerializer.Deserialize<Preferences>(JsonSerializer.Serialize(configured))!.Validate();
            Check(reloaded.Rings.SwitchCount(1).Bands[0] == single.Bands[0] && reloaded.Positions[secondary.Id] == RingPosition.DesktopCorner,
                "Ring geometry, bindings and per-display placement survive settings serialization");
            var pinned = Taskbar.FindSlot(primary.Band, [new(1700, 1528, 1940, 1600)], 222, 165, 65, 12, 0.8, null);
            Check(pinned is Pixels chosen && chosen.Left > 1280 && chosen.Left >= 1952,
                "A user-selected anchor can use the right taskbar and avoids Windows controls");
            var pointer = new Native.Point(-900, 704);
            var floating = Taskbar.PositionFromPointer(secondary, configured, pointer, 0.5, 0.5);
            Check(floating.Location == RingLocation.Desktop && Taskbar.FloatingBounds(secondary, configured, floating).Contains(pointer) &&
                Taskbar.PositionFromPointer(secondary, configured, new Native.Point(-900, 1270), 0.5, 0.5).Location == RingLocation.Taskbar,
                "Dragging maps physical mouse coordinates to taskbar or desktop across screen DPI");
            Check(AnimatedPopup.Ease(0.5, true) > 0.5 && AnimatedPopup.Ease(0.5, false) < 0.5 &&
                AnimatedPopup.Ease(0, true) == 0 && AnimatedPopup.Ease(1, false) == 1,
                "Flyout motion uses distinct cubic opening and closing curves");
            var bars = new BarLayout().SwitchCount(3);
            bars.Bands[2] = new BarBand(QuotaPeriod.Monthly, 150, 31, 80, 7, "#EFAB8B", "#3E3A32");
            var barsAgain = bars.SwitchCount(1).SwitchCount(3).Validate();
            Check(barsAgain.Bands[2] == bars.Bands[2] && barsAgain.Metric(group, 2)?.Period == QuotaPeriod.Monthly &&
                RailWindow.PreferredWidth(configured with { WidgetStyle = WidgetStyle.Bars, Bars = barsAgain }) > 100,
                "Custom bar positions, colors, thickness and period survive preset changes");
            var shape = ContinuousCorners.Shape(330, 208);
            Check(shape.FillContains(new Point(165, 3)) && !shape.FillContains(new Point(1, 1)) &&
                shape.FillContains(new Point(15, 14)), "Continuous corners have a broad smooth transition");
            var sidebar = new DashboardSidebar(_ => { });
            sidebar.HoverForTest(new Point(120, 23));
            sidebar.HoverForTest(new Point(120, 67));
            sidebar.HoverForTest(new Point(120, 111));
            var hovered = sidebar.HoverState;
            sidebar.Select(DashboardPage.Display, animate: false);
            Check(hovered.Index == 2 && Math.Abs(hovered.Top - 90) < 0.1 && Math.Abs(sidebar.SelectionY - 101) < 0.1,
                "Sidebar hover is one shared layer and the selection light follows the same row grid");
            Check(sidebar.HoverInset == 0, "Sidebar hover spans the full rail width and is layered under the rail");
            sidebar.HoverForTest(new Point(4, 23));
            Check(sidebar.HoverState.Index == 0 && Math.Abs(sidebar.HoverState.Top - 2) < 0.1,
                "Sidebar hover follows the pointer to the rail edge without travelling first");
            sidebar.HoverForTest(new Point(120, 500));
            Check(sidebar.HoverState.Index == -1, "Sidebar hover clears outside the rows");
            sidebar.HoverForTest(new Point(120, 67));
            sidebar.HoverForTest(new Point(120, 500));
            sidebar.HoverForTest(new Point(120, 111));
            var reentered = sidebar.HoverState;
            Check(reentered.Index == 2 && Math.Abs(reentered.Top - 90) < 0.1,
                "Sidebar hover re-entered during a pending hide lands on the new row");
            L.Apply(UiLanguage.English);
            Check(L.T("保存设置") == "Save settings" && L.T("查询上游") == "Query upstream" && go[0].CompactCountdown(now).Contains('h') &&
                L.QuotaLabel("模型用量 · 1 周") == "Model usage · 1w", "English uses translated controls, quota labels and countdowns");
            L.Apply(UiLanguage.Chinese);

            File.WriteAllLines(output, results);
            return 0;
        }
        catch (Exception error)
        {
            results.Add("FAIL " + error);
            File.WriteAllLines(output, results);
            return 1;
        }

        void Check(bool passed, string name)
        {
            if (!passed) throw new InvalidOperationException(name);
            results.Add("PASS " + name);
        }
    }

    private static void VerifyLocalStorageAndQuotas()
    {
        string stem = Path.Combine(Storage.DirectoryPath, "qr-self-test-" + Guid.NewGuid().ToString("N"));
        string snapshot = stem + ".json";
        string encrypted = stem + ".qrail";
        const string secret = "This marker must never be written as clear text";
        try
        {
            Storage.Write(encrypted, new Account { Provider = "go", Upstream = new() { ApiKey = secret, ScheduleEnabled = true, IntervalMinutes = 17 }, FilePath = snapshot });
            byte[] contents = File.ReadAllBytes(encrypted);
            if (Encoding.UTF8.GetString(contents).Contains(secret, StringComparison.Ordinal) ||
                Storage.Read<Account>(encrypted)?.Upstream is not { ApiKey: secret, Scheduled: true, IntervalMinutes: 17 })
                throw new InvalidOperationException("DPAPI round trip failed.");
            contents[^1] ^= 1;
            File.WriteAllBytes(encrypted, contents);
            try { Storage.Read<Account>(encrypted); throw new InvalidOperationException("DPAPI accepted corrupt input."); }
            catch (CryptographicException) { }

            File.WriteAllText(snapshot, """
                {"observedAt":"2026-12-05T06:00:00Z","windows":[{"period":"weekly","remainingPercent":75}]}
                """, new UTF8Encoding(true));
            var fixture = QuotaSource.Read(new Account { Provider = "go", FilePath = snapshot }, default);
            if (fixture.Windows is not [{ Remaining: 75, Cycle: QuotaPeriod.Weekly }] || fixture.ObservedAt.Year != 2026)
                throw new InvalidOperationException("Local snapshot fixture did not load.");
            try { Storage.LocalPath(@"\\invalid.example\quota\file.json"); throw new InvalidOperationException("UNC accepted."); }
            catch (IOException) { }
            try { Storage.LocalPath("https://invalid.example/quota.json"); throw new InvalidOperationException("URL accepted."); }
            catch (Exception error) when (error is IOException or ArgumentException or NotSupportedException) { }
            var line = """{"timestamp":"2026-12-05T20:00:00Z","type":"event_msg","payload":{"type":"token_count","rate_limits":{"primary":{"used_percent":32,"window_minutes":10080,"resets_at":1800600000}}}}""";
            if (QuotaSource.ReadCodexEvent(line, DateTimeOffset.UtcNow)?.Windows is not [{ Remaining: 68, Cycle: QuotaPeriod.Weekly }])
                throw new InvalidOperationException("Local Codex log fixture did not load.");
        }
        finally
        {
            File.Delete(snapshot);
            File.Delete(encrypted);
        }
    }

    private static void VerifyUpstreamSchedule(DateTimeOffset now, QuotaReading reading, Action<bool, string> check)
    {
        var migrated = JsonSerializer.Deserialize<Account>("""{"Provider":"go"}""")!;
        var local = new AccountView(migrated, null, ConnectionState.Pending, "", now, false);
        var settings = new UpstreamConnection { ApiKey = "fixture-key" };
        var manual = migrated with { Upstream = settings };
        var row = local with { Account = manual, Due = QuotaMonitor.InitialDue(manual, now) };
        check(migrated.Upstream is null && local.CanRefresh(now, false, null) && local.CanRefresh(now, true, null) &&
            !row.CanRefresh(now.AddDays(7), false, null) && !row.CanRefresh(now, true, null) &&
            !row.CanRefresh(now, false, Guid.NewGuid()) && row.CanRefresh(now, false, manual.Id),
            "Legacy sources stay local. Startup, ticks and local refresh leave a manual-only upstream idle");

        var scheduled = manual with { Upstream = settings with { ScheduleEnabled = true, IntervalMinutes = 17 } };
        var due = QuotaMonitor.InitialDue(scheduled, now);
        row = row with { Account = scheduled, Due = due };
        var resetSoon = reading with { Windows = [reading.Windows[0] with { ResetsAt = now.AddSeconds(15) }] };
        check(manual.SameConnection(scheduled) && due == now.AddMinutes(17) &&
            !row.CanRefresh(due.AddTicks(-1), false, null) && row.CanRefresh(due, false, null) &&
            !row.CanRefresh(due, true, null) && !((row with { Refreshing = true }).CanRefresh(due, false, null)) &&
            QuotaMonitor.NextDue(scheduled, resetSoon, null, 1, now) == due &&
            QuotaMonitor.NextDue(manual, reading, null, 1, now) == DateTimeOffset.MaxValue,
            "The user-defined interval controls scheduled reads, including after a quota resets");

        var retryAt = now.AddMinutes(30);
        var limited = new SourceException("Fixture rate limit", retryNotBefore: retryAt);
        var retry = row with { Due = QuotaMonitor.NextDue(scheduled, null, limited, 1, now), RetryNotBefore = retryAt };
        var paused = row with { Account = scheduled with { Enabled = false } };
        check(retry.Due == retryAt && !retry.CanRefresh(due, false, scheduled.Id) && retry.CanRefresh(retryAt, false, null) &&
            !paused.CanRefresh(due, false, scheduled.Id) && !paused.CanRefresh(due, false, null) &&
            QuotaMonitor.NextDue(scheduled, null, new("Authentication required", ConnectionState.NeedsSetup), 1, now) == DateTimeOffset.MaxValue &&
            !(new UpstreamConnection { ScheduleEnabled = true, IntervalMinutes = -1 }).Validate().Scheduled,
            "Paused sources and authentication errors suspend polling, and a rate limit delays the next request");
    }

    private static async Task VerifyUpstreamRequests()
    {
        const string key = "fixture-key";
        var cases = new (string Provider, string Endpoint, string Body, int Windows)[]
        {
            ("go", "https://opencode.ai/inference/go/v1/usage", """
                {"usage":{"rolling":{"percent":25,"resetsAt":1800003600},"weekly":{"percent":40},"monthly":{"percent":75}}}
                """, 3),
            ("zhipu", "https://open.bigmodel.cn/api/monitor/usage/quota/limit", """{"data":{"limits":[{"percentage":25}]}}""", 1),
            ("zai", "https://api.z.ai/api/monitor/usage/quota/limit", """{"data":{"limits":[{"percentage":25}]}}""", 1),
            ("minimax", "https://www.minimax.cn/v1/token_plan/remains", """{"model_remains":[{"current_interval_remaining_percent":75}]}""", 1),
            ("minimax", "https://www.minimax.io/v1/token_plan/remains", """{"model_remains":[{"current_weekly_remaining_percent":75}]}""", 1),
            ("mimo", "https://token-plan-cn.xiaomimimo.com/v1/platform/token_plan", """{"quota":{"total_credits":40,"used_credits":10}}""", 1),
            ("router", "https://openrouter.ai/api/v1/key", """{"data":{"limit":40,"limit_remaining":30,"limit_reset":"monthly"}}""", 1),
            ("custom", "https://example.invalid/quota", """{"windows":[{"period":"5h","usedPercent":25}]}""", 1)
        };
        foreach (var sample in cases)
        {
            using var client = new UpstreamQuotaSource(new FixtureHttp(request =>
            {
                var expectedAuth = sample.Provider is "zhipu" or "zai" ? key : "Bearer " + key;
                if (request.Method != HttpMethod.Get || request.RequestUri?.AbsoluteUri != sample.Endpoint ||
                    request.Headers.GetValues("Authorization").Single() != expectedAuth || request.Content is not null)
                    throw new InvalidOperationException($"Unexpected {sample.Provider} quota request.");
                return new(HttpStatusCode.OK) { Content = new StringContent(sample.Body) };
            }));
            var settings = new UpstreamConnection { ApiKey = key, Url = sample.Endpoint, International = sample.Endpoint.Contains("minimax.io") };
            var result = await client.ReadAsync(new() { Provider = sample.Provider, Upstream = settings }, default);
            if (result.Windows.Length != sample.Windows || result.Windows[0].Remaining != 75 ||
                sample.Provider == "router" && result.Windows[0].Cycle != QuotaPeriod.Monthly)
                throw new InvalidOperationException($"Invalid {sample.Provider} quota reading.");
        }

        int requests = 0;
        var connection = new UpstreamConnection { Url = "https://example.invalid/quota" };
        var upstream = new Account { Provider = "custom", Upstream = connection };
        var after = TimeSpan.FromMinutes(10);
        using var rejected = new UpstreamQuotaSource(new FixtureHttp(request =>
        {
            if (request.Headers.Authorization is not null) throw new InvalidOperationException("Unexpected authorization header.");
            var response = new HttpResponseMessage(++requests switch
            {
                1 => HttpStatusCode.Redirect, 2 => HttpStatusCode.Unauthorized, _ => HttpStatusCode.TooManyRequests
            });
            response.Headers.Location = new Uri("https://another.invalid/quota");
            response.Headers.RetryAfter = new(after);
            return response;
        }));
        try
        {
            await rejected.ReadAsync(upstream with { Upstream = connection with { Url = "http://example.invalid/quota" } }, default);
            throw new InvalidOperationException("Plaintext HTTP accepted.");
        }
        catch (SourceException error) when (error.State == ConnectionState.NeedsSetup && requests == 0) { }
        try { await rejected.ReadAsync(upstream, default); throw new InvalidOperationException("Redirect accepted."); }
        catch (SourceException error) when (error.State == ConnectionState.Error && requests == 1) { }
        try { await rejected.ReadAsync(upstream, default); throw new InvalidOperationException("Unauthorized accepted."); }
        catch (SourceException error) when (error.State == ConnectionState.NeedsSetup && requests == 2) { }
        var start = DateTimeOffset.UtcNow;
        try { await rejected.ReadAsync(upstream, default); throw new InvalidOperationException("Rate limited accepted."); }
        catch (SourceException error) when (error.RetryNotBefore >= start + after && requests == 3) { }
    }

    private static void VerifyMonitorRequests()
    {
        string cache = Path.Combine(Storage.DirectoryPath, $"qr-self-test-{Guid.NewGuid():N}.qrail");
        const string key = "fixture-cache-credential";
        var settings = new UpstreamConnection { ApiKey = key };
        var account = new Account { Provider = "router", Upstream = settings };
        var preferences = new Preferences { Accounts = [account] };
        var clock = new FixtureClock();
        int requests = 0;
        var previous = SynchronizationContext.Current;
        try
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            using (var monitor = new QuotaMonitor(preferences, false, new UpstreamQuotaSource(new FixtureHttp(_ =>
            {
                int count = Interlocked.Increment(ref requests);
                return new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new { data = new { usage = count } })) };
            })), clock, cache))
            {
                monitor.Refresh();
                monitor.Refresh(force: true);
                RequireIdle(0);
                monitor.QueryUpstream(account.Id);
                monitor.QueryUpstream(account.Id);
                WaitForReading(1);

                var scheduled = account with { Upstream = settings with { ScheduleEnabled = true, IntervalMinutes = 13 } };
                monitor.Apply(preferences with { Accounts = [scheduled] });
                clock.Now = clock.Now.AddMinutes(12);
                monitor.Refresh();
                RequireIdle(1);
                clock.Now = clock.Now.AddMinutes(1);
                monitor.Refresh();
                WaitForReading(2);
                if (monitor.Views[0].Due != clock.Now.AddMinutes(13)) throw new InvalidOperationException("Wrong next query time.");

                var stopped = scheduled with { Upstream = settings with { IntervalMinutes = 13 } };
                preferences = preferences with { Accounts = [stopped] };
                monitor.Apply(preferences);
                clock.Now = clock.Now.AddHours(4);
                monitor.Refresh();
                RequireIdle(2);

                void RequireIdle(int expected)
                {
                    if (monitor.Views[0].Refreshing || Volatile.Read(ref requests) != expected)
                        throw new InvalidOperationException("Unexpected upstream request.");
                }

                void WaitForReading(int expected)
                {
                    var started = System.Diagnostics.Stopwatch.StartNew();
                    while (monitor.Views[0].Refreshing && started.ElapsedMilliseconds < 3000)
                    {
                        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                        Thread.Sleep(5);
                    }
                    RequireIdle(expected);
                    if (monitor.Views[0].Reading?.Windows is not [{ Amount: var amount }] || amount != expected)
                        throw new InvalidOperationException("Mock quota was not displayed by the monitor.");
                }
            }
            using var reloaded = new QuotaMonitor(preferences, false, clock: clock, cachePath: cache);
            if (reloaded.Views[0].Reading?.Windows is not [{ Amount: 2 }] ||
                reloaded.Views[0].Account.Upstream is not { Scheduled: false, IntervalMinutes: 13 } ||
                Storage.Read<JsonElement>(cache).GetRawText().Contains(key, StringComparison.Ordinal))
                throw new InvalidOperationException("An unchanged account did not keep its reading safely.");
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
            File.Delete(cache);
        }
    }

    private sealed class FixtureClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static async Task VerifyCodexProtocol()
    {
        using var output = new StringReader("""
            {"id":1,"result":{"userAgent":"codex"}}
            {"method":"account/rateLimits/updated","params":{}}
            {"id":2,"result":{"rateLimits":{"primary":{"windowDurationMins":300,"usedPercent":25,"resetsAt":1800003600}}}}
            """);
        using var input = new StringWriter();
        using var response = await CodexQuotaClient.ReadProtocolAsync(output, input, default);
        var windows = UsageParser.Parse("codex", response.RootElement, DateTimeOffset.UtcNow, "");
        var calls = input.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        if (windows is not [{ Cycle: QuotaPeriod.FiveHours, Remaining: 75 }] || calls.Length != 3 ||
            !calls[0].Contains("\"initialize\"", StringComparison.Ordinal) ||
            !calls[1].Contains("\"initialized\"", StringComparison.Ordinal) ||
            !calls[2].Contains("\"account/rateLimits/read\"", StringComparison.Ordinal))
            throw new InvalidOperationException("Unexpected Codex quota protocol.");
        try
        {
            await CodexQuotaClient.ReadProtocolAsync(output, input, new CancellationToken(true));
            throw new InvalidOperationException("Codex protocol ignored cancellation.");
        }
        catch (OperationCanceledException) { }
    }

    private static async Task VerifyUpdater()
    {
        byte[] body = Encoding.UTF8.GetBytes("Fake release asset for integrity verification.");
        string hash = Convert.ToHexString(SHA256.HashData(body)).ToLowerInvariant();
        string tag = "v99.0.0";
        string repo = ReleaseUpdater.Repository;
        string arch = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.Arm64 ? "arm64" : "x64";
        string file = $"QuotaRail-{tag}-win-{arch}.zip";
        string start = $"https://github.com/{repo}/releases/download/{tag}/{file}";
        string metadata = $$"""
            {"tag_name":"{{tag}}","assets":[{"name":"{{file}}","browser_download_url":"{{start}}","digest":"sha256:{{hash}}","size":{{body.Length}}}]}
            """;
        using var updater = new ReleaseUpdater(new FixtureHttp(request =>
        {
            if (request.Method != HttpMethod.Get || request.Headers.Authorization is not null || request.RequestUri is not Uri where)
                throw new InvalidOperationException("Unexpected GitHub update request.");
            if (where.AbsoluteUri == $"https://api.github.com/repos/{repo}/releases/latest")
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(metadata) };
            if (where.AbsoluteUri == start)
            {
                var redirect = new HttpResponseMessage(HttpStatusCode.Redirect);
                redirect.Headers.Location = new Uri("https://release-assets.githubusercontent.com/example");
                return redirect;
            }
            if (where.Host == "release-assets.githubusercontent.com")
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };
            throw new InvalidOperationException("Unexpected destination.");
        }));
        var release = await updater.CheckAsync(default).ConfigureAwait(false);
        if (release?.Asset is not ReleaseAsset asset || ReleaseUpdater.AllowedAssetUri(new("https://example.com/release")) ||
            ReleaseUpdater.Parse(Encoding.UTF8.GetBytes(metadata), new Version(99, 0, 1), arch).Asset is not null)
            throw new InvalidOperationException("Release validation failed.");
        string hotfixTag = "v99.0.0.1";
        string hotfixFile = $"QuotaRail-{hotfixTag}-win-{arch}.zip";
        string hotfix = $$"""
            {"tag_name":"{{hotfixTag}}","assets":[{"name":"{{hotfixFile}}","browser_download_url":"https://github.com/{{repo}}/releases/download/{{hotfixTag}}/{{hotfixFile}}","digest":"sha256:{{hash}}","size":{{body.Length}}}]}
            """;
        var hotfixRelease = ReleaseUpdater.Parse(Encoding.UTF8.GetBytes(hotfix), new Version(99, 0, 0), arch);
        if (hotfixRelease.Asset is not { Version: var hotfixVersion } || hotfixVersion != new Version(99, 0, 0, 1) ||
            ReleaseUpdater.Format(new Version(0, 1, 2)) != "0.1.2" || ReleaseUpdater.Format(new Version(0, 1, 2, 1)) != "0.1.2.1" ||
            ReleaseUpdater.Parse(Encoding.UTF8.GetBytes(hotfix), new Version(99, 0, 0, 1), arch).Asset is not null)
            throw new InvalidOperationException("Hotfix release validation failed.");
        string dir = Path.Combine(Storage.DirectoryPath, "qr-update-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            string output = await updater.DownloadAsync(asset, default, dir).ConfigureAwait(false);
            if (!File.ReadAllBytes(output).SequenceEqual(body)) throw new InvalidOperationException("Release download mismatch.");
            try
            {
                await updater.DownloadAsync(asset with { Sha256 = new string('0', 64) }, default, dir).ConfigureAwait(false);
                throw new InvalidOperationException("Corrupted release passed SHA-256 verification.");
            }
            catch (InvalidDataException) { }
            if (Directory.EnumerateFiles(dir).Count() != 1) throw new InvalidOperationException("Unverified file remained on disk.");
        }
        finally
        {
            File.Delete(Path.Combine(dir, file));
            if (Directory.Exists(dir)) Directory.Delete(dir);
        }
    }

    private sealed class FixtureHttp(Func<HttpRequestMessage, HttpResponseMessage> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(reply(request));
    }

    public static int VerifyWindows(string output)
    {
        var results = new List<string>();
        try
        {
            using var app = new AppController(demo: true, UiLanguage.Chinese);
            var screens = Taskbar.ReadDisplays().Where(display => display.TaskbarVisible).ToArray();
            Check(screens.Length > 0, "Found visible Windows taskbars");
            var group = RailGroup.Current(app.Views, app.Preferences);
            foreach (var display in screens) VerifyDisplay(display, group, app.Preferences);
            VerifyFullscreen(screens[0]);
            File.WriteAllLines(output, results);
            return 0;
        }
        catch (Exception error)
        {
            results.Add("FAIL " + error);
            File.WriteAllLines(output, results);
            return 1;
        }

        static void DrainLayout() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        static bool WaitFor(Func<bool> ready)
        {
            var started = System.Diagnostics.Stopwatch.StartNew();
            while (!ready() && started.ElapsedMilliseconds < 2500)
            {
                DrainLayout();
                Thread.Sleep(10);
            }
            return ready();
        }
        void VerifyDisplay(Display display, RailGroup? group, Preferences preferences)
        {
            var probe = Task.Run(() => Taskbar.ProbeSlot(display, null)).GetAwaiter().GetResult();
            if (probe.Free is not Pixels bounds) throw new InvalidOperationException($"No verified left-side taskbar slot on {display.Label}.");
            var flyout = new QuotaFlyout(() => { });
            var rail = new RailWindow(() =>
            {
                if (flyout.Expanded) flyout.Dismiss();
                else flyout.Open(display, bounds, group, preferences, DateTimeOffset.UtcNow);
            }, () => { });
            var cover = new Window { WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false,
                ResizeMode = ResizeMode.NoResize, Topmost = true, Width = RailWindow.WidthDip, Height = RailWindow.HeightDip, Background = Ui.Surface };
            try
            {
                var foreground = Native.GetForegroundWindow();
                rail.Present(group, preferences, DateTimeOffset.UtcNow, Taskbar.IsLightTheme(), false,
                    RailWindow.RingHeight(display, preferences));
                rail.Place(bounds, display, false);
                DrainLayout();
                var handle = rail.Handle;
                bool positioned = Native.GetWindowRect(handle, out var actual);
                Check(Native.IsWindowVisible(handle) && positioned && actual == bounds &&
                    display.Band.Contains(actual) && actual.Right <= display.Band.Left + display.Band.Width / 2,
                    $"{display.Label} is physically inside the left side of the Windows taskbar ({actual.Left},{actual.Top} {actual.Width}x{actual.Height})");
                Check(Native.GetForegroundWindow() == foreground, $"{display.Label} retains foreground focus when the rail is shown");

                cover.Show();
                var coverHandle = new WindowInteropHelper(cover).Handle;
                Native.SetWindowPos(coverHandle, -1, bounds.Left, bounds.Top, bounds.Width, bounds.Height, Native.NoActivate);
                DrainLayout();
                rail.Place(bounds, display with { Taskbar = coverHandle }, true);
                DrainLayout();
                Check(!Taskbar.IsAbove(coverHandle, handle) && Native.GetWindowRect(handle, out actual) && actual == bounds &&
                    Native.GetForegroundWindow() == foreground, $"{display.Label} restores stacking without moving the rail or taking focus");
                cover.Hide();

                var hit = Native.WindowFromPoint(new Native.Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2));
                Check(Native.GetAncestor(hit, 2) == handle, $"{display.Label} transparent rail receives pointer input on the taskbar");
                rail.Surface.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                bool settled = WaitFor(() => !flyout.IsAnimating);
                var popover = new WindowInteropHelper(flyout).Handle;
                Check(settled && Native.IsWindowVisible(popover) && Native.GetWindowRect(popover, out var placed) &&
                    placed == Taskbar.FlyoutBounds(display, bounds, QuotaFlyout.WidthDip, QuotaFlyout.HeightDip),
                    $"{display.Label} trigger opens the details card above that screen's taskbar");
                if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621) && !SystemParameters.HighContrast)
                    Check(MicaBackdrop.IsRequested(popover), $"{display.Label} flyout requests the native Windows 11 Mica backdrop");
                Check(ContinuousCorners.HasNativeShape(popover), $"{display.Label} popover clips its actual HWND to continuous corners");
                rail.Surface.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                bool fading = !SystemParameters.ClientAreaAnimation || (flyout.IsAnimating && flyout.IsVisible);
                Check(fading && WaitFor(() => !flyout.IsVisible) && !Native.IsWindowVisible(popover) && Native.IsWindowVisible(handle) &&
                    Native.GetWindowRect(handle, out actual) && actual == bounds,
                    $"{display.Label} second click closes the card and leaves the rail in place");
            }
            finally
            {
                cover.Close();
                flyout.Close();
                rail.Close();
            }
        }

        void Check(bool passed, string name)
        {
            if (!passed) throw new InvalidOperationException(name);
            results.Add("PASS " + name);
        }

        void VerifyFullscreen(Display display)
        {
            // A real window of this process stands in for a game or video player covering the display.
            // It only looks full screen for one scan, then it is hidden again.
            var frame = new Window
            {
                WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
                ShowActivated = false, Background = Brushes.Black, Width = 160, Height = 90
            };
            try
            {
                frame.Show();
                var handle = new WindowInteropHelper(frame).Handle;
                Native.SetWindowLongPtr(handle, -20, (nint)(Native.GetWindowLongPtr(handle, -20).ToInt64() & ~Native.ExToolWindow));
                Native.PositionOverlay(handle, display.Bounds, raise: true, reveal: true);
                DrainLayout();
                if (!Native.GetWindowRect(handle, out var actual) || actual != display.Bounds)
                {
                    results.Add("SKIP " + display.Label + " could not host an exact full-screen test window");
                    return;
                }
                Check(FullscreenScan.CoveredMonitors(Taskbar.ReadDisplays(), includeOwnProcess: true).Contains(display.Monitor),
                    $"{display.Label} recognises an application that covers the whole display");
                frame.Hide();
                DrainLayout();
                Check(!FullscreenScan.CoveredMonitors(Taskbar.ReadDisplays(), includeOwnProcess: true).Contains(display.Monitor),
                    $"{display.Label} shows the rail again once the covering application closes");
            }
            finally { frame.Close(); }
        }
    }

    public static int Render(string directory, UiLanguage language)
    {
        Directory.CreateDirectory(directory);
        try
        {
            using var app = new AppController(demo: true, language);
            var dashboard = new DashboardWindow(app);
            SaveImage(dashboard.Surface, 940, 752, Path.Combine(directory, "dashboard.png"));
            dashboard.Navigate(DashboardPage.Connections);
            SaveImage(dashboard.Surface, 940, 752, Path.Combine(directory, "sources.png"));
            var sourceEditor = new SourceEditor(app, null, () => { }, () => { }, () => { });
            var sourceEditorHost = new StackPanel { Margin = new Thickness(18) };
            sourceEditorHost.Children.Add(sourceEditor.Root);
            SaveImage(sourceEditorHost, 720, 940, Path.Combine(directory, "source-editor.png"));
            sourceEditor.Dispose();
            var sidebar = new DashboardSidebar(_ => { });
            sidebar.HoverForRender(1);
            var sidebarHost = new Border
            {
                Width = 202, Height = 420, Background = Ui.Color("#191714"), Child = sidebar
            };
            SaveImage(sidebarHost, 202, 420, Path.Combine(directory, "sidebar-hover.png"));
            dashboard.Navigate(DashboardPage.Display);
            SaveImage(dashboard.Surface, 940, 700, Path.Combine(directory, "display.png"));
            var now = DateTimeOffset.UtcNow;
            var group = RailGroup.Current(app.Views, app.Preferences);
            var rail = new RailWindow(() => { }, () => { });
            var progress = app.Preferences with { WidgetStyle = WidgetStyle.Bars };
            rail.Present(group, progress, now, false, false);
            SaveImage(rail.Surface, RailWindow.PreferredWidth(progress), RailWindow.HeightDip, Path.Combine(directory, "progress-bars.png"));
            app.SavePreferences(progress);
            dashboard.Navigate(DashboardPage.Display);
            SaveImage(dashboard.Surface, 940, 752, Path.Combine(directory, "progress-editor.png"));
            rail.Present(group, app.Preferences with { WidgetStyle = WidgetStyle.Rings }, now, false, false);
            SaveImage(rail.Surface, RailWindow.WidthDip, RailWindow.HeightDip, Path.Combine(directory, "rail.png"));
            rail.Present(group, app.Preferences with { WidgetStyle = WidgetStyle.Rings }, now, false, true);
            SaveImage(rail.Surface, RailWindow.CompactWidthDip, RailWindow.HeightDip, Path.Combine(directory, "rail-compact.png"));
            foreach (var count in new[] { 1, 3 })
            {
                var preset = app.Preferences with { WidgetStyle = WidgetStyle.Rings, Rings = app.Preferences.Rings.SwitchCount(count) };
                rail.Present(group, preset, now, false, false);
                SaveImage(rail.Surface, RailWindow.PreferredWidth(preset.Rings), RailWindow.HeightDip, Path.Combine(directory, $"rings-{count}.png"));
            }
            var menu = new QuickMenu(app);
            menu.Update();
            menu.Surface.Clip = ContinuousCorners.Shape(menu.Width, menu.Height);
            SaveImage(menu.Surface, (int)menu.Width, (int)menu.Height, Path.Combine(directory, "tray-menu.png"));
            menu.Close();
            var flyout = new QuotaFlyout(() => { });
            flyout.Present(group, app.Preferences, now);
            flyout.Surface.Clip = ContinuousCorners.Shape(QuotaFlyout.WidthDip, QuotaFlyout.HeightDip);
            SaveImage(flyout.Surface, QuotaFlyout.WidthDip, QuotaFlyout.HeightDip, Path.Combine(directory, "flyout.png"));
            flyout.Close();
            dashboard.CloseForExit();
            rail.Close();
            return 0;
        }
        catch (Exception error)
        {
            File.WriteAllText(Path.Combine(directory, "render-error.txt"), error.ToString());
            return 1;
        }
    }

    private static void SaveImage(FrameworkElement visual, int width, int height, string path)
    {
        var size = new Size(width, height);
        visual.Measure(size);
        visual.Arrange(new Rect(size));
        visual.UpdateLayout();
        var image = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        image.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }
}
