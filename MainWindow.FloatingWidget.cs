using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using APISwitch.Dialogs;
using APISwitch.Models;
using APISwitch.Services;
using MediaColor = System.Windows.Media.Color;

namespace APISwitch;

public partial class MainWindow
{
    FloatingWidgetWindow? _floatingWidget;
    FileSystemWatcher? _agBrainWatcher;
    FileSystemWatcher? _agConvWatcher;
    FileSystemWatcher? _agHookTurnWatcher;
    FileSystemWatcher? _agHubStorageWatcher;
    System.Windows.Threading.DispatcherTimer? _agWidgetScanTimer;
    CancellationTokenSource? _agWatchDebounceCts;
    CancellationTokenSource? _agHubWatchDebounceCts;
    int _agQuickScanRunning;
    int _agActiveQuickPollRunning;
    int _widgetWatchdogTickCount;
    long _lastObservedWidgetTokens = -1;
    long _lastObservedWidgetRequests = -1;
    DateTime _lastActiveQuotaAutoPollUtc = DateTime.MinValue;
    DateTime _lastDueResetAutoPollUtc = DateTime.MinValue;
    DateTime _lastWidgetStatsFetchUtc = DateTime.MinValue;

    void InitFloatingWidget()
    {
        UpdateFloatingWidgetButtonVisual();
        if (App.IsHeadlessDiagnosticMode)
            return;

        InitAgBrainWatcher();
        InitAgConvWatcher();
        InitAgHookTurnWatcher();
        InitAgHubStorageWatcher();

        _agWidgetScanTimer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(5)
        };
        _agWidgetScanTimer.Tick += (_, _) =>
        {
            if (_agBrainWatcher == null) InitAgBrainWatcher();
            if (_agConvWatcher == null) InitAgConvWatcher();
            if (_agHookTurnWatcher == null) InitAgHookTurnWatcher();
            if (_agHubStorageWatcher == null) InitAgHubStorageWatcher();

            // 每 5 秒无感巡检：若设置中悬浮窗处于开启状态，自动修复因 Win+D、全屏切出、休眠唤醒或句柄异常导致的消失/置顶丢失
            if (AppSettingsService.Current.FloatingWidgetEnabled && !IsShuttingDownOrClosing)
            {
                EnsureFloatingWidgetShown();
                _floatingWidget?.EnsureAliveAndTopmost();
            }

            _widgetWatchdogTickCount++;
            if (_widgetWatchdogTickCount % 3 == 0 &&
                AppSettingsService.Current.FloatingWidgetEnabled &&
                _floatingWidget is { IsVisible: true })
            {
                _floatingWidget.RefreshLiveVisuals();
                _ = TriggerAntigravityQuickScanAsync();
                _ = PollDueExpiredQuotasIfAnyAsync();
            }
        };
        _agWidgetScanTimer.Start();

        if (AppSettingsService.Current.FloatingWidgetEnabled)
        {
            EnsureFloatingWidgetShown();
            _ = TriggerAntigravityQuickScanAsync();
        }
    }

    void InitAgBrainWatcher()
    {
        if (_agBrainWatcher != null) return;
        try
        {
            var brainDir = Path.Combine(ClaudeCli.HomeDir, ".gemini", "antigravity", "brain");
            if (!Directory.Exists(brainDir)) return;

            var watcher = new FileSystemWatcher(brainDir, "transcript.jsonl")
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName,
                EnableRaisingEvents = true
            };
            watcher.Changed += OnAgActivityFileChanged;
            watcher.Created += OnAgActivityFileChanged;
            _agBrainWatcher = watcher;
        }
        catch { }
    }

    void InitAgConvWatcher()
    {
        if (_agConvWatcher != null) return;
        try
        {
            var convDir = Path.Combine(ClaudeCli.HomeDir, ".gemini", "antigravity", "conversations");
            if (!Directory.Exists(convDir)) return;

            var watcher = new FileSystemWatcher(convDir, "*.pb")
            {
                IncludeSubdirectories = false,
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName,
                EnableRaisingEvents = true
            };
            watcher.Changed += OnAgActivityFileChanged;
            watcher.Created += OnAgActivityFileChanged;
            _agConvWatcher = watcher;
        }
        catch { }
    }

    void InitAgHookTurnWatcher()
    {
        if (_agHookTurnWatcher != null) return;
        try
        {
            var hookDir = Path.Combine(AgPaths.AppData, "APISwitch");
            if (!Directory.Exists(hookDir)) Directory.CreateDirectory(hookDir);

            var watcher = new FileSystemWatcher(hookDir, "ag_hook_turns.jsonl")
            {
                IncludeSubdirectories = false,
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName,
                EnableRaisingEvents = true
            };
            watcher.Changed += OnAgActivityFileChanged;
            watcher.Created += OnAgActivityFileChanged;
            _agHookTurnWatcher = watcher;
        }
        catch { }
    }

    void OnAgActivityFileChanged(object sender, FileSystemEventArgs e)
    {
        Dispatcher.BeginInvoke(() =>
        {
            _agWatchDebounceCts?.Cancel();
            _agWatchDebounceCts?.Dispose();
            var cts = new CancellationTokenSource();
            _agWatchDebounceCts = cts;
            _ = DebouncedAgQuickScanAsync(cts.Token);
        });
    }

    void InitAgHubStorageWatcher()
    {
        if (_agHubStorageWatcher != null) return;
        try
        {
            var hubDir = Path.GetDirectoryName(AgPaths.HubAppStoragePath);
            if (string.IsNullOrEmpty(hubDir) || !Directory.Exists(hubDir)) return;

            var watcher = new FileSystemWatcher(hubDir, "app_storage.json")
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName,
                EnableRaisingEvents = true
            };
            watcher.Changed += OnAgHubStorageChanged;
            watcher.Created += OnAgHubStorageChanged;
            watcher.Renamed += OnAgHubStorageChanged;
            _agHubStorageWatcher = watcher;
        }
        catch { }
    }

    void OnAgHubStorageChanged(object sender, FileSystemEventArgs e)
    {
        Dispatcher.BeginInvoke(() =>
        {
            _agHubWatchDebounceCts?.Cancel();
            _agHubWatchDebounceCts?.Dispose();
            var cts = new CancellationTokenSource();
            _agHubWatchDebounceCts = cts;
            _ = DebouncedAgHubAccountSyncAsync(cts.Token);
        });
    }

    async Task DebouncedAgHubAccountSyncAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(500, ct);
            if (ct.IsCancellationRequested) return;
            await Task.Run(() =>
            {
                var fastEmail = AgHookService.ReadCurrentAntigravityEmailFast();
                if (!string.IsNullOrEmpty(fastEmail))
                    UsageStorage.RecordAccountSession(fastEmail);
            }, ct);
            if (!ct.IsCancellationRequested)
                await RefreshAntigravityAsync();
        }
        catch (OperationCanceledException) { }
        catch { }
    }

    async Task DebouncedAgQuickScanAsync(CancellationToken ct)
    {
        try
        {
            int delayMs = (AppSettingsService.Current.FloatingWidgetEnabled && _floatingWidget is { IsVisible: true })
                ? 1500
                : 8000;
            await Task.Delay(delayMs, ct);
            if (!ct.IsCancellationRequested)
                await TriggerAntigravityQuickScanAsync();
        }
        catch (OperationCanceledException) { }
    }

    string? _lastWidgetStatsEmail;

    string? GetActiveAntigravityEmailForWidget()
    {
        var cur = _profiles.FirstOrDefault(p => p.IsCurrent);
        if (cur != null && !string.IsNullOrWhiteSpace(cur.Email))
            return cur.Email.Trim();
        var fast = AgHookService.ReadCurrentAntigravityEmailFast();
        return string.IsNullOrWhiteSpace(fast) ? null : fast.Trim();
    }

    void RefreshFloatingWidgetUsageStatsNow()
    {
        if (!AppSettingsService.Current.FloatingWidgetEnabled || _floatingWidget is not { IsVisible: true })
            return;
        string? activeEmail = GetActiveAntigravityEmailForWidget();
        _lastWidgetStatsEmail = activeEmail;
        _lastWidgetStatsFetchUtc = DateTime.UtcNow;
        _ = Task.Run(() =>
        {
            var stats = UsageStorage.GetAntigravityWidgetStats(activeEmail);
            Dispatcher.BeginInvoke(() => _floatingWidget?.UpdateUsageStats(stats));
        });
    }

    async Task TriggerAntigravityQuickScanAsync()
    {
        if (Interlocked.CompareExchange(ref _agQuickScanRunning, 1, 0) != 0) return;
        try
        {
            await Task.Run(() => UsageScanner.ScanAntigravityQuick());
            if (AppSettingsService.Current.FloatingWidgetEnabled && _floatingWidget is { IsVisible: true })
            {
                string? activeEmail = await Dispatcher.InvokeAsync(GetActiveAntigravityEmailForWidget);
                bool acctChanged = !string.Equals(activeEmail, _lastWidgetStatsEmail, StringComparison.OrdinalIgnoreCase);
                _lastWidgetStatsEmail = activeEmail;
                _lastWidgetStatsFetchUtc = DateTime.UtcNow;
                var stats = await Task.Run(() => UsageStorage.GetAntigravityWidgetStats(activeEmail));
                await Dispatcher.InvokeAsync(() => _floatingWidget?.UpdateUsageStats(stats));

                bool hasNewUsage = !acctChanged &&
                                   _lastObservedWidgetTokens >= 0 &&
                                   (stats.TodayTotalTokens > _lastObservedWidgetTokens ||
                                    stats.TodayRequests > _lastObservedWidgetRequests);
                _lastObservedWidgetTokens = stats.TodayTotalTokens;
                _lastObservedWidgetRequests = stats.TodayRequests;

                // 检测到当前对话产生新 Token 消耗时，按 18 秒最小节流立即拉取一次当前活跃账号的最新 Google 配额百分比，消除 2~3 分钟滞后
                if (hasNewUsage && (DateTime.UtcNow - _lastActiveQuotaAutoPollUtc).TotalSeconds >= 18)
                {
                    _ = PollActiveProfileQuotaForWidgetAsync();
                }
            }
        }
        catch { }
        finally
        {
            Interlocked.Exchange(ref _agQuickScanRunning, 0);
        }
    }

    async Task PollActiveProfileQuotaForWidgetAsync()
    {
        if (Interlocked.CompareExchange(ref _agActiveQuickPollRunning, 1, 0) != 0) return;
        try
        {
            var active = await Dispatcher.InvokeAsync(() =>
                _profiles.FirstOrDefault(p => p.IsCurrent) ?? _profiles.FirstOrDefault());
            if (active == null) return;

            _lastActiveQuotaAutoPollUtc = DateTime.UtcNow;
            var ok = await AgQuotaService.RefreshQuotaAsync(active);
            if (!ok) return;

            var snapProfiles = await Dispatcher.InvokeAsync(() => _profiles.ToList());
            await Task.Run(() => AgQuotaAnalyticsService.WarmAccountCapCache(snapProfiles));
            await Dispatcher.InvokeAsync(() =>
            {
                active.NotifyQuotaUiChanged();
                _floatingWidget?.UpdateProfiles(_profiles);
            });
        }
        catch { }
        finally
        {
            Interlocked.Exchange(ref _agActiveQuickPollRunning, 0);
        }
    }

    static bool IsResetTimeDue(double? frac, string? resetIso, DateTime nowUtc)
    {
        if (!frac.HasValue || frac.Value >= 0.999 || string.IsNullOrEmpty(resetIso)) return false;
        if (DateTime.TryParse(resetIso, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var dt))
        {
            return dt <= nowUtc && (nowUtc - dt).TotalHours <= 24;
        }
        return false;
    }

    async Task PollDueExpiredQuotasIfAnyAsync()
    {
        if ((DateTime.UtcNow - _lastDueResetAutoPollUtc).TotalSeconds < 25) return;
        var nowUtc = DateTime.UtcNow;
        var dueProfiles = _profiles.Where(p =>
            IsResetTimeDue(p.Quota5hFraction, p.Quota5hResetTime, nowUtc) ||
            IsResetTimeDue(p.QuotaWeeklyFraction, p.QuotaWeeklyResetTime, nowUtc) ||
            IsResetTimeDue(p.Quota3p5hFraction, p.Quota3p5hResetTime, nowUtc) ||
            IsResetTimeDue(p.Quota3pWeeklyFraction, p.Quota3pWeeklyResetTime, nowUtc)).ToList();

        if (dueProfiles.Count == 0) return;
        _lastDueResetAutoPollUtc = nowUtc;

        foreach (var p in dueProfiles)
        {
            try
            {
                if (await AgQuotaService.RefreshQuotaAsync(p))
                {
                    await Dispatcher.InvokeAsync(() =>
                    {
                        p.NotifyQuotaUiChanged();
                        _floatingWidget?.UpdateProfiles(_profiles);
                    });
                }
            }
            catch { }
        }
    }

    void EnsureFloatingWidgetShown()
    {
        if (IsShuttingDownOrClosing || App.IsHeadlessDiagnosticMode)
            return;

        if (_floatingWidget == null || _floatingWidget.IsHwndDestroyed)
        {
            _floatingWidget = new FloatingWidgetWindow(this);
        }

        _floatingWidget.SetExplicitlyHidden(false);
        _floatingWidget.UpdateProfiles(_profiles);
        if (!_floatingWidget.IsVisible)
        {
            _floatingWidget.Show();
            _floatingWidget.RestoreAfterShow();
        }
        else
        {
            _floatingWidget.EnsureAliveAndTopmost();
        }
    }

    void OnToggleFloatingWidgetClick(object sender, RoutedEventArgs e) => ToggleFloatingWidget();

    public void ToggleFloatingWidget() =>
        SetFloatingWidgetEnabled(!AppSettingsService.Current.FloatingWidgetEnabled, showToast: false);

    public void SetFloatingWidgetEnabled(bool enabled, bool showToast = false)
    {
        AppSettingsService.Current.FloatingWidgetEnabled = enabled;
        AppSettingsService.Save();

        if (enabled)
        {
            if (_agQuotaTimer != null && !_agQuotaTimer.IsEnabled)
                _agQuotaTimer.Start();
            EnsureFloatingWidgetShown();
            _ = TriggerAntigravityQuickScanAsync();
        }
        else
        {
            _floatingWidget?.PrepareForHide();
            _floatingWidget?.Hide();
            if (showToast && IsVisible)
                ShowToast(I18nService.T("Widget.HiddenToast"), isInfo: true);
        }

        UpdateFloatingWidgetButtonVisual();
    }

    void UpdateFloatingWidgetButtonVisual()
    {
        if (AgFloatingWidgetDot == null || AgFloatingWidgetBtn == null || AgFloatingWidgetBtnText == null) return;
        bool on = AppSettingsService.Current.FloatingWidgetEnabled;
        AgFloatingWidgetDot.Fill = new SolidColorBrush(on
            ? MediaColor.FromRgb(0x16, 0xA3, 0x4A)
            : MediaColor.FromRgb(0x94, 0xA3, 0xB8));
        AgFloatingWidgetBtn.Background = on
            ? new SolidColorBrush(MediaColor.FromRgb(0xEE, 0xF2, 0xFF))
            : System.Windows.Media.Brushes.White;
        AgFloatingWidgetBtn.BorderBrush = on
            ? new SolidColorBrush(MediaColor.FromRgb(0xA5, 0xB4, 0xFC))
            : new SolidColorBrush(MediaColor.FromRgb(0xCB, 0xD5, 0xE1));
        AgFloatingWidgetBtnText.Foreground = on
            ? new SolidColorBrush(MediaColor.FromRgb(0x43, 0x38, 0xCA))
            : (System.Windows.Media.Brush)FindResource("TextDimBrush");
        AgFloatingWidgetBtnText.Text = I18nService.T(on ? "Ag.WidgetBtnOn" : "Ag.WidgetBtnOff");
    }

    public async Task RefreshFromFloatingWidgetAsync()
    {
        _floatingWidget?.SetRefreshing(true);
        try
        {
            await Task.WhenAll(
                TriggerAntigravityQuickScanAsync(),
                RefreshAllAgQuotasAsync(silent: false));
        }
        finally
        {
            _floatingWidget?.SetRefreshing(false);
        }
    }

    public Task SwitchProfileFromWidgetAsync(Profile target) => SwitchToProfile(target);

    public void OpenAntigravityUsageMonitorFromWidget() =>
        UsageMonitorWindow.ShowOrActivate(this, focusAntigravityTab: true);

    void NotifyFloatingWidgetProfilesUpdated()
    {
        _floatingWidget?.UpdateProfiles(_profiles);
        if (AppSettingsService.Current.FloatingWidgetEnabled && _floatingWidget is { IsVisible: true })
        {
            var activeEmail = GetActiveAntigravityEmailForWidget();
            bool emailChanged = !string.Equals(activeEmail, _lastWidgetStatsEmail, StringComparison.OrdinalIgnoreCase);
            if (emailChanged || (DateTime.UtcNow - _lastWidgetStatsFetchUtc).TotalSeconds >= 5)
            {
                _lastWidgetStatsEmail = activeEmail;
                _lastWidgetStatsFetchUtc = DateTime.UtcNow;
                _ = Task.Run(() =>
                {
                    var stats = UsageStorage.GetAntigravityWidgetStats(activeEmail);
                    Dispatcher.BeginInvoke(() => _floatingWidget?.UpdateUsageStats(stats));
                });
            }
        }
    }

    void DisposeFloatingWidget()
    {
        try
        {
            _agWatchDebounceCts?.Cancel();
            _agWatchDebounceCts?.Dispose();
            _agWatchDebounceCts = null;
            _agHubWatchDebounceCts?.Cancel();
            _agHubWatchDebounceCts?.Dispose();
            _agHubWatchDebounceCts = null;
        }
        catch { }

        try
        {
            _agBrainWatcher?.Dispose();
            _agBrainWatcher = null;
            _agConvWatcher?.Dispose();
            _agConvWatcher = null;
            _agHookTurnWatcher?.Dispose();
            _agHookTurnWatcher = null;
            _agHubStorageWatcher?.Dispose();
            _agHubStorageWatcher = null;
        }
        catch { }

        try
        {
            _agWidgetScanTimer?.Stop();
            _agWidgetScanTimer = null;
        }
        catch { }

        try
        {
            _floatingWidget?.ForceClose();
            _floatingWidget = null;
        }
        catch { }
    }
}
