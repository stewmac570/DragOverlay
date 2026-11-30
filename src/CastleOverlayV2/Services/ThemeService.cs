using Microsoft.Win32;
using StewMac.Theme;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace CastleOverlayV2.Services
{
    public enum ThemeMode
    {
        FollowWindows,
        Light,
        Dark
    }

    /// <summary>
    /// Light and dark mode for the whole app. Swaps the colour dictionary, so every open window
    /// repaints at once, then tells charts to restyle themselves. Follows Windows by default.
    /// </summary>
    public static class ThemeService
    {
        private static ThemeMode _mode = ThemeMode.FollowWindows;
        private static bool _watching;
        private static readonly List<WeakReference<Window>> Windows = new();

        public static ThemeMode Mode => _mode;
        public static bool IsDark { get; private set; }

        /// <summary>Raised after the colours swap, with true for dark. Charts restyle on this.</summary>
        public static event Action<bool>? Changed;

        public static ThemeMode Parse(string? text) => text?.Trim().ToLowerInvariant() switch
        {
            "light" => ThemeMode.Light,
            "dark" => ThemeMode.Dark,
            _ => ThemeMode.FollowWindows
        };

        public static string ToText(ThemeMode mode) => mode switch
        {
            ThemeMode.Light => "Light",
            ThemeMode.Dark => "Dark",
            _ => "FollowWindows"
        };

        /// <summary>Windows' own app mode: true when it is set to dark.</summary>
        public static bool WindowsPrefersDark()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                return key?.GetValue("AppsUseLightTheme") is int value && value == 0;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>Set the mode the user chose (Settings later) and apply it now.</summary>
        public static void SetMode(ThemeMode mode)
        {
            _mode = mode;
            Resolve();
            if (!_watching)
            {
                _watching = true;
                SystemEvents.UserPreferenceChanged += (_, _) =>
                {
                    if (_mode != ThemeMode.FollowWindows) return;
                    Application.Current?.Dispatcher.BeginInvoke(new Action(Resolve));
                };
            }
        }

        /// <summary>Apply a fixed mode without following Windows. Used by the preview.</summary>
        public static void ApplyDark(bool dark)
        {
            _mode = dark ? ThemeMode.Dark : ThemeMode.Light;
            Apply(dark);
        }

        /// <summary>Register a window so its Windows title bar follows the mode.</summary>
        public static void Register(Window window)
        {
            Windows.RemoveAll(w => !w.TryGetTarget(out _));
            Windows.Add(new WeakReference<Window>(window));
            DarkTitleBar.Apply(window, IsDark);
        }

        private static void Resolve()
        {
            bool dark = _mode switch
            {
                ThemeMode.Dark => true,
                ThemeMode.Light => false,
                _ => WindowsPrefersDark()
            };
            Apply(dark);
        }

        private static void Apply(bool dark)
        {
            var app = Application.Current;
            if (app == null) return;

            var md = app.Resources.MergedDictionaries;
            var fresh = new ResourceDictionary
            {
                Source = new Uri($"pack://application:,,,/Theme/Colors.{(dark ? "Dark" : "Light")}.xaml")
            };
            int at = md.ToList().FindIndex(d => d.Source?.OriginalString.Contains("/Colors.") == true);
            if (at >= 0) md[at] = fresh;
            else md.Insert(0, fresh);

            IsDark = dark;
            foreach (var weak in Windows.ToList())
                if (weak.TryGetTarget(out var window)) DarkTitleBar.Apply(window, dark);
            Changed?.Invoke(dark);
        }
    }
}
