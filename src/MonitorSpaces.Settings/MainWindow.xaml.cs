using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Navigation;
using System.Windows.Threading;
using MonitorSpaces.Core;
using MonitorSpaces.Windows;

namespace MonitorSpaces.Settings;

public partial class MainWindow : Window
{
    private static readonly IReadOnlyDictionary<string, string> ShortcutLabels =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [MonitorSpacesShortcutActions.PreviousWorkspace] = "Previous workspace under pointer",
            [MonitorSpacesShortcutActions.NextWorkspace] = "Next workspace under pointer",
            [MonitorSpacesShortcutActions.Workspace1] = "Switch directly to workspace 1",
            [MonitorSpacesShortcutActions.Workspace2] = "Switch directly to workspace 2",
            [MonitorSpacesShortcutActions.Workspace3] = "Switch directly to workspace 3",
            [MonitorSpacesShortcutActions.Workspace4] = "Switch directly to workspace 4",
            [MonitorSpacesShortcutActions.MoveWindowPrevious] = "Move foreground window to previous workspace",
            [MonitorSpacesShortcutActions.MoveWindowNext] = "Move foreground window to next workspace",
        };

    private readonly SettingsLaunchOptions _options;
    private readonly DispatcherTimer _saveTimer;
    private readonly RuntimeStateWatcher _runtimeStateWatcher;
    private readonly Dictionary<string, TextBox> _shortcutEditors = new(StringComparer.Ordinal);
    private readonly Dictionary<(string MonitorId, int Workspace), TextBox> _workspaceEditors = [];
    private MonitorSpacesSettings _settings = new();
    private bool _loading = true;
    private bool _restartRequired;
    private readonly bool _storeFeaturesAvailable = StartupRegistration.IsPackaged;
    private nint _nativeWindow;
    private HwndSource? _windowSource;
    private int _stateRefreshPending;

    internal event EventHandler? InitializationCompleted;

    internal MainWindow(SettingsLaunchOptions options)
    {
        _options = options;
        InitializeComponent();
        if (!_storeFeaturesAvailable)
        {
            LicenseNav.Visibility = Visibility.Collapsed;
            LicensePage.Visibility = Visibility.Collapsed;
        }

        _saveTimer = new(TimeSpan.FromMilliseconds(450), DispatcherPriority.Background, SaveTimer_Tick, Dispatcher)
        {
            IsEnabled = false,
        };
        _runtimeStateWatcher = new(_options.RuntimeStatePath, _options.EnginePath);
        _runtimeStateWatcher.StateChanged += RuntimeStateWatcher_StateChanged;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _nativeWindow = new WindowInteropHelper(this).Handle;
        if (!NativeWindowApi.MarkInfrastructureWindow(_nativeWindow))
        {
            throw new InvalidOperationException(
                "MonitorSpaces could not protect the Settings window from workspace management.");
        }

        _windowSource = HwndSource.FromHwnd(_nativeWindow);
        _windowSource?.AddHook(WindowMessageHook);
    }

    protected override void OnClosed(EventArgs e)
    {
        _runtimeStateWatcher.StateChanged -= RuntimeStateWatcher_StateChanged;
        _runtimeStateWatcher.Dispose();
        _windowSource?.RemoveHook(WindowMessageHook);
        _windowSource = null;
        NativeWindowApi.UnmarkInfrastructureWindow(_nativeWindow);
        base.OnClosed(e);
    }

    private nint WindowMessageHook(nint window, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (unchecked((uint)message) != SettingsPageMessaging.Message)
        {
            return 0;
        }

        SelectInitialPage(SettingsPageMessaging.GetPage(unchecked((nuint)wParam.ToInt64())));
        handled = true;
        return 0;
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        var load = MonitorSpacesSettingsStore.Load(_options.SettingsPath);
        _settings = load.Settings;
        _settings.Normalize();

        for (var count = 2; count <= 8; count++)
        {
            WorkspaceCountCombo.Items.Add(count);
        }

        WorkspaceCountCombo.SelectedItem = _settings.WorkspaceCount;
        IndicatorToggle.IsChecked = _settings.ShowWorkspaceIndicator;
        var startup = await StartupRegistration.GetStateAsync();
        StartWithWindowsToggle.IsChecked = startup.Enabled;
        StartWithWindowsToggle.ToolTip = startup.UserDisabled
            ? "Windows has disabled this app in Startup apps. Re-enable it there before turning this on."
            : null;
        _settings.StartWithWindows = startup.Enabled;
        LaunchBehaviorCombo.SelectedIndex = _settings.OpenSettingsOnLaunch ? 1 : 0;
        ThemeCombo.SelectedIndex = _settings.Theme switch { "Light" => 1, "Dark" => 2, _ => 0 };
        ThemeManager.Apply(this, _settings.Theme);

        RefreshOverviewState();
        PopulateMonitors();
        PopulateShortcuts();
        LicenseNav.Visibility = _storeFeaturesAvailable ? Visibility.Visible : Visibility.Collapsed;
        if (_storeFeaturesAvailable)
        {
            await PopulateLicenseAsync();
        }
        VersionText.Text = $"Version {GetProductVersion()}";
        SaveStatusText.Text = load.Warning ?? "Settings are saved automatically";
        SaveStatusText.Foreground = load.Warning is null
            ? (System.Windows.Media.Brush)FindResource("SecondaryTextBrush")
            : (System.Windows.Media.Brush)FindResource("WarningBrush");

        OnboardingOverlay.Visibility = _options.ShowOnboarding || !_settings.FirstRunCompleted
            ? Visibility.Visible
            : Visibility.Collapsed;
        if (OnboardingOverlay.Visibility != Visibility.Visible)
        {
            SelectInitialPage(_options.InitialPage);
        }

        _loading = false;
        if (_options.SmokeTest && !_storeFeaturesAvailable &&
            (LicenseNav.Visibility != Visibility.Collapsed || LicensePage.Visibility != Visibility.Collapsed))
        {
            throw new InvalidOperationException(
                "Standalone Settings exposed Microsoft Store licensing controls.");
        }

        InitializationCompleted?.Invoke(this, EventArgs.Empty);
    }

    private void SelectInitialPage(string? page)
    {
        var navigation = page switch
        {
            "Overview" => OverviewNav,
            "Workspaces" => WorkspacesNav,
            "Shortcuts" => ShortcutsNav,
            "License" when _storeFeaturesAvailable => LicenseNav,
            "About" => AboutNav,
            "General" => GeneralNav,
            _ => OverviewNav,
        };
        navigation.IsChecked = true;
    }

    private void RuntimeStateWatcher_StateChanged(object? sender, EventArgs e)
    {
        if (Interlocked.Exchange(ref _stateRefreshPending, 1) != 0)
        {
            return;
        }

        _ = Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            Interlocked.Exchange(ref _stateRefreshPending, 0);
            RefreshOverviewState();
        });
    }

    private void RefreshOverviewState()
    {
        OverviewMonitorCardsPanel.Children.Clear();
        var state = _runtimeStateWatcher.LoadCurrent();
        if (state is null)
        {
            ShowOverviewStatus(
                "MonitorSpaces is not running. Start the app to view and switch workspaces.",
                warning: true);
            OverviewMonitorCardsPanel.Children.Add(CreateEmptyState(
                "Workspace controls become available when the notification-area app is running."));
            return;
        }

        if (state.Monitors.Count == 0)
        {
            ShowOverviewStatus("Windows did not report any connected displays.", warning: true);
            return;
        }

        OverviewStatusCard.Visibility = Visibility.Collapsed;
        var primary = state.Monitors.FirstOrDefault(monitor => monitor.IsPrimary) ?? state.Monitors[0];
        foreach (var monitor in state.Monitors
                     .OrderByDescending(monitor => monitor.IsPrimary)
                     .ThenBy(monitor => monitor.Left)
                     .ThenBy(monitor => monitor.Top))
        {
            OverviewMonitorCardsPanel.Children.Add(CreateOverviewMonitorCard(monitor, primary));
        }
    }

    private Border CreateOverviewMonitorCard(MonitorRuntimeState monitor, MonitorRuntimeState primary)
    {
        var card = new Border { Style = (Style)FindResource("CardStyle"), Padding = new Thickness(22) };
        var content = new StackPanel();
        var header = new Grid { Margin = new Thickness(0, 0, 0, 18) };
        header.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var displayIcon = new Border
        {
            Width = 46,
            Height = 38,
            CornerRadius = new(7),
            Background = (System.Windows.Media.Brush)FindResource("SelectedBackgroundBrush"),
            Child = new TextBlock
            {
                FontFamily = new("Segoe Fluent Icons"),
                Text = "\uE7F4",
                FontSize = 18,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        header.Children.Add(displayIcon);

        var title = new StackPanel { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        title.Children.Add(new TextBlock
        {
            Text = GetFriendlyMonitorName(monitor.DisplayName),
            FontWeight = FontWeights.SemiBold,
            FontSize = 17,
        });
        title.Children.Add(new TextBlock
        {
            Text = GetMonitorDescription(monitor, primary),
            Foreground = (System.Windows.Media.Brush)FindResource("SecondaryTextBrush"),
            FontSize = 12,
            Margin = new Thickness(0, 3, 0, 0),
        });
        Grid.SetColumn(title, 1);
        header.Children.Add(title);

        var badge = new Border
        {
            CornerRadius = new(10),
            Background = (System.Windows.Media.Brush)FindResource("SelectedBackgroundBrush"),
            Padding = new Thickness(10, 5, 10, 5),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = $"Workspace {monitor.ActiveWorkspace}",
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
            },
        };
        Grid.SetColumn(badge, 2);
        header.Children.Add(badge);
        content.Children.Add(header);

        var workspaces = new WrapPanel();
        for (var index = 0; index < monitor.WorkspaceNames.Count; index++)
        {
            var workspace = index + 1;
            var name = string.IsNullOrWhiteSpace(monitor.WorkspaceNames[index])
                ? $"Workspace {workspace}"
                : monitor.WorkspaceNames[index];
            var active = workspace == monitor.ActiveWorkspace;
            var label = new StackPanel();
            var nameText = new TextBlock
            {
                Text = name,
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            var detailText = new TextBlock
            {
                Text = active ? "Active workspace" : $"Workspace {workspace}",
                FontSize = 11,
                Margin = new Thickness(0, 4, 0, 0),
            };
            if (active)
            {
                nameText.Foreground = System.Windows.Media.Brushes.White;
                detailText.Foreground = new System.Windows.Media.SolidColorBrush(
                    System.Windows.Media.Color.FromRgb(231, 226, 255));
            }
            else
            {
                detailText.Foreground = (System.Windows.Media.Brush)FindResource("SecondaryTextBrush");
            }

            label.Children.Add(nameText);
            label.Children.Add(detailText);
            var button = new Button
            {
                Style = (Style)FindResource("WorkspaceTileStyle"),
                Content = label,
                Tag = active ? "Active" : "Inactive",
                ToolTip = active ? $"{name} is active" : $"Switch to {name}",
            };
            AutomationProperties.SetName(button,
                $"{GetFriendlyMonitorName(monitor.DisplayName)}, {name}{(active ? ", active" : string.Empty)}");
            button.Click += async (_, _) => await SwitchFromOverviewAsync(monitor, workspace, active);
            workspaces.Children.Add(button);
        }

        content.Children.Add(workspaces);
        card.Child = content;
        return card;
    }

    private async Task SwitchFromOverviewAsync(MonitorRuntimeState monitor, int workspace, bool alreadyActive)
    {
        if (alreadyActive)
        {
            return;
        }

        ShowOverviewStatus($"Switching {GetFriendlyMonitorName(monitor.DisplayName)}…", warning: false);
        try
        {
            await WorkspaceControlClient.SwitchWorkspaceAsync(
                _options.ControlPipeName,
                monitor.MonitorId,
                workspace);
        }
        catch (Exception exception) when (exception is IOException or TimeoutException or OperationCanceledException)
        {
            ShowOverviewStatus(
                $"Couldn’t reach MonitorSpaces. Make sure the notification-area app is running. {exception.Message}",
                warning: true);
        }
    }

    private void ShowOverviewStatus(string message, bool warning)
    {
        OverviewStatusCard.Visibility = Visibility.Visible;
        OverviewStatusText.Text = message;
        OverviewStatusIcon.Text = warning ? "\uE7BA" : "\uE895";
        OverviewStatusText.Foreground = (System.Windows.Media.Brush)FindResource(
            warning ? "WarningBrush" : "SecondaryTextBrush");
    }

    private static string GetFriendlyMonitorName(string displayName) =>
        displayName.EndsWith(" — Generic PnP Monitor", StringComparison.OrdinalIgnoreCase)
            ? displayName[..^" — Generic PnP Monitor".Length]
            : displayName;

    private static string GetMonitorDescription(MonitorRuntimeState monitor, MonitorRuntimeState primary)
    {
        var width = Math.Max(0, monitor.Right - monitor.Left);
        var height = Math.Max(0, monitor.Bottom - monitor.Top);
        var resolution = width > 0 && height > 0 ? $"{width} × {height}" : "Resolution unavailable";
        if (monitor.IsPrimary)
        {
            return $"Primary display  •  {resolution}";
        }

        var horizontal = ((monitor.Left + monitor.Right) - (primary.Left + primary.Right)) / 2;
        var vertical = ((monitor.Top + monitor.Bottom) - (primary.Top + primary.Bottom)) / 2;
        var relation = Math.Abs(horizontal) >= Math.Abs(vertical)
            ? horizontal < 0 ? "Left of primary" : "Right of primary"
            : vertical < 0 ? "Above primary" : "Below primary";
        return $"{relation}  •  {resolution}";
    }

    private void OverviewRefresh_Click(object sender, RoutedEventArgs e) => RefreshOverviewState();

    private void PopulateMonitors()
    {
        MonitorCardsPanel.Children.Clear();
        _workspaceEditors.Clear();
        try
        {
            var monitors = new MonitorDiscovery().Refresh();
            foreach (var monitor in monitors)
            {
                var preference = _settings.Monitors.FirstOrDefault(candidate =>
                    candidate.MonitorId.Equals(monitor.Id.Value, StringComparison.Ordinal));
                if (preference is null)
                {
                    preference = new()
                    {
                        MonitorId = monitor.Id.Value,
                        DisplayName = monitor.DisplayName,
                    };
                    _settings.Monitors.Add(preference);
                }

                preference.DisplayName = monitor.DisplayName;
                while (preference.WorkspaceNames.Count < _settings.WorkspaceCount)
                {
                    preference.WorkspaceNames.Add($"Workspace {preference.WorkspaceNames.Count + 1}");
                }

                MonitorCardsPanel.Children.Add(CreateMonitorCard(monitor, preference));
            }

            if (monitors.Count == 0)
            {
                MonitorCardsPanel.Children.Add(CreateEmptyState("No connected monitors were reported by Windows."));
            }
        }
        catch (Exception exception)
        {
            MonitorCardsPanel.Children.Add(CreateEmptyState($"Monitor details are temporarily unavailable. {exception.Message}"));
        }
    }

    private Border CreateMonitorCard(PhysicalMonitor monitor, MonitorWorkspacePreference preference)
    {
        var card = new Border { Style = (Style)FindResource("CardStyle") };
        var content = new StackPanel();
        var header = new Grid { Margin = new Thickness(0, 0, 0, 16) };
        header.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var icon = new Border
        {
            Width = 42,
            Height = 32,
            CornerRadius = new(5),
            BorderThickness = new(2),
            BorderBrush = (System.Windows.Media.Brush)FindResource("AccentBrush"),
            Child = new TextBlock
            {
                Text = "▦",
                FontSize = 16,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        header.Children.Add(icon);
        var title = new StackPanel { Margin = new(13, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        title.Children.Add(new TextBlock { Text = monitor.DisplayName, FontWeight = FontWeights.SemiBold, FontSize = 16 });
        title.Children.Add(new TextBlock
        {
            Text = $"{monitor.Bounds.Right - monitor.Bounds.Left} × {monitor.Bounds.Bottom - monitor.Bounds.Top}" +
                   (monitor.IsPrimary ? "  •  Primary" : string.Empty),
            Foreground = (System.Windows.Media.Brush)FindResource("SecondaryTextBrush"),
            FontSize = 12,
        });
        Grid.SetColumn(title, 1);
        header.Children.Add(title);
        var countBadge = new Border
        {
            CornerRadius = new(10),
            Background = (System.Windows.Media.Brush)FindResource("SelectedBackgroundBrush"),
            Padding = new(10, 5, 10, 5),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = $"{_settings.WorkspaceCount} workspaces", FontSize = 12 },
        };
        Grid.SetColumn(countBadge, 2);
        header.Children.Add(countBadge);
        content.Children.Add(header);

        var names = new Grid();
        names.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        names.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        for (var workspace = 1; workspace <= _settings.WorkspaceCount; workspace++)
        {
            var panel = new StackPanel { Margin = new(workspace % 2 == 1 ? 0 : 8, 0, workspace % 2 == 1 ? 8 : 0, 12) };
            panel.Children.Add(new TextBlock
            {
                Text = $"Workspace {workspace}",
                Margin = new(0, 0, 0, 5),
                Foreground = (System.Windows.Media.Brush)FindResource("SecondaryTextBrush"),
                FontSize = 12,
            });
            var editor = new TextBox
            {
                Text = preference.WorkspaceNames[workspace - 1],
                MaxLength = 40,
            };
            AutomationProperties.SetName(editor, $"{monitor.DisplayName} workspace {workspace} name");
            editor.TextChanged += SettingChanged;
            panel.Children.Add(editor);
            var row = (workspace - 1) / 2;
            while (names.RowDefinitions.Count <= row)
            {
                names.RowDefinitions.Add(new() { Height = GridLength.Auto });
            }

            Grid.SetRow(panel, row);
            Grid.SetColumn(panel, (workspace - 1) % 2);
            names.Children.Add(panel);
            _workspaceEditors[(monitor.Id.Value, workspace)] = editor;
        }

        content.Children.Add(names);
        card.Child = content;
        return card;
    }

    private Border CreateEmptyState(string message) => new()
    {
        Style = (Style)FindResource("CardStyle"),
        Child = new TextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap,
            Foreground = (System.Windows.Media.Brush)FindResource("SecondaryTextBrush"),
        },
    };

    private void PopulateShortcuts()
    {
        ShortcutRowsPanel.Children.Clear();
        _shortcutEditors.Clear();
        var defaults = MonitorSpacesShortcutActions.CreateDefaults();
        for (var index = 0; index < defaults.Count; index++)
        {
            var binding = defaults[index];
            var row = new Grid { Margin = new(0, index == 0 ? 0 : 9, 0, index == defaults.Count - 1 ? 0 : 9) };
            row.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            var label = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            label.Children.Add(new TextBlock { Text = ShortcutLabels[binding.Action], FontWeight = FontWeights.SemiBold });
            label.Children.Add(new TextBlock
            {
                Text = binding.Action.StartsWith("MoveWindow", StringComparison.Ordinal) ? "Moves the active window" : "Uses the monitor under the pointer",
                Foreground = (System.Windows.Media.Brush)FindResource("SecondaryTextBrush"),
                FontSize = 12,
                Margin = new(0, 2, 20, 0),
            });
            row.Children.Add(label);
            var editor = new TextBox
            {
                Width = 230,
                Text = _settings.GetShortcut(binding.Action),
                HorizontalContentAlignment = HorizontalAlignment.Center,
                FontWeight = FontWeights.SemiBold,
            };
            AutomationProperties.SetName(editor, ShortcutLabels[binding.Action]);
            editor.TextChanged += ShortcutEditor_TextChanged;
            editor.LostKeyboardFocus += ShortcutEditor_LostKeyboardFocus;
            Grid.SetColumn(editor, 1);
            row.Children.Add(editor);
            ShortcutRowsPanel.Children.Add(row);
            if (index < defaults.Count - 1)
            {
                var separator = new Border
                {
                    Height = 1,
                    Background = (System.Windows.Media.Brush)FindResource("CardBorderBrush"),
                };
                ShortcutRowsPanel.Children.Add(separator);
            }

            _shortcutEditors[binding.Action] = editor;
        }
    }

    private async Task PopulateLicenseAsync()
    {
        var license = await StoreLicenseService.GetCurrentAsync(_settings);
        if (license.State == ProductLicenseState.Purchased)
        {
            TrialStatusText.Text = "Purchased";
            TrialDetailText.Text = license.IsStoreManaged
                ? "Your Microsoft Store license is active on this device."
                : "Purchased-state preview. The Store license is authoritative in the packaged release.";
            PurchaseButton.Content = "Product and support";
            return;
        }

        if (license.State == ProductLicenseState.Development)
        {
            TrialStatusText.Text = "Development build";
            TrialDetailText.Text = "Microsoft Store licensing becomes authoritative when this package is associated with its Partner Center identity.";
            PurchaseButton.Content = "MonitorSpaces website";
            return;
        }

        TrialStatusText.Text = license.State == ProductLicenseState.ExpiredTrial
            ? "Trial ended"
            : $"{license.DaysRemaining} days left in your trial";
        TrialDetailText.Text = license.State == ProductLicenseState.ExpiredTrial
            ? "Purchase MonitorSpaces to continue after the 15-day full-feature Store trial. Development builds remain enabled for validation."
            : "All features are available during the 15-day trial. Your workspace configuration stays on this PC.";
    }

    private void Navigation_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Tag: string page })
        {
            return;
        }

        GeneralPage.Visibility = page == "General" ? Visibility.Visible : Visibility.Collapsed;
        OverviewPage.Visibility = page == "Overview" ? Visibility.Visible : Visibility.Collapsed;
        WorkspacesPage.Visibility = page == "Workspaces" ? Visibility.Visible : Visibility.Collapsed;
        ShortcutsPage.Visibility = page == "Shortcuts" ? Visibility.Visible : Visibility.Collapsed;
        LicensePage.Visibility = _storeFeaturesAvailable && page == "License"
            ? Visibility.Visible
            : Visibility.Collapsed;
        AboutPage.Visibility = page == "About" ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SettingChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) { return; }
        var restart = sender is TextBox or CheckBox { Name: "IndicatorToggle" } ||
                      sender is ComboBox combo && combo == WorkspaceCountCombo;
        if (restart)
        {
            _settings.WorkspaceCount = WorkspaceCountCombo.SelectedItem is int count ? count : 4;
            _loading = true;
            PopulateMonitors();
            _loading = false;
        }

        QueueSave(restart);
    }

    private async void StartWithWindowsToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) { return; }
        var enabled = StartWithWindowsToggle.IsChecked == true;
        try
        {
            await StartupRegistration.SetEnabledAsync(enabled, _options.EnginePath);
            _settings.StartWithWindows = enabled;
            QueueSave(restartRequired: false);
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or InvalidOperationException or COMException)
        {
            _loading = true;
            StartWithWindowsToggle.IsChecked = !enabled;
            _loading = false;
            SaveStatusText.Foreground = (System.Windows.Media.Brush)FindResource("WarningBrush");
            SaveStatusText.Text = exception.Message;
        }
    }

    private void ShortcutEditor_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading) { return; }
        if (ValidateShortcuts(normalize: false))
        {
            QueueSave(restartRequired: true);
        }
    }

    private void ShortcutEditor_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (ValidateShortcuts(normalize: true))
        {
            QueueSave(restartRequired: true);
        }
    }

    private bool ValidateShortcuts(bool normalize)
    {
        var seen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (action, editor) in _shortcutEditors)
        {
            if (!HotkeyGestureParser.TryParse(editor.Text, out var parsed))
            {
                ShortcutErrorText.Text = $"“{editor.Text}” is not a supported shortcut.";
                return false;
            }

            if (seen.TryGetValue(parsed.DisplayText, out var otherAction))
            {
                ShortcutErrorText.Text = $"{ShortcutLabels[action]} conflicts with {ShortcutLabels[otherAction]}.";
                return false;
            }

            seen[parsed.DisplayText] = action;
            if (normalize && !editor.Text.Equals(parsed.DisplayText, StringComparison.Ordinal))
            {
                _loading = true;
                editor.Text = parsed.DisplayText;
                _loading = false;
            }
        }

        ShortcutErrorText.Text = string.Empty;
        return true;
    }

    private void ResetShortcuts_Click(object sender, RoutedEventArgs e)
    {
        _loading = true;
        foreach (var binding in MonitorSpacesShortcutActions.CreateDefaults())
        {
            _shortcutEditors[binding.Action].Text = binding.Gesture;
        }
        _loading = false;
        ShortcutErrorText.Text = string.Empty;
        QueueSave(restartRequired: true);
    }

    private void ThemeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || ThemeCombo.SelectedItem is not ComboBoxItem { Tag: string theme })
        {
            return;
        }

        _settings.Theme = theme;
        ThemeManager.Apply(this, theme);
        QueueSave(restartRequired: false);
    }

    private void QueueSave(bool restartRequired)
    {
        _restartRequired |= restartRequired;
        SaveStatusText.Foreground = (System.Windows.Media.Brush)FindResource("SecondaryTextBrush");
        SaveStatusText.Text = "Saving…";
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void SaveTimer_Tick(object? sender, EventArgs e)
    {
        _saveTimer.Stop();
        SaveSettings();
    }

    private void SaveSettings()
    {
        if (_loading || !ValidateShortcuts(normalize: true))
        {
            return;
        }

        _settings.WorkspaceCount = WorkspaceCountCombo.SelectedItem is int count ? count : 4;
        _settings.ShowWorkspaceIndicator = IndicatorToggle.IsChecked == true;
        _settings.StartWithWindows = StartWithWindowsToggle.IsChecked == true;
        _settings.OpenSettingsOnLaunch = LaunchBehaviorCombo.SelectedItem is ComboBoxItem { Tag: string launch } && launch == "Settings";
        _settings.Theme = ThemeCombo.SelectedItem is ComboBoxItem { Tag: string theme } ? theme : "System";
        _settings.Shortcuts = _shortcutEditors.Select(pair =>
        {
            _ = HotkeyGestureParser.TryParse(pair.Value.Text, out var parsed);
            return new ShortcutPreference(pair.Key, parsed.DisplayText);
        }).ToList();

        foreach (var preference in _settings.Monitors)
        {
            preference.WorkspaceNames = Enumerable.Range(1, _settings.WorkspaceCount)
                .Select(workspace => _workspaceEditors.TryGetValue((preference.MonitorId, workspace), out var editor) &&
                                     !string.IsNullOrWhiteSpace(editor.Text)
                    ? editor.Text.Trim()
                    : $"Workspace {workspace}")
                .ToList();
        }

        try
        {
            MonitorSpacesSettingsStore.Save(_options.SettingsPath, _settings);
            SaveStatusText.Foreground = (System.Windows.Media.Brush)FindResource("SuccessBrush");
            SaveStatusText.Text = _restartRequired ? "Saved • Restart MonitorSpaces to apply engine changes" : "Saved";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            SaveStatusText.Foreground = (System.Windows.Media.Brush)FindResource("WarningBrush");
            SaveStatusText.Text = $"Couldn’t save: {exception.Message}";
        }
    }

    private void FinishOnboarding_Click(object sender, RoutedEventArgs e)
    {
        _settings.FirstRunCompleted = true;
        OnboardingOverlay.Visibility = Visibility.Collapsed;
        QueueSave(restartRequired: false);
        OverviewNav.IsChecked = true;
    }

    private void PurchaseButton_Click(object sender, RoutedEventArgs e) =>
        _ = Process.Start(new ProcessStartInfo("https://modernizingtech.com/monitorspaces/") { UseShellExecute = true });

    private void Hyperlink_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        _ = Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
        e.Handled = true;
    }

    private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (!_loading)
        {
            _saveTimer.Stop();
            SaveSettings();
        }
    }

    private static string GetProductVersion()
    {
        var version = Assembly.GetEntryAssembly()?.GetName().Version;
        return version is null ? "1.0.0" : $"{version.Major}.{version.Minor}.{version.Build}";
    }
}
