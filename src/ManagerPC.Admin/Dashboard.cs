using System.Windows;
using System.Windows.Controls;
using ManagerPC.Core;

namespace ManagerPC.Admin;

public partial class MainWindow
{
    private ActivityReport? report;
    private bool reporting;

    private async void DashboardSelected(object sender, RoutedEventArgs e)
    {
        if (IsLoaded && e.OriginalSource == Tabs && Dashboard.IsSelected) await Run(LoadReportAsync);
    }

    private async void PeriodChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded && Dashboard.IsSelected) await Run(LoadReportAsync);
    }

    private void BreakdownChanged(object sender, SelectionChangedEventArgs e)
    {
        if (report != null) RenderReport(report);
    }

    private async void ToggleReporting(object sender, RoutedEventArgs e)
    {
        var enable = !reporting;
        if (enable && MessageBox.Show(this,
            "일반 시간에 자녀가 앞에 띄운 앱과 사용 시간, 브라우저 사이트 도메인, 앱 차단 내역을 이 PC에 30일 동안 저장합니다. 자녀 화면에도 안내가 표시됩니다. 기록을 켤까요?",
            "활동 기록", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        await Run(async () =>
        {
            await Change(new { action = "reporting", enabled = enable });
            await LoadReportAsync();
        }, enable ? "활동 기록을 시작했습니다." : "활동 기록을 중지했습니다. 기존 기록은 보관 기간까지 유지됩니다.");
    }

    private async void ClearReport(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "모든 기간의 활동 기록을 삭제할까요? 사용 한도와 승인 내역은 유지됩니다.",
            "활동 기록 삭제", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        await Run(async () =>
        {
            await client.Command(new { action = "clearActivity" });
            await LoadReportAsync();
        }, "활동 기록을 삭제했습니다.");
    }

    public async Task LoadReportAsync()
    {
        report = await client.Report(Period.SelectedIndex switch { 1 => 7, 2 => 30, _ => 1 });
        RenderReport(report);
    }

    private static string Duration(long ms) =>
        $"{ms / 3600000:00}:{ms / 60000 % 60:00}:{ms / 1000 % 60:00}";

    private void RenderReport(ActivityReport data)
    {
        ReportRange.Text = $"{data.From:MM.dd} ~ {data.Through:MM.dd}  ·  기록 {(reporting ? "중" : "꺼짐")}";
        var total = data.Days.Sum(row => row.Milliseconds);
        ActivityTime.Text = Duration(total);
        AllowedCount.Text = $"{data.Allowed:N0}건";
        BlockCount.Text = $"{data.Blocked:N0}건";
        var tab = Breakdown.SelectedIndex;
        var history = tab >= 3;
        ActivityGrid.Visibility = history ? Visibility.Visible : Visibility.Collapsed;
        MetricsGrid.Visibility = history ? Visibility.Collapsed : Visibility.Visible;
        if (history)
        {
            ActivityGrid.ItemsSource = (tab == 4 ? data.Blocks : data.Recent).Select(row => new
            {
                At = row.At.ToOffset(TimeSpan.FromHours(9)).ToString("MM-dd HH:mm:ss"),
                Result = row.Reason == "general" ? "허용" : "차단",
                row.App,
                Host = row.Host ?? "—",
                Duration = row.Reason == "general" ? Duration(row.Milliseconds) : "—",
                Reason = row.Reason switch
                {
                    "general" => "일반 사용", "stop" => "부모 중지", "limit" => "한도 소진",
                    "schedule" => "시간대 종료", "clock" => "시계 확인", _ => "앱 정책"
                }
            }).ToList();
        }
        else
        {
            MetricsGrid.Columns[0].Header = tab switch { 1 => "사이트 도메인", 2 => "날짜", _ => "앱" };
            var rows = tab switch { 1 => data.Hosts, 2 => data.Days, _ => data.Apps };
            MetricsGrid.ItemsSource = rows.Select(row => new
            {
                row.Name, Duration = Duration(row.Milliseconds), row.Count,
                Percent = total > 0 ? 100.0 * row.Milliseconds / total : 0
            }).ToList();
        }
        NoActivity.Text = (history ? ActivityGrid : MetricsGrid).Items.Count > 0 ? "" :
            !reporting && data.Allowed + data.Blocked == 0 ? "기록을 켜면 다음 일반 사용부터 집계합니다." :
            "선택한 기간에 해당 내역이 없습니다.";
        ReportNote.Text = history ?
            "최근 300건 · 허용은 앞에 띄운 앱의 사용 구간이며, 차단은 ManagerPC가 실제로 앱을 종료한 경우입니다." :
            tab == 1 ? "상위 200개 · Chrome, Brave, Edge에서 확인한 도메인만 표시합니다. 사이트 시간은 앱 시간에 포함됩니다." :
            "일반 시간에 앞에 띄운 앱을 기준으로 집계합니다. 앱이나 도메인이 바뀌면 새 구간으로 셉니다. 앱은 상위 200개까지 표시합니다.";
    }
}
