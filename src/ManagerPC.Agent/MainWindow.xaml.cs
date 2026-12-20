using System.Windows;
using ManagerPC.Core;

namespace ManagerPC.Agent;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Loaded += async (_, _) => await RefreshAsync();
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();

    private async Task RefreshAsync()
    {
        StatusText.Text = "서비스 연결 확인 중...";
        var status = await StatusClient.GetAsync(SimulationProtocol.PipeName, TimeSpan.FromSeconds(1));
        StatusText.Text = status.Connection == ConnectionState.Connected
            ? "모의 서비스 연결됨 · 승인 대기"
            : "모의 서비스에 연결되지 않았습니다.";
    }
}
