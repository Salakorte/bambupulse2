using System.IO;
using System.Reflection;
using System.Windows;
using Microsoft.Win32;
using BambuPulse.App.ViewModels;
using Forms = System.Windows.Forms;

namespace BambuPulse.App.Widgets;

public sealed class WidgetManager : IDisposable
{
    private WidgetWindow? window;
    private Forms.NotifyIcon? tray;
    private ShellViewModel? model;
    private Window? parent;
    private string? path;
    private bool shutdown;
    private WidgetPreferences options = new();

    internal WidgetPreferences Options => options;
    internal bool IsOpen => window is not null;
    internal bool SaveFailed { get; private set; }

    public void Attach(Window main, ShellViewModel viewModel)
    {
        parent = main;
        model = viewModel;
        if (model.Workspace is null) return;
        path = Path.Combine(model.Workspace.DirectoryPath, "widgets.json");
        options = WidgetPreferences.Load(path);
        if (options.Open) Show(options);
    }

    internal void Show(WidgetPreferences requested)
    {
        if (model is null || parent is null) return;
        var bounds = window is null ? options : WithBounds(options);
        if (window is not null)
        {
            shutdown = true;
            window.Close();
            shutdown = false;
        }

        options = requested with
        {
            Open = true, Left = bounds.Left, Top = bounds.Top,
            Width = bounds.Mode == requested.Mode ? bounds.Width : null,
            Height = bounds.Mode == requested.Mode ? bounds.Height : null
        };
        window = new WidgetWindow(model, options);
        window.Closing += (_, _) =>
        {
            if (shutdown) return;
            options = WithBounds(options) with { Open = false };
            Save();
        };
        window.Closed += (_, _) => window = null;
        window.Show();
        Save();
    }

    internal void CloseWidget() => window?.Close();

    internal void HideToTray()
    {
        if (parent is null) return;
        EnsureTray();
        tray!.Visible = true;
        parent.Hide();
    }

    private void EnsureTray()
    {
        if (tray is not null) return;
        using var iconStream = Application.GetResourceStream(
            new Uri("/BambuPulse.App;component/Assets/bambu-printer.ico", UriKind.Relative))?.Stream;
        var icon = iconStream is null ? (System.Drawing.Icon)System.Drawing.SystemIcons.Application.Clone() :
            new System.Drawing.Icon(iconStream);
        var menu = new Forms.ContextMenuStrip();
        menu.Opening += (_, _) =>
        {
            menu.Items.Clear();
            menu.Items.Add(Controls.UserMessages.T("OpenApp"), null, (_, _) => parent?.Dispatcher.Invoke(ShowMain));
            menu.Items.Add(Controls.UserMessages.T("ExitApp"), null, (_, _) => parent?.Dispatcher.Invoke(() => parent.Close()));
        };
        tray = new Forms.NotifyIcon { Icon = icon, Text = "BambuPulse", ContextMenuStrip = menu };
        tray.DoubleClick += (_, _) => parent?.Dispatcher.Invoke(ShowMain);
    }

    private void ShowMain()
    {
        if (parent is null) return;
        parent.Show();
        if (parent.WindowState == WindowState.Minimized) parent.WindowState = WindowState.Normal;
        parent.Activate();
        if (tray is not null) tray.Visible = false;
    }

    private WidgetPreferences WithBounds(WidgetPreferences value)
    {
        if (window is null) return value;
        var bounds = window.RestoreBounds;
        return bounds.IsEmpty ? value : value with { Left = bounds.Left, Top = bounds.Top, Width = bounds.Width, Height = bounds.Height };
    }

    private void Save()
    {
        if (path is null) return;
        try
        {
            options.Save(path);
            SaveFailed = false;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { SaveFailed = true; }
    }

    private const string StartupPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    internal static bool RunsAtStartup()
    {
        using var key = Registry.CurrentUser.OpenSubKey(StartupPath);
        return key?.GetValue("BambuPulse") is string;
    }

    internal static void SetStartup(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(StartupPath, true);
        if (!enabled)
        {
            key.DeleteValue("BambuPulse", throwOnMissingValue: false);
            return;
        }

        var assembly = Assembly.GetExecutingAssembly().Location;
        var executable = Path.ChangeExtension(assembly, ".exe");
        if (!File.Exists(executable)) throw new FileNotFoundException("Application executable is missing.");
        key.SetValue("BambuPulse", $"\"{executable}\" --tray");
    }

    public void Dispose()
    {
        shutdown = true;
        if (window is not null)
        {
            options = WithBounds(options) with { Open = true };
            Save();
            window.Close();
        }
        if (tray is not null)
        {
            tray.Visible = false;
            var icon = tray.Icon;
            tray.ContextMenuStrip?.Dispose();
            tray.Dispose();
            icon?.Dispose();
            tray = null;
        }
    }
}
