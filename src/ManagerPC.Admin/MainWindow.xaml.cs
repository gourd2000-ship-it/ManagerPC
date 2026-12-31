using ManagerPC.Core;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace ManagerPC.Admin;

public partial class MainWindow : Window
{
    private readonly FamilyClient client;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool polling;
    private int revision;
    private bool busy, stopped, timeLimit, homeworkLimit, first = true;
    private string? file;
    private sealed class Row(int index, DayPlan p)
    {
        public string Day => "일월화수목금토"[index] + "요일";
        public string Minutes { get; set; } = p.Minutes.ToString();
        public string Start { get; set; } = Time(p.Start);
        public string End { get; set; } = Time(p.End);
        static string Time(int value) => $"{value / 60:00}:{value % 60:00}";
        static int Parse(string text) => text == "24:00" ? 1440 :
            TimeOnly.TryParseExact(text, "HH:mm", out var time) ? time.Hour * 60 + time.Minute : throw new ArgumentException();
        public DayPlan Plan() => new(int.Parse(Minutes), Parse(Start), Parse(End));
    }
    public MainWindow() : this(FamilyClient.Local(true)) { }
    public MainWindow(FamilyClient client)
    {
        this.client = client;
        InitializeComponent();
        if (FamilyClient.Preview)
        {
            var area = SystemParameters.WorkArea;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Width = Math.Clamp(area.Width - 490, MinWidth, Width);
            Height = Math.Min(Height, area.Height);
            Left = area.Left + Math.Max(0, (area.Width - Width - 482) / 2);
            Top = area.Top + Math.Max(0, (area.Height - Height) / 2);
        }
        Tabs.IsEnabled = Stop.IsEnabled = TimeLimit.IsEnabled = false;
        Loaded += async (_, _) => { await Run(RefreshAsync); if (IsLoaded) timer.Start(); };
        Closed += (_, _) => timer.Stop();
        timer.Tick += async (_, _) =>
        {
            if (busy || polling || WindowState == WindowState.Minimized) return;
            polling = true;
            var start = revision;
            try
            {
                var info = await client.Status();
                if (start == revision) ShowStatus(info);
            }
            catch (Exception) { if (start == revision) Disconnected(); }
            finally { polling = false; }
        };
    }
    private void Disconnected()
    {
        Summary.Text = "서비스 연결 끊김";
        Clock.Visibility = Visibility.Collapsed;
        Detail.Text = "연결을 다시 시도하고 있습니다. 서비스와 부모 계정을 확인하세요.";
        Tabs.IsEnabled = Stop.IsEnabled = TimeLimit.IsEnabled = false;
        Secret.Clear();
        Repeat.Clear();
    }
    private async Task Run(Func<Task> work, string notice = "")
    {
        if (busy) return;
        revision++;
        busy = true; IsEnabled = false;
        try { await work(); Notice.Text = notice; }
        catch (InvalidOperationException ex) { Notice.Text = ex.Message; }
        catch (Exception ex) when (ex is ArgumentException or FormatException or OverflowException)
        { Notice.Text = "한도는 0~1440분, 시간은 08:00 형식으로 입력하세요. 시작과 종료는 달라야 합니다."; }
        catch (Exception) { Notice.Text = "서비스 연결이나 파일 접근 권한을 확인하세요. 변경 결과는 새로 고침으로 확인하세요."; }
        finally { IsEnabled = true; busy = false; }
    }
    public async Task RefreshAsync() => ShowStatus(await client.Status(), true);
    private async void TabSelected(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || e.OriginalSource != Tabs) return;
        if (Dashboard.IsSelected) await Run(LoadReportAsync);
        if (DiagnosticsTab.IsSelected) await Run(LoadDiagnosticsAsync);
    }

    private async void RefreshDiagnostics(object sender, RoutedEventArgs e) => await Run(LoadDiagnosticsAsync);

    public async Task LoadDiagnosticsAsync()
    {
        SaveLog.IsEnabled = false;
        DiagnosticText.Clear();
        var rows = await client.Diagnostics();
        DiagnosticText.Text = rows.Length == 0 ? "기록된 시계 보류나 제한 적용 오류가 없습니다." :
            string.Join("\r\n\r\n", rows.Select(row =>
            {
                var title = row.Details.StartsWith("recovered", StringComparison.Ordinal) ? "서비스 오류 해제" :
                    row.Details == "clock-restored" ? "서비스 시작 시 이전 시계 보류 확인 (최초 발생 시각과 다를 수 있음)" :
                    row.Details == "clock-confirmed" ? "부모 확인으로 시계 보류 해제" :
                    row.Details.StartsWith("clock-hold", StringComparison.Ordinal) ? "시계 보류 발동" :
                    row.Details.Contains("stage=fallback-", StringComparison.Ordinal) ? "대기 전환 중 추가 오류" :
                    row.Details.Contains(" native=5 ", StringComparison.Ordinal) ? "Windows 접근 거부" : "제한 적용 오류";
                return $"[{row.At.ToOffset(TimeSpan.FromHours(9)):yyyy-MM-dd HH:mm:ss.fff} KST] {title}\r\n" +
                    row.Details.ReplaceLineEndings("\r\n");
            }));
        DiagnosticText.ScrollToHome();
        SaveLog.IsEnabled = rows.Length > 0;
    }

    private async void SaveDiagnostics(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            FileName = $"ManagerPC-diagnostics-{DateTime.Now:yyyyMMdd-HHmmss}.txt",
            Filter = "텍스트 파일 (*.txt)|*.txt"
        };
        if (dialog.ShowDialog(this) == true)
            await Run(() => File.WriteAllTextAsync(dialog.FileName, DiagnosticText.Text, System.Text.Encoding.UTF8),
                "화면에 표시된 진단 로그를 저장했습니다.");
    }

    static string DurationText(long seconds) => $"{seconds / 60}분 {seconds % 60}초";
    private void ShowStatus(FamilyStatus info, bool reload = false)
    {
        var reconnect = !Tabs.IsEnabled;
        Tabs.IsEnabled = Stop.IsEnabled = true;
        var parentOnly = info.Child.Length == 0;
        BudgetSummary.Text = parentOnly ? "" :
            $"오늘 일반 사용 {DurationText(info.UsedSeconds)}   ·   기본 시간에서 차감 {DurationText(info.BaseUsedSeconds)}   ·   남은 추가 시간 {DurationText(info.ExtraRemainingSeconds)}";
        Dashboard.IsEnabled = !parentOnly && info.Configured;
        reporting = info.Reporting;
        ToggleLog.Content = reporting ? "기록 끄기" : "기록 켜기";
        if (info.ReportingError) Notice.Text = "활동 기록을 저장하지 못했습니다. 디스크 공간을 확인한 뒤 기록을 다시 켜세요.";
        timeLimit = info.TimeLimitOnly;
        homeworkLimit = info.HomeworkLimit;
        HomeworkControls.Visibility = info.CanChangeHomeworkLimit && !FamilyClient.Preview ? Visibility.Visible : Visibility.Collapsed;
        HomeworkLimit.IsEnabled = info.Configured;
        HomeworkLimit.Content = homeworkLimit ? "숙제 전용 제한 끄기" : "숙제 전용 제한 켜기";
        HomeworkState.Text = homeworkLimit ? "자녀 숙제 전용 제한 켜짐" : "자녀 숙제 전용 제한 꺼짐";
        TimeLimit.Visibility = info.CanChangeTimeLimit && !FamilyClient.Preview ? Visibility.Visible : Visibility.Collapsed;
        TimeLimit.IsEnabled = info.Configured;
        TimeLimit.Content = timeLimit ? "시간 제한 끄기" : "시간 제한 켜기";
        TitleLine.Text = parentOnly ? $"부모 관리자 · {Environment.UserName}" : info.Child;
        ConnectChild.Visibility = parentOnly && info.Configured ? Visibility.Visible : Visibility.Collapsed;
        Stop.Visibility = parentOnly ? Visibility.Collapsed : Visibility.Visible;
        Summary.Text = (info.Stopped ? "사용 중지" : info.ClockHold ? "시계 확인 필요" : info.Mode switch
        {
            OperatingMode.General => info.TimerPaused ? "일반 시간 일시정지" : "일반 사용",
            OperatingMode.Homework => $"{(info.Homework?.PausedAt != null ? "숙제 일시정지" : "숙제 중")} {info.UntilEnd / 60}분 {info.UntilEnd % 60}초 남음",
            _ => "승인 대기"
        })
            + $"    ·    오늘 남은 일반 시간 {info.Remaining / 60}분 {info.Remaining % 60}초";
        Detail.Text = info.Fault ?? (FamilyClient.Preview ? "미리보기 • 시험용 암호만 입력하세요. 종료하면 데이터가 사라집니다." :
            homeworkLimit ? (timeLimit || info.Enforcing ? "시간 제한 켜짐 · 숙제 전용 제한 켜짐" : "시간 제한 꺼짐 · 숙제 전용 제한 켜짐") :
            timeLimit ? "시간 제한 켜짐 • 승인 대기 중에는 자녀 화면을 잠그고 앱을 닫습니다." :
            info.Enforcing ? "사용 제한 적용 모드" :
            info.CanChangeTimeLimit ? "관찰 모드 • 앱과 브라우저를 제한하지 않습니다." :
            "관찰 모드 • 기기 관리 상태와 서비스 버전을 확인하세요.");
        if (parentOnly)
        {
            Summary.Text = info.Configured ? "관리자 등록 완료" : "부모 앱 암호 등록 필요";
            Detail.Text = info.Configured ? "자녀 계정이 아직 연결되지 않았습니다. 일정과 학습 사이트를 먼저 설정할 수 있습니다."
                : "부모 암호 탭에서 앱 전용 암호를 저장하세요.";
        }
        else if (info.Fault == null && info.Mode == OperatingMode.Homework && info.Homework is { } homework)
        {
            var names = info.Sites.Where(s => homework.SiteIds.Contains(s.Id)).Select(s => s.Name);
            var end = homework.PausedAt != null ? "자녀 화면을 다시 사용하면 재개" :
                $"{homework.Deadline.ToOffset(TimeSpan.FromHours(9)):HH:mm} 종료";
            Detail.Text += $"\n{end} · {string.Join(", ", names)} · 내보내기 {(homework.Export ? "허용" : "차단")}";
        }
        Stop.Content = (stopped = info.Stopped) ? "중지 해제" : "사용 중지";
        Clock.Visibility = info.ClockHold ? Visibility.Visible : Visibility.Collapsed;
        if (info.ClockHold)
        {
            Detail.Text = (info.ClockHoldRestored ? "이전에 걸린 시계 보류가 유지되고 있습니다. " : "") +
                "Windows 날짜와 시간이 맞으면 ‘시계 확인 후 보류 해제’를 누르세요." +
                (info.Fault == null ? "" : $"\n{info.Fault}");
        }
        if (reload || reconnect || first) Sites.ItemsSource = info.Sites;
        if (first || Plans.ItemsSource == null)
            Plans.ItemsSource = info.Week.Select((d, i) => new Row(i, d)).ToList();
        if (first && !info.Configured) Tabs.SelectedIndex = 3;
        first = false;
    }
    async Task Change(object cmd) { await client.Command(cmd); await RefreshAsync(); }
    async void Connect(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        var script = Path.Combine(RegisterParent.Product, "tools", "setup.ps1");
        try
        {
            var code = await RegisterParent.Elevate(script, "-Action", "Connect", "-CallerSid");
            if (code == 2) return;
            if (code != 0) throw new InvalidOperationException("자녀 계정을 연결하지 못했습니다. 서비스 상태를 확인하세요.");
            await RefreshAsync();
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223) { }
    });
    async void Reload(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        var info = await client.Status();
        Plans.ItemsSource = null;
        ShowStatus(info, true);
        if (Dashboard.IsSelected) await LoadReportAsync();
    });
    async void ChangeTimeLimit(object sender, RoutedEventArgs e)
    {
        var enabled = !timeLimit;
        if (enabled && MessageBox.Show(this,
            "사용 가능한 시간이 없으면 자녀 화면이 잠기고 실행 중인 앱이 닫힙니다. 저장하지 않은 내용은 사라질 수 있습니다.\n\n숙제가 끝나도 일반 시간이 남아 있고 허용 시간대라면 계속 사용할 수 있습니다. 시간 제한을 켤까요?",
            "자녀 시간 제한", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        await Run(() => Change(new { action = "timeLimit", enabled }),
            enabled ? "자녀 계정의 시간 제한을 켰습니다." : "자녀 계정의 시간 제한을 껐습니다.");
    }
    async void ChangeHomeworkLimit(object sender, RoutedEventArgs e)
    {
        var enabled = !homeworkLimit;
        if (enabled && MessageBox.Show(this,
            "숙제 중에는 자녀의 Chrome을 다시 열고 다른 일반 앱을 닫습니다. 저장하지 않은 작업이 사라질 수 있습니다. 숙제 전용 제한을 켤까요?",
            "숙제 전용 제한", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        await Run(() => Change(new { action = "homeworkLimit", enabled }),
            enabled ? "자녀 계정에서 숙제를 시작하거나 재개하면 적용됩니다." : "숙제 전용 제한을 껐습니다.");
    }
    async void Pause(object sender, RoutedEventArgs e)
    {
        if (!stopped && MessageBox.Show(this, "사용을 중지하면 숙제와 추가 시간이 취소됩니다. 계속할까요?", "사용 중지", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        await Run(() => Change(new { action = "stop", enabled = !stopped }));
    }
    async void Confirm(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, $"현재 PC 시각은 {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}입니다.\n" +
            "날짜와 시간이 맞으면 보류를 해제할까요? 진행 중인 숙제는 취소됩니다.", "시계 확인",
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
            await Run(() => Change(new { action = "confirmClock" }));
    }
    async void SaveDays(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        Plans.CommitEdit(DataGridEditingUnit.Cell, true); Plans.CommitEdit(DataGridEditingUnit.Row, true);
        var days = Plans.ItemsSource.Cast<Row>().Select(r => r.Plan()).ToArray();
        Week.Validate(days);
        var info = await client.Status();
        var today = (int)info.BudgetDate.DayOfWeek;
        var minutes = days[today].Minutes;
        DateOnly? restartBaseOn = null;
        if (!info.ClockHold && info.BaseUsedSeconds > 0 && minutes > 0 &&
            (minutes != info.Week[today].Minutes || days.SequenceEqual(info.Week)))
        {
            var left = Math.Max(0, minutes * 60L - info.BaseUsedSeconds);
            var choice = MessageBox.Show(this,
                $"오늘 기본 시간에서 이미 {DurationText(info.BaseUsedSeconds)}를 사용했습니다.\n" +
                $"지금부터 기본 시간 {minutes}분을 새로 허용할까요?\n\n" +
                $"예  ·  지금부터 {minutes}분 허용\n아니요  ·  오늘 사용분을 빼고 {DurationText(left)} 허용\n\n" +
                $"남은 추가 시간 {DurationText(info.ExtraRemainingSeconds)}은 그대로 유지됩니다.",
                "오늘 기본 시간 적용", MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.No);
            if (choice == MessageBoxResult.Cancel) throw new InvalidOperationException("일정 저장을 취소했습니다.");
            if (choice == MessageBoxResult.Yes) restartBaseOn = info.BudgetDate;
        }
        await Change(new { action = "schedule", days, restartBaseOn });
    }, "일정을 저장했습니다.");
    public async Task SavePasswordAsync()
    {
        var password = Secret.Password; var repeat = Repeat.Password;
        Secret.Clear(); Repeat.Clear();
        if (string.IsNullOrWhiteSpace(password) || password != repeat) throw new InvalidOperationException("두 암호를 동일하게 입력하세요.");
        await Change(new { action = "password", password });
        Tabs.SelectedIndex = 0;
    }
    async void SavePassword(object sender, RoutedEventArgs e) => await Run(SavePasswordAsync, "암호를 저장했습니다.");
    async void Toggle(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (Sites.SelectedItem is not SiteChoice site) throw new InvalidOperationException("목록에서 사이트를 선택하세요.");
        await Change(new { action = "toggle", site = site.Id, enabled = !site.Enabled });
    }, "사이트 사용 상태를 변경했습니다. 편집 중인 파일이 있다면 변경 내용을 확인하세요.");
    async void ToggleExport(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (Sites.SelectedItem is not SiteChoice site) throw new InvalidOperationException("목록에서 사이트를 선택하세요.");
        await Change(new { action = "exportCapability", site = site.Id, enabled = !site.AllowExport });
    }, "내보내기 가능 여부를 변경했습니다. 편집 중인 파일이 있다면 변경 내용을 확인하세요.");
    async void OpenSites(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ManagerPC", FamilyClient.Preview ? "Preview" : "Admin");
        Directory.CreateDirectory(folder);
        file = Path.Combine(folder, "sites.json");
        if (!File.Exists(file) || MessageBox.Show(this, "기존 편집본을 서비스의 현재 설정으로 바꿀까요? 아니요를 누르면 편집본을 계속 사용합니다.", "사이트 편집", MessageBoxButton.YesNo) == MessageBoxResult.Yes) await File.WriteAllTextAsync(file, await client.SiteFile());
        Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "notepad.exe")) { ArgumentList = { file } });
    }, "부모 계정의 편집본입니다. 저장 후 검증해 주세요.");
    async void Import(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (file == null) throw new InvalidOperationException("sites.json 열기로 편집본을 준비하세요.");
        if (new FileInfo(file).Length > 200000) throw new InvalidOperationException("설정 파일이 너무 큽니다.");
        await Change(new { action = "import", json = await File.ReadAllTextAsync(file) });
    }, "검증한 사이트 설정을 적용했습니다.");
    static string Label(string? s) => s switch
    {
        "PasswordChanged" => "암호 설정",
        "ApprovalGranted" => "승인",
        "ApprovalCancelled" => "취소",
        "ApprovalRejected" => "거절",
        "AuthenticationFailed" => "암호 오류",
        "AuthenticationThrottled" => "인증 대기",
        "ManualStop" => "수동 중지",
        "Resumed" => "중지 해제",
        "BaseTimeRestarted" => "오늘 기본 시간 새로 시작",
        "TimeLimitEnabled" => "시간 제한 켜기",
        "TimeLimitDisabled" => "시간 제한 끄기",
        "HomeworkLimitEnabled" => "숙제 제한 켜기",
        "HomeworkLimitDisabled" => "숙제 제한 끄기",
        "ClockConfirmed" => "시계 확인",
        "ClockHoldTriggered" => "시계 보류",
        "PolicyError" => "정책 오류",
        "AppCloseDenied" => "일부 앱 종료 권한 없음",
        "HomeworkStarted" => "자녀 직접 시작",
        "HomeworkAdjusted" => "자녀 직접 변경",
        "General" => "일반 연장",
        "Homework" => "숙제",
        "ChangeSites" => "사이트 변경",
        "Extend" => "시간 연장",
        "Shorten" => "시간 단축",
        "Cancel" => "숙제 완료",
        _ => s ?? "—"
    };
    async void LoadAudit(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        HistoryGrid.ItemsSource = (await client.Audit()).Select(x => new
        {
            At = x.At.ToOffset(TimeSpan.FromHours(9)).ToString("yyyy-MM-dd HH:mm:ss"),
            Event = Label(x.Kind),
            Action = Label(x.Action),
            x.Minutes,
            Sites = string.Join(", ", x.SiteIds),
            x.Export
        }).ToList();
    });
}
