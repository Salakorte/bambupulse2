using System.Windows;

namespace BambuPulse.App.Controls;

internal static class UserMessages
{
    internal static string T(string key) => Application.Current.TryFindResource(key) as string ?? key;

    internal static bool Confirm(Window owner, string key, string? detail = null) =>
        MessageBox.Show(owner, detail is null ? T(key) : string.Format(T(key), detail), "BambuPulse",
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
}
