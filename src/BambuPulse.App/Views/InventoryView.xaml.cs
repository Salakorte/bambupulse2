using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BambuPulse.App.Controls;
using BambuPulse.App.ViewModels;
using BambuPulse.Infrastructure.Storage;
using Microsoft.Data.Sqlite;
using Microsoft.Win32;
using static BambuPulse.App.Controls.UserMessages;

namespace BambuPulse.App.Views;

public partial class InventoryView : UserControl
{
    private IReadOnlyList<Spool> spools = [];
    private Spool? Selected => (TableMode.IsChecked == true ? Catalog.SelectedItem : Cards.SelectedItem) as Spool;

    private void OnViewChanged(object sender, RoutedEventArgs e)
    {
        if (Catalog is null || Cards is null || TableMode is null) return;
        var selected = (Cards.IsVisible ? Cards.SelectedItem : Catalog.SelectedItem) as Spool;
        var table = TableMode.IsChecked == true;
        Catalog.Visibility = table ? Visibility.Visible : Visibility.Collapsed;
        Cards.Visibility = table ? Visibility.Collapsed : Visibility.Visible;
        Filter(selected?.Id);
    }

    public InventoryView() => InitializeComponent();

    private void OnVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsVisible) Execute((store, _) => Reload(store));
    }

    private void OnFilter(object sender, RoutedEventArgs e) => Filter();

    private void Filter(string? preserveId = null)
    {
        if (Catalog is null || Cards is null || Search is null || LowOnly is null || Sort is null) return;
        var query = Search.Text.Trim();
        var selection = preserveId ?? Selected?.Id;
        var matching = spools.Where(spool =>
            (LowOnly.IsChecked != true || spool.Low) &&
            (query.Length == 0 || new[] { spool.Name, spool.Brand, spool.Material, spool.Color, spool.Location, spool.Assignment }
                .Any(value => value.Contains(query, StringComparison.CurrentCultureIgnoreCase))));
        var sorted = Sort.SelectedIndex switch
        {
            1 => matching.OrderBy(x => x.Material, StringComparer.CurrentCultureIgnoreCase).ThenBy(x => x.Name),
            2 => matching.OrderBy(x => x.Remaining).ThenBy(x => x.Name),
            _ => matching.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase)
        };
        var rows = sorted.ToArray();
        Catalog.ItemsSource = Cards.ItemsSource = rows;
        Catalog.SelectedItem = Cards.SelectedItem = rows.FirstOrDefault(x => x.Id == selection);
    }

    private void Reload(InventoryStore store)
    {
        var selected = Selected?.Id;
        spools = store.List();
        Filter(selected);
        Feedback.Text = spools.Count == 0 ? T("NoSpools") : string.Format(T("SpoolCount"), spools.Count);
    }

    private void EditSelected(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source &&
            sender is ItemsControl list && ItemsControl.ContainerFromElement(list, source) is DataGridRow or ListBoxItem)
            Execute((store, owner) =>
            {
                if (Selected is { } spool) Edit(store, owner, spool);
            });
    }

    private void ActionClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string action }) return;
        Execute((store, owner) =>
        {
            if (action == "New") { Edit(store, owner, null); return; }
            if (action == "Import") { Import(store, owner); return; }
            if (action == "Export") { Export(owner); return; }
            if (Selected is not { } spool)
            {
                Feedback.Text = T("SelectSpool");
                return;
            }

            switch (action)
            {
                case "Edit": Edit(store, owner, spool); break;
                case "Duplicate": Edit(store, owner, spool with { Id = Guid.NewGuid().ToString("N") }); break;
                case "Delete":
                    if (Confirm(owner, "ConfirmDeleteSpool", spool.Name))
                    {
                        store.Delete(spool.Id);
                        Reload(store);
                    }
                    break;
                case "Use":
                    var dialog = new DataEditor(owner, T("UseFilament"));
                    var grams = dialog.Field("UsedGrams", "");
                    var note = dialog.Field("Notes", "");
                    if (dialog.Accept(() => double.TryParse(grams.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var value)
                        && value > 0 && value <= spool.Remaining))
                    {
                        store.RecordUsage(spool.Id, double.Parse(grams.Text, CultureInfo.CurrentCulture), note.Text.Trim());
                        Reload(store);
                    }
                    break;
                case "Usage":
                    var usage = store.Usage(spool.Id);
                    var text = usage.Count == 0 ? T("NoUsage") : string.Join(Environment.NewLine,
                        usage.Select(entry => $"{entry.At.ToLocalTime():g}   {entry.Grams:N1} g   {entry.Note}"));
                    new DataEditor(owner, T("UsageLog")).Display(text);
                    break;
            }
        });
    }

    private void Edit(InventoryStore store, Window owner, Spool? existing)
    {
        var editor = new DataEditor(owner, T(existing is null ? "AddSpool" : "Edit"));
        var name = editor.Field("PrinterName", existing?.Name ?? "");
        var brand = editor.Field("Brand", existing?.Brand ?? "");
        var material = editor.Field("Material", existing?.Material ?? "PLA");
        var color = editor.Field("ColorHex", existing?.Color ?? "#8ADCB2");
        editor.AddColorPicker(color);
        var diameter = editor.Field("Diameter", (existing?.Diameter ?? 1.75).ToString(CultureInfo.CurrentCulture));
        var capacity = editor.Field("OriginalWeight", (existing?.Capacity ?? 1000).ToString(CultureInfo.CurrentCulture));
        var remaining = editor.Field("Grams", (existing?.Remaining ?? 1000).ToString(CultureInfo.CurrentCulture));
        var date = editor.Field("PurchaseDate", existing?.Purchased?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "");
        var price = editor.Field("Price", existing?.Price?.ToString(CultureInfo.CurrentCulture) ?? "");
        var source = editor.Field("StoreSource", existing?.Source ?? "");
        var location = editor.Field("Location", existing?.Location ?? "");
        var assignment = editor.Field("Assignment", existing?.Assignment ?? "");
        var notes = editor.Field("Notes", existing?.Notes ?? "");
        Spool? next = null;
        if (!editor.Accept(() =>
            {
                if (!ReadNumber(diameter, out var mm) || !ReadNumber(capacity, out var full) ||
                    !ReadNumber(remaining, out var left)) return false;
                DateOnly? purchased = null;
                if (!string.IsNullOrWhiteSpace(date.Text))
                {
                    if (!DateOnly.TryParseExact(date.Text.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out var value)) return false;
                    purchased = value;
                }
                decimal? cost = null;
                if (!string.IsNullOrWhiteSpace(price.Text))
                {
                    if (!decimal.TryParse(price.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out var value)) return false;
                    cost = value;
                }
                next = new Spool(existing?.Id ?? Guid.NewGuid().ToString("N"), name.Text.Trim(), brand.Text.Trim(),
                    material.Text.Trim(), color.Text.Trim().ToUpperInvariant(), mm, full, left, purchased, cost,
                    source.Text.Trim(), location.Text.Trim(), assignment.Text.Trim(), notes.Text.Trim());
                return next.Valid();
            })) return;
        store.Save(next!);
        Reload(store);
        Filter(next!.Id);
    }

    private static bool ReadNumber(TextBox field, out double value) =>
        double.TryParse(field.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out value);

    private void Import(InventoryStore store, Window owner)
    {
        var file = new OpenFileDialog { Filter = "JSON (*.json)|*.json" };
        if (file.ShowDialog(owner) != true) return;
        if (new FileInfo(file.FileName).Length > 8 * 1024 * 1024) throw new InvalidDataException();
        var imported = JsonSerializer.Deserialize<Spool[]>(File.ReadAllText(file.FileName)) ?? throw new InvalidDataException();
        var added = store.Import(imported);
        Reload(store);
        Feedback.Text = string.Format(T("ImportedCount"), added);
    }

    private void Export(Window owner)
    {
        var file = new SaveFileDialog { Filter = "JSON (*.json)|*.json", FileName = "bambupulse-spools.json" };
        if (file.ShowDialog(owner) == true)
            File.WriteAllText(file.FileName, JsonSerializer.Serialize(spools, new JsonSerializerOptions { WriteIndented = true }));
    }

    private void Execute(Action<InventoryStore, Window> action)
    {
        if (DataContext is not ShellViewModel { Workspace: { } workspace } || Window.GetWindow(this) is not { } owner) return;
        try { action(workspace.Inventory, owner); }
        catch (Exception problem) when (problem is SqliteException or IOException or UnauthorizedAccessException or
            JsonException or ArgumentException or InvalidDataException)
        {
            Feedback.Text = T("InventoryError");
        }
    }
}
