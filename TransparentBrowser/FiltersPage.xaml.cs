using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace TransparentBrowser;

/// <summary>Je eigen regels voor de adblocker, in een tabblad.</summary>
public partial class FiltersPage : UserControl
{
    private readonly FilterListStore _lists;
    private readonly Func<Task> _saved;
    private string _stored = "";

    /// <summary>Er staat iets anders dan wat bewaard is.</summary>
    public event Action<bool>? Edited;

    /// <param name="saved">Laadt de regels opnieuw, zodat ze meteen gelden.</param>
    public FiltersPage(FilterListStore lists, Func<Task> saved)
    {
        (_lists, _saved) = (lists, saved);
        InitializeComponent();
        Reload();
    }

    private bool Changed => FiltersBox.Text.ReplaceLineEndings("\n") != _stored;

    /// <summary>Er kwam een regel bij of ging er een weg via de rechtermuisknop. Waar je zelf mee bezig bent, blijft staan.</summary>
    public void Refresh()
    {
        if (!Changed) { Reload(); return; }
        var now = _lists.ReadOwn().ReplaceLineEndings("\n");
        if (now == _stored) return;
        int at = FiltersBox.CaretIndex;
        FiltersBox.Text = FilterListStore.Merge(_stored, now, FiltersBox.Text);
        FiltersBox.CaretIndex = Math.Min(at, FiltersBox.Text.Length);
        _stored = now;
        Show();
    }

    private void Reload()
    {
        _stored = _lists.ReadOwn().ReplaceLineEndings("\n");
        FiltersBox.Text = _stored;
        Show();
    }

    private void Filters_Changed(object sender, TextChangedEventArgs e) => Show();

    private void Show(string before = "")
    {
        bool changed = Changed;
        SaveFiltersButton.IsEnabled = RevertButton.IsEnabled = changed;
        var (count, wrong) = FilterListStore.Check(FiltersBox.Text);
        FilterState.Text = before + $"{count} {(count == 1 ? "filter" : "filters")}."
            + (wrong.Count == 0 ? "" : $" FreeW3 does not understand line {string.Join(", ", wrong.Take(8))}{(wrong.Count > 8 ? " and more" : "")}; {(wrong.Count == 1 ? "it is" : "they are")} skipped.")
            + (changed ? " Not saved yet." : "");
        Edited?.Invoke(changed);
    }

    private async void Save_Click(object sender, RoutedEventArgs e) => await SaveAsync();

    private async Task SaveAsync()
    {
        if (!Changed) return;
        try { Refresh(); _lists.WriteOwn(FiltersBox.Text); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException) { FilterState.Text = $"Could not save: {ex.Message}"; return; }
        _stored = FiltersBox.Text.ReplaceLineEndings("\n");
        await _saved();
        Show("Saved. ");
    }

    private void Revert_Click(object sender, RoutedEventArgs e) => Reload();

    private async void Page_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.S || Keyboard.Modifiers != ModifierKeys.Control) return;
        e.Handled = true;
        await SaveAsync();
    }
}
