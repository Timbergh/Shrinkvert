using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Shrinkvert.Core;

namespace Shrinkvert.App;

enum OptionsMode { Convert, Compress }

internal partial class OptionsWindow : Window
{
    sealed record Choice(string Name, Format? Format)
    {
        public override string ToString() => Name;
    }

    readonly OptionsMode _mode;
    readonly Action<Format?, long?> _confirm;

    public OptionsWindow(IReadOnlyList<string> paths, OptionsMode mode, Action<Format?, long?> confirm)
    {
        InitializeComponent();
        _mode = mode;
        _confirm = confirm;
        Title = mode == OptionsMode.Convert ? "Convert" : "Compress";
        Confirm.Content = Title;
        Summary.Text = Selection.Describe(paths);
        AmountLabel.Content = "_Maximum size"
            + (paths.Count > 1 ? " per file" : "")
            + (mode == OptionsMode.Convert ? " (optional)" : "");

        Options.ItemsSource = Choices(paths, mode);
        Options.SelectedIndex = 0;
        if (mode == OptionsMode.Compress) Amount.Text = Formats.KindOf(paths[0]) == FileKind.Image ? "1" : "10";
        Loaded += (_, _) =>
        {
            if (mode == OptionsMode.Convert)
            {
                Options.Focus();
                return;
            }
            Amount.Focus();
            Amount.SelectAll();
        };
    }

    static List<Choice> Choices(IReadOnlyList<string> paths, OptionsMode mode)
    {
        var perFile = paths.Select(Formats.AllTargets).ToList();
        var shared = perFile.Aggregate((a, b) => [.. a.Intersect(b)]);
        if (shared.Count == 0 && mode == OptionsMode.Convert) shared = [.. perFile.SelectMany(f => f).Distinct()];
        var choices = shared.Select(f => new Choice(f.Name, f)).ToList();
        if (mode == OptionsMode.Compress) choices.Insert(0, new("Automatic", null));
        return choices;
    }

    double? EnteredAmount =>
        double.TryParse(Amount.Text.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value)
        && value is > 0 and < 1_000_000 ? value : null;

    bool IsValid => EnteredAmount is not null || _mode == OptionsMode.Convert && string.IsNullOrWhiteSpace(Amount.Text);

    void OnAmountChanged(object sender, TextChangedEventArgs e) => Confirm.IsEnabled = IsValid;

    void OnConfirm(object sender, RoutedEventArgs e)
    {
        if (!IsValid || Options.SelectedItem is not Choice choice) return;
        var unit = long.Parse((string)((ComboBoxItem)Unit.SelectedItem).Tag, CultureInfo.InvariantCulture);
        long? maxBytes = EnteredAmount is { } amount ? Math.Max(1, (long)(amount * unit)) : null;
        _confirm(choice.Format, maxBytes);
        Close();
    }

    void OnCancel(object sender, RoutedEventArgs e) => Close();
}
