using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static BambuPulse.App.Controls.UserMessages;

namespace BambuPulse.App.Controls;

internal sealed class DataEditor : Window
{
    private readonly StackPanel fields = new() { Margin = new Thickness(20, 8, 20, 16) };
    private readonly DockPanel content = new();

    internal DataEditor(Window owner, string title)
    {
        Owner = owner;
        Title = title;
        Width = 465;
        MaxHeight = Math.Min(720, SystemParameters.WorkArea.Height - 40);
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Surface");
        SetResourceReference(ForegroundProperty, "Ink");
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 14;
        Content = content;
    }

    internal TextBox Field(string key, string value)
    {
        var box = new TextBox { Text = value, MaxLength = 1000 };
        fields.Children.Add(new Label { Content = T(key), Target = box });
        fields.Children.Add(box);
        return box;
    }

    internal void AddColorPicker(TextBox color)
    {
        var picker = new Button { Content = T("PickColor"), HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 6, 0, 0) };
        picker.Click += (_, _) =>
        {
            var choices = new System.Windows.Forms.ColorDialog { FullOpen = true };
            using (choices)
            {
                if (choices.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                    color.Text = $"#{choices.Color.R:X2}{choices.Color.G:X2}{choices.Color.B:X2}";
            }
        };
        fields.Children.Add(picker);
    }

    internal bool Accept(Func<bool> validate)
    {
        var footer = new StackPanel { Margin = new Thickness(20, 0, 20, 18) };
        var feedback = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 6) };
        feedback.SetResourceReference(TextBlock.ForegroundProperty, "Warm");
        footer.Children.Add(feedback);
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = T("Cancel"), IsCancel = true, Margin = new Thickness(0, 0, 8, 0) };
        var save = new Button { Content = T("Save"), IsDefault = true };
        save.Click += (_, _) =>
        {
            if (validate()) DialogResult = true;
            else feedback.Text = T("InvalidForm");
        };
        buttons.Children.Add(cancel);
        buttons.Children.Add(save);
        footer.Children.Add(buttons);
        DockPanel.SetDock(footer, Dock.Bottom);
        content.Children.Add(footer);
        content.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = fields });
        return ShowDialog() == true;
    }

    internal void Display(string text)
    {
        var view = new TextBox { Text = text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 480, Margin = new Thickness(20) };
        content.Children.Add(view);
        ShowDialog();
    }
}
