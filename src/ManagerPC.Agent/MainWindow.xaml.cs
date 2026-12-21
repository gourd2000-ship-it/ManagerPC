using ManagerPC.Core;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Media;
using System.Runtime.InteropServices;

namespace ManagerPC.Agent;

public partial class MainWindow : Window
{
    readonly FamilyClient client;
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly Warnings warnings = new();
    SiteChoice[] available = [];
    bool refreshing, sending, managed, locked;
    readonly List<Window> covers = new();
    FamilyStatus? status;
    public MainWindow() : this(FamilyClient.Local(false)) { }
    public MainWindow(FamilyClient client)
    {
        this.client = client;
        InitializeComponent();
        if (FamilyClient.Preview)
        {
            var area = SystemParameters.WorkArea;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Height = Math.Min(Height, area.Height);
            Left = area.Right - Width - Math.Max(0, (area.Width - 1312) / 2);
            Top = area.Top + Math.Max(0, (area.Height - Height) / 2);
        }
        Form.IsEnabled = false;
        timer.Tick += async (_, _) => await RefreshAsync();
        Loaded += async (_, _) =>
        {
            if (Environment.GetCommandLineArgs().Contains("--simulate"))
            {
                var result = await StatusClient.GetAsync(SimulationProtocol.PipeName, TimeSpan.FromSeconds(2));
                Mode.Text = result.Connection == ConnectionState.Connected ? "모의 서비스 연결됨 · 승인 대기" : "모의 서비스 미연결";
                Connection.Text = "모의 실행"; return;
            }
            await RefreshAsync(); timer.Start();
        };
        Closing += (_, e) => { if (locked) e.Cancel = true; };
        Closed += (_, _) => { timer.Stop(); ClearCovers(); Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= DisplayChanged; };
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += DisplayChanged;
    }
    void SelectKind(object sender, SelectionChangedEventArgs e)
    {
        if (Picker == null) return;
        Message.Text = "";
        Picker.Visibility = Kind.SelectedIndex is 1 or 2 ? Visibility.Visible : Visibility.Collapsed;
        Amount.Visibility = Kind.SelectedIndex is 2 or 5 ? Visibility.Collapsed : Visibility.Visible;
        foreach (CheckBox box in Choices.Children)
            box.IsChecked = Kind.SelectedIndex == 2 && status?.Homework?.SiteIds.Contains(((SiteChoice)box.Tag).Id) == true;
        UpdateExport();
        Secret.Clear();
    }
    SiteChoice[] Selected() => Choices.Children.OfType<CheckBox>().Where(c => c.IsChecked == true).Select(c => (SiteChoice)c.Tag).ToArray();
    void UpdateExport()
    {
        Export.Visibility = Selected().Any(x => x.AllowExport) ? Visibility.Visible : Visibility.Collapsed;
        Export.IsChecked = false;
    }
    void Rebuild()
    {
        Choices.Children.Clear();
        foreach (var site in available)
        {
            var check = new CheckBox { Content = site.Name, Tag = site };
            check.Checked += (_, _) => UpdateExport(); check.Unchecked += (_, _) => UpdateExport();
            Choices.Children.Add(check);
        }
        Empty.Visibility = available.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateExport();
    }
    public async Task RefreshAsync()
    {
        if (refreshing) return;
        refreshing = true;
        try
        {
            var s = await client.Status();
            status = s;
            var studying = s.HomeworkLimit && s.Homework != null && !FamilyClient.Preview;
            managed = (s.Enforcing || studying) && !FamilyClient.Preview;
            Connection.Text = FamilyClient.Preview ? "미리보기 · 시험용 암호만" :
                studying ? "숙제 전용 제한 켜짐" :
                s.HomeworkLimit && !s.Enforcing ? "숙제 중에만 제한" :
                s.TimeLimitOnly ? "시간 제한 켜짐" : managed ? "서비스 연결됨" : "관찰 모드";
            Help.Text = managed && s.Mode == OperatingMode.Waiting ?
                "다시 사용하려면 부모 승인이 필요해요. 계정을 바꾸려면 Ctrl + Alt + Del을 누르고 사용자 전환을 선택하세요." :
                studying ? "Chrome에서 승인된 학습 사이트만 사용할 수 있어요. 숙제가 끝나기 전에 저장하세요." :
                managed ? "시간이 끝나면 앱이 닫힐 수 있으니 미리 저장하세요." : "현재는 앱과 브라우저를 제한하지 않습니다.";
            var next = s.Sites.Where(x => x.Enabled).ToArray();
            if (!next.SequenceEqual(available)) { available = next; Rebuild(); }
            Mode.Text = s.Fault != null ? "제한 적용 오류" : s.Stopped ? "부모가 사용을 중지했어요" : s.ClockHold ? "날짜와 시간 확인 필요" :
                s.Mode switch { OperatingMode.General => "일반 사용", OperatingMode.Homework => "숙제 시간", _ => "승인 대기" };
            TimeLeft.Text = s.Mode == OperatingMode.Waiting ? "—" : $"{s.UntilEnd / 3600:00}:{s.UntilEnd / 60 % 60:00}:{s.UntilEnd % 60:00}";
            Description.Text = s.Fault ?? (!s.Configured ? "부모 계정에서 앱 암호를 등록하세요." :
                s.Mode == OperatingMode.Homework && s.Homework != null ?
                $"{s.Homework.Deadline.ToOffset(TimeSpan.FromHours(9)):HH:mm} 종료  ·  " + string.Join(", ", available.Where(x => s.Homework.SiteIds.Contains(x.Id)).Select(x => x.Name))
                : $"오늘 남은 일반 시간 {s.Remaining / 60}분 {s.Remaining % 60}초");
            var alert = warnings.Update(s.UntilEnd);
            if (alert.HasValue && managed) { System.Media.SystemSounds.Exclamation.Play(); if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal; Activate(); }
            Warning.Text = s.RetryAt != null ? $"암호 입력 대기 중 · {Math.Max(0, Math.Ceiling((s.RetryAt.Value - DateTimeOffset.UtcNow).TotalSeconds))}초" :
                s.UntilEnd is > 0 and <= 10 ? $"{s.UntilEnd}초 뒤 종료됩니다." : s.UntilEnd is > 0 and <= 300 ? "작업을 저장하세요. 곧 시간이 끝나요." : "";
            Form.IsEnabled = s.Configured && !s.Stopped && !s.ClockHold && s.RetryAt == null && s.Fault == null;
            for (int i = 2; i < 6; i++) ((ComboBoxItem)Kind.Items[i]).IsEnabled = s.Homework != null;
            if (s.Homework == null && Kind.SelectedIndex >= 2) Kind.SelectedIndex = 0;
            Lock(managed && s.Mode == OperatingMode.Waiting);
        }
        catch (Exception)
        {
            status = null; Form.IsEnabled = false; Connection.Text = "연결 끊김"; Mode.Text = "서비스를 확인해 주세요.";
            Description.Text = "연결을 다시 시도하고 있어요."; TimeLeft.Text = "—"; Warning.Text = "";
            Lock(managed);
        }
        finally { refreshing = false; }
    }
    async void Send(object sender, RoutedEventArgs e) => await SubmitAsync();
    public async Task SubmitAsync()
    {
        if (sending || !Form.IsEnabled) return;
        Message.Foreground = Brushes.DarkRed;
        sending = true; Submit.IsEnabled = false;
        try
        {
            var kind = (GrantKind)Kind.SelectedIndex;
            int minutes = 0;
            if (Amount.Visibility == Visibility.Visible && (!int.TryParse(Minutes.Text, out minutes) || minutes <= 0))
                throw new InvalidOperationException("1분 이상의 시간을 입력하세요.");
            var selected = Picker.Visibility == Visibility.Visible ? Selected() : [];
            if (Picker.Visibility == Visibility.Visible && selected.Length == 0) throw new InvalidOperationException("사이트를 선택하세요.");
            var password = Secret.Password; Secret.Clear();
            if (password.Length == 0) throw new InvalidOperationException("부모 암호를 입력하세요.");
            var request = new GrantRequest(Guid.NewGuid(), kind, minutes, selected.Select(s => s.Id).ToArray(),
                selected.Any(s => s.AllowExport) && Export.IsChecked == true);
            await client.Command(new { action = "grant", password, request });
            Kind.SelectedIndex = 0; Message.Foreground = Brushes.Teal; Message.Text = "승인 내용을 반영했습니다.";
        }
        catch (InvalidOperationException ex) { Message.Text = ex.Message; }
        catch (Exception) { Message.Text = "연결을 확인한 뒤 남은 시간을 확인하세요."; }
        finally { Secret.Clear(); await RefreshAsync(); Submit.IsEnabled = true; sending = false; }
    }
    void DisplayChanged(object? sender, EventArgs args) => Dispatcher.InvokeAsync(() => { if (locked) Cover(); });
    void ClearCovers() { var old = covers.ToArray(); covers.Clear(); foreach (var w in old) w.Close(); }
    void Lock(bool value)
    {
        if (value == locked)
        {
            if (locked && IsVisible)
            {
                if (WindowState != WindowState.Maximized) WindowState = WindowState.Maximized;
                foreach (var cover in covers)
                    if (cover.WindowState == WindowState.Minimized) cover.WindowState = WindowState.Normal;
                if (!IsActive) Activate();
            }
            return;
        }
        locked = value; WindowState = WindowState.Normal;
        WindowStyle = value ? WindowStyle.None : WindowStyle.SingleBorderWindow;
        ResizeMode = value ? ResizeMode.NoResize : ResizeMode.CanResize;
        Topmost = value;
        if (value)
        {
            WindowState = WindowState.Maximized;
            if (IsVisible) { Cover(); Activate(); }
        }
        else ClearCovers();
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct Bounds { public int Left, Top, Right, Bottom; }
    private delegate bool Monitor(nint screen, nint dc, ref Bounds bounds, nint data);
    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(nint dc, nint clip, Monitor action, nint data);
    [DllImport("user32.dll")] static extern nint MonitorFromWindow(nint window, uint flags);
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    void Cover()
    {
        ClearCovers();
        var current = MonitorFromWindow(new System.Windows.Interop.WindowInteropHelper(this).Handle, 2);
        EnumDisplayMonitors(0, 0, (nint screen, nint dc, ref Bounds r, nint data) =>
        {
            if (screen == current) return true;
            var w = new Window
            {
                WindowStyle = WindowStyle.None,
                ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false,
                ShowActivated = false,
                Topmost = true,
                Background = Background,
                Content = new TextBlock
                {
                    Text = "부모 승인 대기 중",
                    FontSize = 28,
                    Foreground = Brushes.Teal,
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Center
                }
            };
            covers.Add(w); w.Closing += (_, e) => e.Cancel = locked && covers.Contains(w);
            w.Show(); SetWindowPos(new System.Windows.Interop.WindowInteropHelper(w).Handle, -1, r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top, 16); return true;
        }, 0);
    }
}
