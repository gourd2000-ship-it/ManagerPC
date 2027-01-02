using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.IO;
using System.Security.Principal;
using ManagerPC.Core;
using ManagerPC.Service;
using ManagerPC.Service.Ipc;
using ManagerPC.Service.Storage;
using Xunit;

namespace ManagerPC.DesktopTests;

public class WindowsTests
{
    // Rendering the views can take several seconds. Advance only between UI assertions.
    private sealed class ViewClock : TimeProvider
    {
        public int ElapsedSeconds;
        public int CorrectionMs;
        public override DateTimeOffset GetUtcNow() => new DateTimeOffset(2026, 12, 23, 14, 22, 19, TimeSpan.Zero)
            .AddSeconds(ElapsedSeconds).AddMilliseconds(CorrectionMs);
        public override long GetTimestamp() => ElapsedSeconds * TimestampFrequency;
    }
    [Fact]
    public async Task SetupThroughHomeworkAndRevokeUsingRealViews()
    {
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            dispatcher.InvokeAsync(async () =>
            {
                try { await Exercise(); completed.SetResult(); }
                catch (Exception e) { completed.SetException(e); }
                finally { dispatcher.InvokeShutdown(); }
            });
            Dispatcher.Run();
        })
        { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        await completed.Task.WaitAsync(TimeSpan.FromSeconds(30));
    }
    static void Capture(Window view, string name)
    {
        var content = (FrameworkElement)view.Content;
        var size = new Size(view.Width - 16, view.Height - 40);
        content.Measure(size); content.Arrange(new Rect(size)); content.UpdateLayout();
        var image = new System.Windows.Media.Imaging.RenderTargetBitmap((int)size.Width, (int)size.Height, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        var visual = new System.Windows.Media.DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            context.DrawRectangle(view.Background, null, new Rect(size));
            context.DrawRectangle(new System.Windows.Media.VisualBrush(content) { ViewboxUnits = System.Windows.Media.BrushMappingMode.Absolute, Viewbox = new Rect(size) }, null, new Rect(size));
        }
        image.Render(visual);
        var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
        png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
        using var stream = File.Create(Path.Combine(AppContext.BaseDirectory, name + ".png"));
        png.Save(stream);
        Assert.True(stream.Length > 2000);
    }

    static async Task Exercise()
    {
        var folder = Directory.CreateTempSubdirectory();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        using var me = WindowsIdentity.GetCurrent();
        var db = new Database(Path.Combine(folder.FullName, "view.db"));
        db.Initialize();
        var clock = new ViewClock();
        db.AddUsage(DailyBudget.KoreaDate(clock.GetUtcNow()), 401);
        var family = new FamilySession(db, folder.FullName, clock) { AllowTimeLimit = true, AwakeTicks = () => 0 };
        family.Schedule(Week.Uniform(3, 0, 1440));
        family.Import(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "sites.json")));
        var suffix = Guid.NewGuid().ToString();
        var run = FamilyHost.Listen(family, me.User!, me.User!, suffix, () => (uint)System.Diagnostics.Process.GetCurrentProcess().SessionId, stop.Token);
        try
        {
            var admin = new Admin.MainWindow(new FamilyClient(true, suffix, me.User!));
            int locks = 0;
            var agent = new Agent.MainWindow(new FamilyClient(false, suffix, me.User!), () => ++locks > 1);
            var pause = (Button)agent.FindName("PauseButton");
            await admin.RefreshAsync();
            ((PasswordBox)admin.FindName("Secret")).Password = "test-only";
            ((PasswordBox)admin.FindName("Repeat")).Password = "test-only";
            await admin.SavePasswordAsync();
            Assert.True(family.Snapshot().Configured);
            family.SetTimeLimit(true);
            await admin.RefreshAsync();
            Assert.Equal("시간 제한 끄기", ((Button)admin.FindName("TimeLimit")).Content);
            await agent.RefreshAsync();
            Assert.True(agent.Topmost);
            Assert.Equal(Visibility.Collapsed, pause.Visibility);
            Assert.Equal(WindowStyle.None, agent.WindowStyle);
            Assert.Contains("오늘 일반 사용 6분 41초", ((TextBlock)admin.FindName("BudgetSummary")).Text);
            ((ComboBox)agent.FindName("Minutes")).Text = "2";
            ((PasswordBox)agent.FindName("Secret")).Password = "test-only";
            await agent.SubmitAsync();
            Assert.Equal(120, family.Snapshot().ExtraSeconds);
            Assert.False(agent.Topmost);
            Assert.Equal("00:02:00", ((TextBlock)agent.FindName("TimeLeft")).Text);
            family.Tick(true, parentConsole: false);
            await agent.RefreshAsync();
            Capture(agent, "pause-general");
            family.Tick(false, parentConsole: false);
            Assert.Equal(Visibility.Visible, pause.Visibility);
            pause.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(1, locks);
            Assert.Contains("잠그지 못했어요", ((TextBlock)agent.FindName("Message")).Text);
            Assert.False(agent.Topmost);
            Assert.Equal(WindowStyle.SingleBorderWindow, agent.WindowStyle);
            family.Toggle("canva", true);
            family.Toggle("fox", true);
            family.SetHomeworkLimit(true);
            await admin.RefreshAsync();
            Capture(admin, "parent");
            await Dispatcher.Yield(DispatcherPriority.ContextIdle);
            Capture(admin, "parent");
            var plans = (DataGrid)admin.FindName("Plans");
            Assert.All(plans.Columns, c => Assert.True(c.ActualWidth >= 100));
            Assert.Equal(7, plans.Items.Count);
            ((TabItem)admin.FindName("DiagnosticsTab")).IsSelected = true;
            await admin.LoadDiagnosticsAsync();
            Assert.False(((Button)admin.FindName("SaveLog")).IsEnabled);
            using (var connection = db.Open())
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "INSERT INTO policy_diagnostics(occurred_utc,details) VALUES($at,$details)";
                command.Parameters.AddWithValue("$at", clock.GetUtcNow().ToString("O"));
                command.Parameters.AddWithValue("$details", "error stage=monitor native=5 app=Protected.exe operation=kill");
                command.ExecuteNonQuery();
            }
            await admin.LoadDiagnosticsAsync();
            var diagnostics = ((TextBox)admin.FindName("DiagnosticText")).Text;
            Assert.Contains("KST] Windows 접근 거부", diagnostics);
            Assert.Contains("app=Protected.exe", diagnostics);
            Assert.True(((Button)admin.FindName("SaveLog")).IsEnabled);
            Capture(admin, "diagnostics");
            family.SetReporting(true);
            await admin.RefreshAsync();
            ((TabItem)admin.FindName("Dashboard")).IsSelected = true;
            await admin.LoadReportAsync();
            Assert.Equal("기록 끄기", ((Button)admin.FindName("ToggleLog")).Content);
            Assert.Equal("0건", ((TextBlock)admin.FindName("AllowedCount")).Text);
            Capture(admin, "dashboard-empty");
            using (var connection = db.Open())
            using (var cmd = connection.CreateCommand())
            {
                var now = clock.GetUtcNow();
                cmd.CommandText = """
                    INSERT INTO activity(day,started,app,host,duration_ms,reason) VALUES
                        ($day,$at,'chrome.exe','example.org',243000,'general'),
                        ($day,$at,'mspaint.exe',NULL,147000,'general'),
                        ($day,$at,'game.exe',NULL,0,'limit');
                    """;
                cmd.Parameters.AddWithValue("$day", DailyBudget.KoreaDate(now).ToString("O"));
                cmd.Parameters.AddWithValue("$at", now.ToString("O"));
                cmd.ExecuteNonQuery();
            }
            await admin.LoadReportAsync();
            Assert.Equal("00:06:30", ((TextBlock)admin.FindName("ActivityTime")).Text);
            Assert.Equal("1건", ((TextBlock)admin.FindName("BlockCount")).Text);
            await Dispatcher.Yield(DispatcherPriority.ContextIdle);
            Capture(admin, "dashboard");
            var breakdown = (ListBox)admin.FindName("Breakdown");
            breakdown.SelectedIndex = 1;
            Assert.Single(((DataGrid)admin.FindName("MetricsGrid")).Items.Cast<object>());
            breakdown.SelectedIndex = 3;
            Assert.Equal(3, ((DataGrid)admin.FindName("ActivityGrid")).Items.Count);
            Capture(admin, "dashboard-history");
            await Dispatcher.Yield(DispatcherPriority.ContextIdle);
            Capture(admin, "dashboard-history");
            breakdown.SelectedIndex = 4;
            Assert.Single(((DataGrid)admin.FindName("ActivityGrid")).Items.Cast<object>());
            ((TabControl)admin.FindName("Tabs")).SelectedIndex = 0;
            await agent.RefreshAsync();
            Assert.Equal(Visibility.Visible, ((TextBlock)agent.FindName("Recording")).Visibility);
            var kind = (ComboBox)agent.FindName("Kind");
            kind.SelectedIndex = 1;
            ((ComboBox)agent.FindName("Minutes")).Text = "10";
            var choices = ((Panel)agent.FindName("Choices")).Children.OfType<CheckBox>().ToArray();
            Assert.Equal(2, choices.Length);
            choices[0].IsChecked = true;
            Assert.Equal(Visibility.Collapsed, ((CheckBox)agent.FindName("Export")).Visibility);
            choices[1].IsChecked = true;
            Assert.Empty(((TextBlock)agent.FindName("Message")).Text);
            var export = (CheckBox)agent.FindName("Export");
            var secret = (PasswordBox)agent.FindName("Secret");
            Assert.Equal(Visibility.Collapsed, secret.Visibility);
            Capture(agent, "approval");
            await agent.SubmitAsync();
            Assert.False(family.Snapshot().Homework!.Export);
            Capture(agent, "pause-homework");
            Assert.Equal(Visibility.Visible, pause.Visibility);
            pause.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(2, locks);
            family.Tick(false, parentConsole: false);
            await agent.RefreshAsync();
            Assert.Contains("일시정지", ((TextBlock)agent.FindName("Mode")).Text);
            family.Tick(true, parentConsole: false);
            await agent.RefreshAsync();
            Assert.Equal("숙제 시간", ((TextBlock)agent.FindName("Mode")).Text);
            Assert.False(((ComboBoxItem)kind.Items[1]).IsEnabled);
            var end = family.Snapshot().Homework!.Deadline;
            kind.SelectedIndex = (int)GrantKind.Extend;
            Assert.Equal(Visibility.Collapsed, secret.Visibility);
            await agent.SubmitAsync();
            Assert.Equal(end.AddMinutes(10), family.Snapshot().Homework!.Deadline);
            kind.SelectedIndex = (int)GrantKind.Shorten;
            Assert.Equal(Visibility.Collapsed, secret.Visibility);
            await agent.SubmitAsync();
            Assert.Equal(end, family.Snapshot().Homework!.Deadline);
            kind.SelectedIndex = (int)GrantKind.ChangeSites;
            Assert.Equal(Visibility.Visible, secret.Visibility);
            Assert.Equal(Visibility.Visible, export.Visibility);
            Assert.False(export.IsChecked);
            export.IsChecked = true;
            for (var i = 0; i < 100; i++)
                db.WriteAudit(AuditKind.ClockConfirmed, clock.GetUtcNow());
            ((PasswordBox)agent.FindName("Secret")).Password = "test-only";
            await agent.SubmitAsync();
            Assert.True(family.Snapshot().Homework!.Export);
            Assert.Equal(120, family.Snapshot().Remaining);
            var history = await new FamilyClient(true, suffix, me.User!).Audit();
            Assert.Contains(history, x => x.Export && x.SiteIds.Contains("canva"));
            // The checkbox binding runs during layout, after the audit request completes.
            var tabs = (TabControl)admin.FindName("Tabs");
            tabs.SelectedIndex = 2;
            ((Button)admin.FindName("AuditButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            while (!admin.IsEnabled) await Task.Delay(10, stop.Token);
            Capture(admin, "audit");
            await Dispatcher.Yield(DispatcherPriority.ContextIdle);
            var historyGrid = (DataGrid)admin.FindName("HistoryGrid");
            Assert.Equal(100, historyGrid.Items.Count);
            var exportColumn = Assert.Single(historyGrid.Columns.OfType<DataGridCheckBoxColumn>());
            Assert.True(Assert.IsType<CheckBox>(exportColumn.GetCellContent(historyGrid.Items[0])).IsChecked);
            Assert.False(Assert.IsType<CheckBox>(exportColumn.GetCellContent(historyGrid.Items[1])).IsChecked);
            tabs.SelectedIndex = 0;
            Capture(agent, "homework");
            family.Tick(false, parentConsole: true);
            await admin.RefreshAsync();
            Assert.Contains("일시정지", ((TextBlock)admin.FindName("Summary")).Text);
            Assert.DoesNotContain("종료", ((TextBlock)admin.FindName("Detail")).Text);
            family.Fault = "test";
            await agent.RefreshAsync();
            Assert.True(agent.Topmost);
            Assert.Equal((int)GrantKind.Cancel, kind.SelectedIndex);
            Assert.Equal(Visibility.Collapsed, secret.Visibility);
            await agent.SubmitAsync();
            Assert.Null(family.Snapshot().Homework);
            family.Fault = null;
            await agent.RefreshAsync();
            Assert.False(agent.Topmost);

            // A closed laptop can receive its next day's allowance and a UTC correction
            // before the same child window gets another chance to refresh.
            family.Stop(true);
            family.Stop(false);
            var days = Week.Uniform(65, 0, 1440);
            days[(int)DayOfWeek.Wednesday] = new(3, 0, 1440);
            family.Schedule(days);
            family.Tick(false, parentConsole: false);
            await agent.RefreshAsync();
            Assert.True(agent.Topmost);
            Assert.Equal("승인 대기", ((TextBlock)agent.FindName("Mode")).Text);
            clock.ElapsedSeconds = 6000;
            family.Tick(false, parentConsole: false);
            clock.ElapsedSeconds++;
            clock.CorrectionMs = -1564;
            family.Snapshot();
            family.Tick(true, parentConsole: false);
            await agent.RefreshAsync();
            Assert.False(agent.Topmost);
            Assert.Equal(WindowStyle.SingleBorderWindow, agent.WindowStyle);
            Assert.Equal("일반 사용", ((TextBlock)agent.FindName("Mode")).Text);
            Assert.Equal("01:05:00", ((TextBlock)agent.FindName("TimeLeft")).Text);
            Assert.True(kind.IsEnabled);
            kind.SelectedIndex = (int)GrantKind.Homework;
            Assert.All(choices, box => Assert.True(box.IsEnabled));
            choices[0].IsChecked = true;
            Assert.True(choices[0].IsChecked);
            family.Stop(true);
            await agent.RefreshAsync();
            Assert.True(agent.Topmost);
            Assert.Contains("중지", ((TextBlock)agent.FindName("Mode")).Text);
            family.SetTimeLimit(false);
            await agent.RefreshAsync();
            Assert.False(agent.Topmost);
            family.Stop(false);
            family.SetTimeLimit(true);
            clock.CorrectionMs -= 20000;
            await agent.RefreshAsync();
            Assert.True(agent.Topmost);
            Assert.False(kind.IsEnabled);
            Assert.Contains("시계 확인 후 보류 해제", ((TextBlock)agent.FindName("Help")).Text);
            await admin.RefreshAsync();
            var confirm = (Button)admin.FindName("Clock");
            Assert.Equal(Visibility.Visible, confirm.Visibility);
            Assert.Contains("Windows 날짜와 시간", ((TextBlock)admin.FindName("Detail")).Text);
            Capture(admin, "parent-clock");
            var confirmClock = new { action = "confirmClock" };
            await Assert.ThrowsAsync<InvalidOperationException>(() => new FamilyClient(false, suffix, me.User!).Command(confirmClock));
            Assert.True(family.Snapshot().ClockHold);
            await new FamilyClient(true, suffix, me.User!).Command(confirmClock);
            await admin.RefreshAsync();
            Assert.Equal(Visibility.Collapsed, confirm.Visibility);
            await admin.LoadDiagnosticsAsync();
            Assert.Contains("부모 확인으로 시계 보류 해제", ((TextBox)admin.FindName("DiagnosticText")).Text);
            await agent.RefreshAsync();
            Assert.False(agent.Topmost);
            Assert.True(kind.IsEnabled);
            foreach (var window in new Window[] { agent, admin })
            {
                window.Measure(new Size(window.Width, window.Height));
                window.Arrange(new Rect(0, 0, window.Width, window.Height));
                window.UpdateLayout();
                window.Close();
            }
        }
        finally { stop.Cancel(); await run; folder.Delete(true); }
    }
}
