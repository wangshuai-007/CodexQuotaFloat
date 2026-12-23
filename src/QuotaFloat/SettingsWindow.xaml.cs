using System.Windows;
using System.Windows.Controls;
using QuotaFloat.Core;

namespace QuotaFloat;

/// <summary>本地设置；真实管理密钥仅保留在会话内存。</summary>
public partial class SettingsWindow : Window
{
    private void KeeperProjectNavigate(object sender, System.Windows.Navigation.RequestNavigateEventArgs e)
    {
        e.Handled = true;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://github.com/Willxup/cpa-usage-keeper")
                { UseShellExecute = true });
        }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException)
        { ValidationError.Text = "无法打开默认浏览器，请访问 https://github.com/Willxup/cpa-usage-keeper"; }
    }

    public AppSettings Result { get; private set; }
    public string ManagementKey { get; private set; }

    public SettingsWindow(AppSettings current, string managementKey)
    {
        Result = current;
        ManagementKey = current.UseLocalAuth && !current.UseDemo ? managementKey :
            string.IsNullOrWhiteSpace(managementKey) ? ManagementKeyResolver.Read() : managementKey;
        InitializeComponent();
        Icon = (System.Windows.Media.ImageSource)FindResource("AppIcon");
        TopmostOption.IsChecked = current.AlwaysOnTop;
        DockOption.IsChecked = current.DockToEdge;
        MotionOption.IsChecked = current.ReducedMotion;
        FollowCodexOption.IsChecked = current.FollowCodex;
        QuotaDisplayOption.SelectedIndex = Enum.IsDefined(current.QuotaDisplay) ? (int)current.QuotaDisplay : 0;
        DemoCountOption.Text = current.DemoCount.ToString();
        UrlOption.Text = current.ManagementUrl;
        FastTimerOption.IsChecked = current.FastAutoOffAt.HasValue;
        var scheduled = current.FastAutoOffAt?.LocalDateTime ?? DateTime.Now.AddHours(1);
        FastDateOption.SelectedDate = scheduled.Date;
        FastHourOption.ItemsSource = Enumerable.Range(0, 24).Select(n => n.ToString("D2")).ToArray();
        FastMinuteOption.ItemsSource = Enumerable.Range(0, 60).Select(n => n.ToString("D2")).ToArray();
        FastHourOption.SelectedIndex = scheduled.Hour;
        FastMinuteOption.SelectedIndex = scheduled.Minute;
        UrlOption.TextChanged += (_, _) =>
        {
            if (UrlOption.Text.Trim().TrimEnd('/') != current.ManagementUrl.TrimEnd('/')) FastTimerOption.IsChecked = false;
            UpdateFastSection();
        };
        KeyOption.Password = ManagementKey;
        IntervalOption.Text = current.RefreshSeconds.ToString();
        TrafficUrlOption.Text = current.TrafficSnapshotUrl;
        KeeperUrlOption.Text = current.KeeperUrl;
        KeeperPasswordOption.Password = string.IsNullOrEmpty(current.KeeperPassword) ? KeeperPasswordEnvironment.Read() : current.KeeperPassword;
        KeeperHttpOption.IsChecked = current.AllowKeeperLanHttp;
        KeeperOption.IsChecked = current.UseKeeper;
        LocalAuthOption.Text = current.LocalAuthPath;
        try { DefaultAuthLabel.Text = "自动：已安装的Codex CLI；无CLI时读取 " + LocalCodexAuth.ResolvePath(null); }
        catch (ArgumentException) { DefaultAuthLabel.Text = "默认CODEX_HOME路径无效，请手动选择认证文件。"; }
        SourceOption.SelectedIndex = current.UseDemo ? 0 : current.UseLocalAuth ? 2 : 1;
        InitializeHookStatus();
    }

    private void SourceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (UrlOption is null) return;
        var real = SourceOption.SelectedIndex == 1;
        if (real && string.IsNullOrWhiteSpace(KeyOption.Password)) KeyOption.Password = ManagementKeyResolver.Read();
        var local = SourceOption.SelectedIndex == 2;
        LocalAuthSection.Visibility = local ? Visibility.Visible : Visibility.Collapsed;
        DemoSection.Visibility = SourceOption.SelectedIndex == 0 ? Visibility.Visible : Visibility.Collapsed;
        CpaSection.Visibility = local ? Visibility.Collapsed : Visibility.Visible;
        UpdateFastSection();
        TrafficSection.Visibility = SourceOption.SelectedIndex == 0 ? Visibility.Collapsed : Visibility.Visible;
        UrlOption.IsEnabled = real;
        KeyOption.IsEnabled = real;
        TrafficUrlOption.IsEnabled = real;
        DemoCountOption.IsEnabled = SourceOption.SelectedIndex == 0;
        UpdateTrafficOptions();
    }

    private void UpdateFastSection() => FastSection.Visibility = SourceOption.SelectedIndex == 1 &&
        UrlOption.Text.Trim().TrimEnd('/').EndsWith("/v8/management", StringComparison.OrdinalIgnoreCase)
        ? Visibility.Visible : Visibility.Collapsed;

    private void KeeperChanged(object sender, RoutedEventArgs e) => UpdateTrafficOptions();

    private void UpdateTrafficOptions()
    {
        if (KeeperSection is null || SnapshotSection is null || SourceOption is null) return;
        var keeper = KeeperOption.IsChecked == true;
        KeeperSection.Visibility = keeper ? Visibility.Visible : Visibility.Collapsed;
        SnapshotSection.Visibility = !keeper && SourceOption.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void BrowseAuthClicked(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = "选择本地Codex认证文件",
            Filter = "JSON认证文件 (*.json)|*.json", CheckFileExists = true, Multiselect = false };
        if (dialog.ShowDialog(this) == true) LocalAuthOption.Text = dialog.FileName;
    }

    internal bool TryFastDeadline(DateTimeOffset now, out DateTimeOffset? deadline)
    {
        deadline = null;
        if (FastTimerOption.IsChecked != true) return true;
        if (FastDateOption.SelectedDate is not { } date || FastHourOption.SelectedIndex < 0 ||
            FastMinuteOption.SelectedIndex < 0) return false;
        var local = DateTime.SpecifyKind(date.Date, DateTimeKind.Unspecified)
            .AddHours(FastHourOption.SelectedIndex).AddMinutes(FastMinuteOption.SelectedIndex);
        if (TimeZoneInfo.Local.IsInvalidTime(local)) return false;
        deadline = new DateTimeOffset(local);
        return deadline > now;
    }

    private async void SaveClicked(object sender, RoutedEventArgs e)
    {
        var count = Result.DemoCount;
        if (SourceOption.SelectedIndex == 0 && (!int.TryParse(DemoCountOption.Text, out count) || count is < 0 or > 100))
        { ValidationError.Text = "演示账号数量须为 0–100 的整数。"; DemoCountOption.Focus(); return; }
        if (!int.TryParse(IntervalOption.Text, out var interval) || !RefreshInterval.IsValid(interval))
        { ValidationError.Text = "刷新间隔须为 5–3600 秒的整数。"; IntervalOption.Focus(); return; }
        var demo = SourceOption.SelectedIndex == 0;
        var local = SourceOption.SelectedIndex == 2;
        var keeper = KeeperOption.IsChecked == true;
        if (!demo && keeper)
        {
            try { KeeperUrl.Validate(KeeperUrlOption.Text, KeeperHttpOption.IsChecked == true); }
            catch (ArgumentException error) { ValidationError.Text = error.Message; KeeperUrlOption.Focus(); return; }
        }
        if (local)
        {
            try { LocalCodexAuth.ResolvePath(LocalAuthOption.Text); }
            catch (ArgumentException) { ValidationError.Text = "请输入本机认证文件的完整路径，或留空使用默认位置。"; LocalAuthOption.Focus(); return; }
        }
        if (!demo && !local)
        {
            if (!ValidateCpa(keeper)) return;
        }
        var url = UrlOption.Text.Trim().TrimEnd('/');
        var deadline = url == Result.ManagementUrl.TrimEnd('/') ? Result.FastAutoOffAt : null;
        if (FastSection.Visibility == Visibility.Visible && !TryFastDeadline(DateTimeOffset.Now, out deadline))
        { ValidationError.Text = "请选择晚于当前时间的有效日期和时刻，或取消定时关闭。"; FastDateOption.Focus(); return; }
        var next = new AppSettings
        {
            UseDemo = demo, UseLocalAuth = local, LocalAuthPath = LocalAuthOption.Text.Trim(),
            AlwaysOnTop = TopmostOption.IsChecked == true,
            FollowCodex = FollowCodexOption.IsChecked == true,
            FollowOffsetX = Result.FollowOffsetX, FollowOffsetY = Result.FollowOffsetY,
            DockToEdge = DockOption.IsChecked == true, ReducedMotion = MotionOption.IsChecked == true,
            QuotaDisplay = (QuotaDisplayMode)Math.Clamp(QuotaDisplayOption.SelectedIndex, 0, 2),
            DemoCount = count, RefreshSeconds = interval, ManagementUrl = url,
            FastAutoOffAt = deadline,
            TrafficSnapshotUrl = TrafficUrlOption.Text.Trim(), AccountOrder = Result.AccountOrder.ToList(),
            SortAccountsByCpaPriority = Result.SortAccountsByCpaPriority,
            QuotaExclusions = Result.QuotaExclusions,
            UseKeeper = keeper, KeeperUrl = KeeperUrlOption.Text.Trim(), KeeperPassword = KeeperPasswordOption.Password,
            AllowKeeperLanHttp = KeeperHttpOption.IsChecked == true,
            Left = Result.Left, Top = Result.Top
        };
        settingsSaving = true;
        IsEnabled = false;
        try { if (!await SaveOptionsAsync(next)) return; }
        finally { IsEnabled = true; settingsSaving = false; }
        Result = next;
        ManagementKey = KeyOption.Password;
        DialogResult = true;
    }

    private async Task<bool> SaveOptionsAsync(AppSettings next)
    {
        bool hookChanged;
        try { hookChanged = FollowStartupIntegration.Apply(next.FollowCodex); }
        catch (Exception error) when (FollowStartupIntegration.IsConfigurationError(error))
        { ValidationError.Text = "无法更新 Codex 的 hooks.json；请检查JSON格式及目录权限。设置未保存，其他钩子保持不变。"; return false; }
        try { SettingsStore.Save(next); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            try { if (hookChanged) FollowStartupIntegration.Apply(Result.FollowCodex); }
            catch (Exception rollback) when (FollowStartupIntegration.IsConfigurationError(rollback))
            { ValidationError.Text = "设置保存失败，启动钩子也未能恢复；请检查 settings.json 和 hooks.json 权限。"; return false; }
            ValidationError.Text = "无法保存本地设置，请检查 settings.json 的目录权限。"; return false;
        }
        if (next.FollowCodex)
        {
            var status = await RefreshHookStatusAsync();
            if (status is { Ready: false })
                MessageBox.Show(this, status.Message, "Codex 会话启动检查",
                    MessageBoxButton.OK, status.Ready ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }
        return true;
    }

    private bool ValidateCpa(bool keeper)
    {
        try { CpaQuotaSource.ValidateUrl(UrlOption.Text); }
        catch (ArgumentException error) { ValidationError.Text = error.Message; UrlOption.Focus(); return false; }
        if (!keeper && !string.IsNullOrWhiteSpace(TrafficUrlOption.Text))
        {
            try { CpaTrafficSource.ResolveUrl(UrlOption.Text, TrafficUrlOption.Text); }
            catch (ArgumentException error) { ValidationError.Text = error.Message; TrafficUrlOption.Focus(); return false; }
        }
        if (!string.IsNullOrWhiteSpace(KeyOption.Password)) return true;
        ValidationError.Text = "请输入 CPA 管理密钥，或取消并设置环境变量后重新启动。";
        KeyOption.Focus(); return false;
    }
}
