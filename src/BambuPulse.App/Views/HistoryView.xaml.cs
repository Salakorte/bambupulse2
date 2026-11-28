using System.ComponentModel;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using BambuPulse.App.ViewModels;
using BambuPulse.Infrastructure.Storage;
using Microsoft.Data.Sqlite;
using Microsoft.Win32;
using static BambuPulse.App.Controls.UserMessages;

namespace BambuPulse.App.Views;

public partial class HistoryView : UserControl
{
    private IReadOnlyList<JobEntry> history = [];
    private int revision = -1;
    private string? locale;
    private bool historyError;

    public HistoryView() => InitializeComponent();

    private void OnVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsVisible) Reload();
    }

    private void OnModelChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is ShellViewModel old) old.PropertyChanged -= Update;
        if (e.NewValue is ShellViewModel model) model.PropertyChanged += Update;
    }

    private void Update(object? sender, PropertyChangedEventArgs e)
    {
        if (IsVisible && DataContext is ShellViewModel { Workspace: { } workspace } &&
            (revision != workspace.HistoryRevision || historyError != workspace.HistoryError || locale != T("History")))
            Reload();
    }

    private void Reload() => Run(workspace =>
    {
        revision = workspace.HistoryRevision;
        locale = T("History");
        historyError = workspace.HistoryError;
        history = workspace.History.List();
        Filter();
    });

    private void OnFilter(object sender, RoutedEventArgs e) => Filter();

    private void Filter()
    {
        if (Grid is null || Feedback is null || Result is null) return;
        var selection = (Grid.SelectedItem as HistoryRow)?.Entry.Id;
        var query = Search.Text.Trim();
        var selectedResult = (Result.SelectedItem as ComboBoxItem)?.Tag as string;
        var shown = history.Where(entry =>
        {
            var day = entry.FirstSeen.LocalDateTime.Date;
            return (From.SelectedDate is not { } start || day >= start) &&
                (Until.SelectedDate is not { } end || day <= end) &&
                (selectedResult is null || entry.Outcome.ToString() == selectedResult) &&
                (query.Length == 0 || new[] { entry.Name, entry.PrinterName, entry.Material }.Any(x =>
                    x?.Contains(query, StringComparison.CurrentCultureIgnoreCase) == true));
        }).Select(entry => new HistoryRow(entry)).ToArray();
        Grid.ItemsSource = shown;
        Grid.SelectedItem = shown.FirstOrDefault(row => row.Entry.Id == selection);
        Feedback.Text = historyError ? T("HistoryError") : shown.Length == 0 ? T("NoHistory") :
            string.Format(T("JobCount"), shown.Length);
    }

    private void ResetClick(object sender, RoutedEventArgs e)
    {
        Search.Clear();
        From.SelectedDate = Until.SelectedDate = null;
        Result.SelectedIndex = 0;
        Filter();
    }

    private void DeleteClick(object sender, RoutedEventArgs e)
    {
        if (Grid.SelectedItem is not HistoryRow row || row.Entry.Outcome == JobOutcome.InProgress)
        {
            Feedback.Text = T("SelectClosedJob");
            return;
        }
        if (!Confirm(Window.GetWindow(this), "ConfirmDeleteJob", row.Name)) return;
        Run(workspace =>
        {
            workspace.History.Delete(row.Entry.Id);
            Reload();
        });
    }

    private void ExportClick(object sender, RoutedEventArgs e)
    {
        var file = new SaveFileDialog { Filter = "CSV (*.csv)|*.csv", FileName = "bambupulse-history.csv" };
        if (file.ShowDialog(Window.GetWindow(this)) != true) return;
        Run(_ =>
        {
            var columns = new[] { "PrintJob", "Printers", "Material", "ObservedFrom", "ObservedFor", "Result" };
            var output = new List<string> { string.Join(',', columns.Select(key => Csv(T(key)))) };
            foreach (var row in Grid.Items.OfType<HistoryRow>())
                output.Add(string.Join(',', new[] { row.Name, row.Printer, row.Material, row.FirstSeen, row.Elapsed, row.Outcome }.Select(Csv)));
            File.WriteAllLines(file.FileName, output, new UTF8Encoding(true));
        });
    }

    private static string Csv(string value)
    {
        // Prevent printer-provided names from being evaluated as spreadsheet formulas.
        if (value.TrimStart() is ['=' or '+' or '-' or '@', ..]) value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    private void Run(Action<LocalWorkspace> action)
    {
        if (DataContext is not ShellViewModel { Workspace: { } workspace }) return;
        try { action(workspace); }
        catch (Exception error) when (error is SqliteException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Feedback.Text = T("HistoryError");
        }
    }

    private sealed record HistoryRow(JobEntry Entry)
    {
        public string Name => Entry.Name ?? "—";
        public string Printer => Entry.PrinterName;
        public string Material => Entry.Material ?? "—";
        public string FirstSeen => Entry.FirstSeen.ToLocalTime().ToString("g");
        public string Elapsed
        {
            get
            {
                var interval = Entry.LastSeen - Entry.FirstSeen;
                return string.Format(T("Hours"), Math.Max(0, (int)interval.TotalHours), Math.Max(0, interval.Minutes));
            }
        }
        public string Outcome => T("Job" + Entry.Outcome);
    }
}
