using CastleOverlayV2.Services;
using StewMac.Theme;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace CastleOverlayV2.Views
{
    /// <summary>What the Logger WiFi card is showing.</summary>
    internal enum WifiView
    {
        Looking,
        NoLogger,
        PortBusy,
        NotBigLogger,
        NoWifiFirmware,
        Lost,
        Connected,
    }

    /// <summary>
    /// The Logger WiFi card on the Settings window: the networks saved on the Big logger with their passwords,
    /// and the firmware update password. Edits stay on screen until the window's OK, which sends them through
    /// <see cref="ApplyAsync"/>. The logger is talked to off the UI thread, so the window never freezes.
    /// </summary>
    internal sealed class LoggerWifiCard : Border, IDisposable
    {
        private readonly TextBlock _status;
        private readonly Button _refresh;
        private readonly Border _banner;
        private readonly TextBlock _bannerTitle;
        private readonly TextBlock _bannerText;
        private readonly StackPanel _rows = new();
        private readonly Grid _headerRow;
        private readonly NetworkRow _newRow;
        private readonly SecretField _update;
        private readonly Button _updateToggle;
        private readonly Button _updateSave;
        private readonly TextBlock _olderHint;
        private readonly List<NetworkRow> _networkRows = new();
        private readonly SemaphoreSlim _busy = new(1, 1);
        private MiniLoggerUsb? _logger;
        private BigLoggerWifiSettings? _wifi;
        private bool _passwordsSupported;
        private string _updateLoaded = "";
        private bool _connected;
        private bool _disposed;

        public LoggerWifiCard()
        {
            this.SetResourceReference(StyleProperty, "CardCompact");
            var stack = new StackPanel();

            // Heading, status line and Refresh.
            var head = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var heading = Ui.Text("SectionHeadingText", "Logger WiFi");
            heading.VerticalAlignment = VerticalAlignment.Center;
            _status = Ui.Text("FieldLabel", "", wrap: true);
            _status.Margin = new Thickness(12, 0, 12, 0);
            _status.VerticalAlignment = VerticalAlignment.Center;
            _refresh = Ui.Button("ToolButton", "Refresh", "Refresh the logger WiFi");
            _refresh.Click += async (_, _) => await ConnectAsync();
            Grid.SetColumn(_status, 1);
            Grid.SetColumn(_refresh, 2);
            head.Children.Add(heading);
            head.Children.Add(_status);
            head.Children.Add(_refresh);
            stack.Children.Add(head);

            // Red banner for a lost logger.
            _banner = Ui.Styled<Border>("BannerBorder");
            _banner.Margin = new Thickness(0, 0, 0, 8);
            _banner.Visibility = Visibility.Collapsed;
            var bannerStack = new StackPanel();
            _bannerTitle = Ui.Text("BannerLine1Text", "Lost the logger");
            _bannerText = Ui.Text("BannerLine2Text", "", wrap: true);
            bannerStack.Children.Add(_bannerTitle);
            bannerStack.Children.Add(_bannerText);
            _banner.Child = bannerStack;
            stack.Children.Add(_banner);

            // Network rows: a header, one row per saved network, then the empty row with Add.
            _headerRow = RowGrid();
            var nameHead = Ui.Text("FieldLabel", "Network name");
            var passHead = Ui.Text("FieldLabel", "Password");
            Grid.SetColumn(passHead, 1);
            _headerRow.Children.Add(nameHead);
            _headerRow.Children.Add(passHead);
            _headerRow.Margin = new Thickness(0, 0, 0, 4);
            _rows.Children.Add(_headerRow);
            _newRow = new NetworkRow(null, null, this);
            _rows.Children.Add(_newRow.Root);
            var scroller = new ScrollViewer
            {
                Content = _rows,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                MaxHeight = 200,
                Focusable = false,
            };
            Grid.SetIsSharedSizeScope(scroller, true);
            stack.Children.Add(scroller);
            stack.Children.Add(Hint("2.4 GHz only: house WiFi or a phone hotspot."));

            // Firmware update password.
            var sub = Ui.Text("FieldLabel", "Firmware update password");
            sub.FontWeight = FontWeights.Bold;
            sub.Margin = new Thickness(0, 12, 0, 6);
            stack.Children.Add(sub);
            var ota = new Grid();
            ota.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            ota.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            ota.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _update = new SecretField("Firmware update password") { Margin = new Thickness(0, 0, 8, 0) };
            _update.Changed += () => { _update.Outlined = _update.Text != _updateLoaded; ResetSaveLabel(); };
            _updateToggle = MakeToggle("Firmware update password");
            _updateToggle.Click += (_, _) => { _update.Showing = !_update.Showing; SetToggleLabel(_updateToggle, _update.Showing); };
            _updateToggle.Margin = new Thickness(0, 0, 8, 0);
            _updateSave = Ui.Button("ToolButton", "Save", "Save the firmware update password");
            _updateSave.Click += async (_, _) => await SaveUpdatePasswordAsync();
            Grid.SetColumn(_updateToggle, 1);
            Grid.SetColumn(_updateSave, 2);
            ota.Children.Add(_update);
            ota.Children.Add(_updateToggle);
            ota.Children.Add(_updateSave);
            stack.Children.Add(ota);
            stack.Children.Add(Hint("Six or more characters."));
            _olderHint = Hint("This logger's firmware can't send passwords back. Update the logger to see them here. A new password typed here still saves.");
            _olderHint.Visibility = Visibility.Collapsed;
            stack.Children.Add(_olderHint);

            var note = Ui.Text("FieldLabel", "The logger turns its WiFi on 15 s after the throttle stops at neutral, and off the moment it moves.", wrap: true);
            note.Margin = new Thickness(0, 10, 0, 0);
            stack.Children.Add(note);

            Child = stack;
            ShowView(WifiView.Looking);
        }

        // ------------------------------------------------------------------ what is on screen

        /// <summary>Puts the card in one of its states with no logger behind it. Also used by the preview.</summary>
        public void ShowView(WifiView view, string? detail = null)
        {
            _connected = false;
            _banner.Visibility = Visibility.Collapsed;
            _olderHint.Visibility = Visibility.Collapsed;
            ClearRows();
            _update.Text = "";
            _updateLoaded = "";
            _update.Outlined = false;
            _status.Text = view switch
            {
                WifiView.Looking => "Looking for the Big logger on USB, then on WiFi…",
                WifiView.NoLogger => "No Big logger found. Plug it in by USB (car power off, red pin out), or have it on WiFi, then Refresh.",
                WifiView.PortBusy => "The logger's USB port is busy. Close the other program using it, then Refresh.",
                WifiView.NotBigLogger => "That is a Mini or TC logger. Only the Big logger has WiFi.",
                WifiView.NoWifiFirmware => "This Big logger's firmware has no WiFi yet. Load the WiFi firmware (rc-logger) over USB first.",
                _ => "",
            };
            if (view == WifiView.Lost)
            {
                _bannerText.Text = (detail ?? "The logger stopped answering.") + " Press Refresh.";
                _banner.Visibility = Visibility.Visible;
            }
            _refresh.IsEnabled = view != WifiView.Looking;
            EnableEditing(false);
        }

        /// <summary>Shows what the logger holds. <paramref name="via"/> is "over WiFi at 192.168.0.50" or "over USB".</summary>
        public void ShowNetworks(WifiSettingsRead read, string via, string? savedUpdatePassword)
        {
            ShowView(WifiView.Connected);
            _connected = true;
            _passwordsSupported = read.PasswordsSupported;
            _status.Text = $"Big logger {via}";
            foreach (var network in read.Networks)
                AddExistingRow(network);
            _updateLoaded = read.UpdatePassword ?? savedUpdatePassword ?? "";
            _update.Text = _updateLoaded;
            _update.Outlined = false;
            ResetSaveLabel();
            _olderHint.Visibility = read.PasswordsSupported ? Visibility.Collapsed : Visibility.Visible;
            EnableEditing(true);
        }

        /// <summary>Preview only: makes the second row's name and the update password look edited, as after typing.</summary>
        internal void ShowAllPasswords(string? renameFirstTo)
        {
            foreach (var row in _networkRows)
            {
                row.Secret.Showing = true;
                SetToggleLabel(row.Toggle, true);
            }
            if (renameFirstTo != null && _networkRows.Count > 1) _networkRows[1].Name.Text = renameFirstTo;
            _update.Showing = true;
            SetToggleLabel(_updateToggle, true);
        }

        private void AddExistingRow(WifiNetwork network)
        {
            var row = new NetworkRow(network.Name, network.Password, this);
            _networkRows.Add(row);
            _rows.Children.Insert(_rows.Children.IndexOf(_newRow.Root), row.Root);
        }

        private void ClearRows()
        {
            foreach (var row in _networkRows) _rows.Children.Remove(row.Root);
            _networkRows.Clear();
            _newRow.Clear();
        }

        private void EnableEditing(bool on)
        {
            foreach (var row in _networkRows) row.SetEnabled(on, _passwordsSupported);
            _newRow.SetEnabled(on, true);
            _update.IsEnabled = on;
            _updateToggle.IsEnabled = on;
            _updateSave.IsEnabled = on;
        }

        private static TextBlock Hint(string text)
        {
            var hint = Ui.Text("HintText", text, wrap: true);
            hint.Margin = new Thickness(0, 6, 0, 0);
            return hint;
        }

        private static Grid RowGrid()
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "ShowHide" });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "Action" });
            return grid;
        }

        private static Button MakeToggle(string what)
        {
            // Both words sit in the button, one hidden, so it is always wide enough for either.
            var button = Ui.Styled<Button>("ToolButton");
            var both = new Grid();
            both.Children.Add(new TextBlock { Text = "Show" });
            both.Children.Add(new TextBlock { Text = "Hide", Visibility = Visibility.Hidden });
            button.Content = both;
            AutomationProperties.SetName(button, $"Show or hide {what}");
            return button;
        }

        private static void SetToggleLabel(Button toggle, bool showing)
        {
            var both = (Grid)toggle.Content;
            both.Children[0].Visibility = showing ? Visibility.Hidden : Visibility.Visible;
            both.Children[1].Visibility = showing ? Visibility.Visible : Visibility.Hidden;
        }

        private void ResetSaveLabel() => _updateSave.Content = "Save";

        // ------------------------------------------------------------------ talking to the logger

        /// <summary>Finds the logger (USB, then WiFi) and reads what it holds. Safe to call again for Refresh.</summary>
        public async Task ConnectAsync()
        {
            if (_disposed || !await _busy.WaitAsync(0)) return;
            try
            {
                ShowView(WifiView.Looking);
                _logger?.Dispose();
                _wifi = null;
                _logger = new MiniLoggerUsb();
                MiniLoggerUsb logger = _logger;
                var result = await Task.Run(() => logger.Connect());
                if (_disposed) return;
                if (result.Status != MiniLoggerConnectStatus.Connected)
                {
                    ShowView(result.Status == MiniLoggerConnectStatus.PortBusy ? WifiView.PortBusy : WifiView.NoLogger);
                    return;
                }
                if (!logger.IsBigLogger)
                {
                    ShowView(WifiView.NotBigLogger);
                    return;
                }
                var wifi = new BigLoggerWifiSettings(logger);
                if (!await Task.Run(() => wifi.Supported()))
                {
                    ShowView(WifiView.NoWifiFirmware);
                    return;
                }
                var read = await Task.Run(() => wifi.Show());
                if (_disposed) return;
                _wifi = wifi;
                string via = logger.ConnectedName is string name && LoggerWifi.IsWifiName(name)
                    ? "over WiFi at " + name[LoggerWifi.Prefix.Length..]
                    : "on USB " + logger.ConnectedName;
                ShowNetworks(read, via, ReadSavedUpdatePassword());
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
            {
                if (!_disposed)
                {
                    _wifi = null;
                    ShowView(WifiView.Lost, ex.Message);
                }
            }
            finally
            {
                if (!_disposed) _refresh.IsEnabled = true;
                _busy.Release();
            }
        }

        /// <summary>True when the card holds an edit the logger has not been sent.</summary>
        public bool HasChanges => _connected && BuildPlan(out _) is { IsEmpty: false };

        /// <summary>
        /// Sends the edits to the logger: removes first, then adds and password changes. Returns null when it
        /// all went through (or there was nothing to send), otherwise the reason, in plain words.
        /// </summary>
        public async Task<(string Title, string Message)?> ApplyAsync()
        {
            if (!_connected || _wifi is null) return null;
            WifiPlan? plan = BuildPlan(out var problem);
            if (problem is not null) return problem;
            if (plan is null || plan.IsEmpty) return null;
            if (!await _busy.WaitAsync(0))
                return ("Logger WiFi", "The logger is busy. Wait a moment, then press OK again.");
            EnableEditing(false);
            _refresh.IsEnabled = false;
            _status.Text = "Sending the changes to the logger…";
            BigLoggerWifiSettings wifi = _wifi;
            try
            {
                (string, string)? failure = await Task.Run<(string, string)?>(() =>
                {
                    foreach (string name in plan.Remove)
                        if (Failed(wifi.Remove(name), out string why)) return ("Could not remove the network", why);
                    foreach (var (name, password) in plan.Add)
                        if (Failed(wifi.Add(name, password), out string why)) return ("Could not add the network", why);
                    return null;
                });
                return failure;
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
            {
                _wifi = null;
                ShowView(WifiView.Lost, ex.Message);
                return ("Lost the logger", ex.Message);
            }
            finally
            {
                if (_wifi is not null) EnableEditing(true);
                if (!_disposed) _refresh.IsEnabled = true;
                _busy.Release();
            }
        }

        private static bool Failed(string reply, out string why)
        {
            why = "";
            if (reply.StartsWith("OK", StringComparison.Ordinal)) return false;
            why = reply.StartsWith("ERROR", StringComparison.Ordinal)
                ? reply["ERROR".Length..].TrimStart(':', ' ')
                : reply;
            if (why.Length == 0) why = "The logger did not accept it.";
            return true;
        }

        private async Task SaveUpdatePasswordAsync()
        {
            if (_wifi is null || !await _busy.WaitAsync(0)) return;
            string password = _update.Text;
            EnableEditing(false);
            BigLoggerWifiSettings wifi = _wifi;
            try
            {
                string reply = await Task.Run(() => wifi.SetUpdatePassword(password));
                if (!reply.StartsWith("OK", StringComparison.Ordinal))
                {
                    Failed(reply, out string why);
                    StewMacMessage.Show(Window.GetWindow(this), "Could not save the update password", why, MessageKind.Warning, "Close");
                    return;
                }
                // Kept on this PC too, where rc-logger's tools\big-logger-wifi.ps1 -Update reads it.
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BigLogger");
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, "ota.txt"), password);
                _updateLoaded = password;
                _update.Outlined = false;
                _updateSave.Content = "Saved";
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
            {
                _wifi = null;
                ShowView(WifiView.Lost, ex.Message);
            }
            finally
            {
                if (_wifi is not null) EnableEditing(true);
                _busy.Release();
            }
        }

        private static string ReadSavedUpdatePassword()
        {
            try
            {
                string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BigLogger", "ota.txt");
                return File.Exists(path) ? File.ReadAllText(path).Trim() : "";
            }
            catch (IOException)
            {
                return "";
            }
        }

        // ------------------------------------------------------------------ what OK will send

        private sealed class WifiPlan
        {
            public List<string> Remove { get; } = new();
            public List<(string Name, string Password)> Add { get; } = new();
            public bool IsEmpty => Remove.Count == 0 && Add.Count == 0;
        }

        private WifiPlan? BuildPlan(out (string Title, string Message)? problem)
        {
            problem = null;
            var plan = new WifiPlan();
            foreach (var row in _networkRows)
            {
                string name = row.Name.Text.Trim();
                if (row.IsNew)
                {
                    if (row.Removed) continue;
                    if (!Valid(name, out problem)) return null;
                    plan.Add.Add((name, row.Secret.Text));
                }
                else if (row.Removed)
                {
                    plan.Remove.Add(row.OriginalName!);
                }
                else if (name != row.OriginalName)
                {
                    if (!Valid(name, out problem)) return null;
                    if (!_passwordsSupported && row.Secret.Text.Length == 0)
                    {
                        problem = ("Type the password", $"This logger can't send the password for {row.OriginalName} back, so type it again to rename the network.");
                        return null;
                    }
                    plan.Remove.Add(row.OriginalName!);
                    plan.Add.Add((name, row.Secret.Text));
                }
                else if (row.PasswordChanged)
                {
                    plan.Add.Add((name, row.Secret.Text));
                }
            }
            // A name typed in the empty row but never added still goes.
            string pending = _newRow.Name.Text.Trim();
            if (pending.Length > 0)
            {
                if (!Valid(pending, out problem)) return null;
                plan.Add.Add((pending, _newRow.Secret.Text));
            }
            return plan;
        }

        private static bool Valid(string name, out (string Title, string Message)? problem)
        {
            problem = null;
            if (name.Length == 0)
                problem = ("Type the network name", "Type the WiFi network name in the Name box, then press Add.");
            else if (name.Contains('|') || name.Contains('\n'))
                problem = ("Could not add the network", "A network name can't contain a | or a line break. Check the Name box and try again.");
            return problem is null;
        }

        private void AddFromNewRow()
        {
            string name = _newRow.Name.Text.Trim();
            if (!Valid(name, out var problem))
            {
                StewMacMessage.Show(Window.GetWindow(this), problem!.Value.Title, problem.Value.Message, MessageKind.Warning, "Close");
                return;
            }
            var row = new NetworkRow(null, null, this);
            row.Name.Text = name;
            row.Secret.Text = _newRow.Secret.Text;
            row.MarkNew();
            row.SetEnabled(true, true);
            _networkRows.Add(row);
            _rows.Children.Insert(_rows.Children.IndexOf(_newRow.Root), row.Root);
            _newRow.Clear();
            _newRow.Name.Focus();
        }

        private void RemoveRow(NetworkRow row)
        {
            if (row.IsNew)
            {
                _rows.Children.Remove(row.Root);
                _networkRows.Remove(row);
            }
            else
            {
                row.Removed = true;
                row.Root.Visibility = Visibility.Collapsed;
            }
        }

        public void Dispose()
        {
            _disposed = true;
            _logger?.Dispose();
            _logger = null;
        }

        // ------------------------------------------------------------------ one row

        private sealed class NetworkRow
        {
            private readonly LoggerWifiCard _card;
            private readonly string _unsentPlaceholder = "Not sent by this logger";

            public NetworkRow(string? originalName, string? originalPassword, LoggerWifiCard card)
            {
                _card = card;
                OriginalName = originalName;
                OriginalPassword = originalPassword;
                IsNew = false;
                IsBlankRow = originalName is null;
                Root = RowGrid();
                Root.Margin = new Thickness(0, 0, 0, 6);

                Name = Ui.Styled<TextBox>("FieldBox");
                Name.Tag = "New network name";
                Name.Text = originalName ?? "";
                Name.Margin = new Thickness(0, 0, 8, 0);
                AutomationProperties.SetName(Name, originalName is null ? "New network name" : $"Network name for {originalName}");
                Name.TextChanged += (_, _) => Refresh();

                Secret = new SecretField(originalName is null ? "New network password" : $"Password for {originalName}")
                {
                    Margin = new Thickness(0, 0, 8, 0),
                    Placeholder = "Password",
                };
                if (originalPassword is not null) Secret.Text = originalPassword;
                Secret.Changed += Refresh;

                Toggle = MakeToggle(originalName ?? "the new network");
                Toggle.Margin = new Thickness(0, 0, 8, 0);
                Toggle.Click += (_, _) => { Secret.Showing = !Secret.Showing; SetToggleLabel(Toggle, Secret.Showing); };

                Action = Ui.Button("ToolButton", originalName is null ? "Add" : "Remove",
                    originalName is null ? "Add the network" : $"Remove {originalName}");
                Action.Click += (_, _) =>
                {
                    if (IsBlankRow) _card.AddFromNewRow();
                    else _card.RemoveRow(this);
                };

                Grid.SetColumn(Secret, 1);
                Grid.SetColumn(Toggle, 2);
                Grid.SetColumn(Action, 3);
                Root.Children.Add(Name);
                Root.Children.Add(Secret);
                if (!IsBlankRow) Root.Children.Add(Toggle);
                Root.Children.Add(Action);
            }

            public string? OriginalName { get; }
            public string? OriginalPassword { get; }
            public bool IsNew { get; private set; }
            public bool IsBlankRow { get; }
            public bool Removed { get; set; }
            public Grid Root { get; }
            public TextBox Name { get; }
            public SecretField Secret { get; }
            public Button Toggle { get; }
            public Button Action { get; }

            public bool PasswordChanged => IsNew || (_card._passwordsSupported
                ? Secret.Text != OriginalPassword
                : Secret.Text.Length > 0);

            public void MarkNew()
            {
                IsNew = true;
                Root.Children.Remove(Action);
                Action.Content = "Remove";
                AutomationProperties.SetName(Action, $"Remove {Name.Text}");
                Root.Children.Add(Toggle);
                Root.Children.Add(Action);
                Refresh();
            }

            public void Clear()
            {
                Name.Text = "";
                Secret.Text = "";
                Secret.Showing = false;
            }

            public void SetEnabled(bool on, bool passwordsSupported)
            {
                Name.IsEnabled = on;
                Action.IsEnabled = on;
                Secret.IsEnabled = on;
                Toggle.IsEnabled = on && (passwordsSupported || IsNew);
                if (!IsBlankRow && !IsNew && !passwordsSupported)
                {
                    Secret.Placeholder = _unsentPlaceholder;
                }
                else if (!IsBlankRow)
                {
                    Secret.Placeholder = "Password";
                }
            }

            // A changed name or password is outlined gold until OK. A new row is all pending.
            private void Refresh()
            {
                bool nameChanged = IsNew || (!IsBlankRow && Name.Text != OriginalName);
                Outline(Name, nameChanged);
                Secret.Outlined = !IsBlankRow && PasswordChanged;
            }

            private static void Outline(Control field, bool on)
            {
                if (on)
                {
                    field.SetResourceReference(Control.BorderBrushProperty, "MainBrush");
                    field.BorderThickness = new Thickness(2);
                }
                else
                {
                    field.ClearValue(Control.BorderBrushProperty);
                    field.ClearValue(Control.BorderThicknessProperty);
                }
            }
        }

        // ------------------------------------------------------------------ a password box with Show and Hide

        /// <summary>Dots by default, the real text when Showing. One text value either way.</summary>
        private sealed class SecretField : Grid
        {
            private readonly PasswordBox _dots = Ui.Styled<PasswordBox>("DoPasswordBox");
            private readonly TextBox _plain = Ui.Styled<TextBox>("FieldBox");
            private readonly TextBlock _placeholder;
            private bool _syncing;

            public SecretField(string automationName)
            {
                _plain.Visibility = Visibility.Collapsed;
                AutomationProperties.SetName(_dots, automationName);
                AutomationProperties.SetName(_plain, automationName);
                _placeholder = Ui.Text("HintText", "");
                _placeholder.IsHitTestVisible = false;
                _placeholder.VerticalAlignment = VerticalAlignment.Center;
                _placeholder.Margin = new Thickness(9, 0, 9, 0);
                _placeholder.TextTrimming = TextTrimming.CharacterEllipsis;
                Children.Add(_dots);
                Children.Add(_plain);
                Children.Add(_placeholder);
                _dots.PasswordChanged += (_, _) => Sync(fromDots: true);
                _plain.TextChanged += (_, _) => Sync(fromDots: false);
                _dots.GotKeyboardFocus += (_, _) => UpdatePlaceholder();
                _dots.LostKeyboardFocus += (_, _) => UpdatePlaceholder();
                _plain.GotKeyboardFocus += (_, _) => UpdatePlaceholder();
                _plain.LostKeyboardFocus += (_, _) => UpdatePlaceholder();
            }

            public event Action? Changed;

            public string Text
            {
                get => _dots.Password;
                set
                {
                    _dots.Password = value;
                    Sync(fromDots: true);
                }
            }

            public string Placeholder
            {
                get => _placeholder.Text;
                set { _placeholder.Text = value; UpdatePlaceholder(); }
            }

            public bool Showing
            {
                get => _plain.Visibility == Visibility.Visible;
                set
                {
                    _plain.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
                    _dots.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
                    UpdatePlaceholder();
                }
            }

            public bool Outlined
            {
                set
                {
                    foreach (Control box in new Control[] { _dots, _plain })
                    {
                        if (value)
                        {
                            box.SetResourceReference(Control.BorderBrushProperty, "MainBrush");
                            box.BorderThickness = new Thickness(2);
                        }
                        else
                        {
                            box.ClearValue(Control.BorderBrushProperty);
                            box.ClearValue(Control.BorderThicknessProperty);
                        }
                    }
                }
            }

            public new bool IsEnabled
            {
                get => _dots.IsEnabled;
                set { _dots.IsEnabled = value; _plain.IsEnabled = value; UpdatePlaceholder(); }
            }

            private void Sync(bool fromDots)
            {
                if (_syncing) return;
                _syncing = true;
                try
                {
                    if (fromDots) _plain.Text = _dots.Password;
                    else _dots.Password = _plain.Text;
                }
                finally
                {
                    _syncing = false;
                }
                UpdatePlaceholder();
                Changed?.Invoke();
            }

            private void UpdatePlaceholder() =>
                _placeholder.Visibility = Text.Length == 0 && !_dots.IsKeyboardFocused && !_plain.IsKeyboardFocused
                    ? Visibility.Visible
                    : Visibility.Collapsed;
        }
    }
}
