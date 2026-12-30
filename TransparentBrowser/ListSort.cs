using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;

namespace TransparentBrowser;

/// <summary>Een klik op een kolomtitel sorteert, in elke lijst: eerst A tot Z, dan Z tot A, dan weer de gewone volgorde.</summary>
public static class ListSort
{
    private sealed class State { public GridViewColumn? Column; public object? Title; public bool Down; }

    private static readonly DependencyProperty StateProperty = DependencyProperty.RegisterAttached("State", typeof(State), typeof(ListSort));
    // Volgt ItemsSource: vele lijsten krijgen bij elke verversing nieuwe regels, en de keuze moet dan blijven.
    private static readonly DependencyProperty SourceProperty = DependencyProperty.RegisterAttached("Source", typeof(object), typeof(ListSort), new((list, _) => Apply((ListView)list)));

    public static void Start() => EventManager.RegisterClassHandler(typeof(ListView), ButtonBase.ClickEvent, new RoutedEventHandler(Header_Click));

    private static void Header_Click(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not GridViewColumnHeader { Column: { DisplayMemberBinding: Binding, Header: string } column, Role: not GridViewColumnHeaderRole.Padding }) return;
        var list = (ListView)sender;
        if (list.GetValue(StateProperty) is not State state)
        {
            list.SetValue(StateProperty, state = new State());
            BindingOperations.SetBinding(list, SourceProperty, new Binding(nameof(ItemsControl.ItemsSource)) { Source = list });
        }
        if (state.Column is { } old) old.Header = state.Title;
        if (state.Column != column) (state.Column, state.Title, state.Down) = (column, column.Header, false);
        else if (!state.Down) state.Down = true;
        else state.Column = null;
        if (state.Column is not null) column.Header = $"{state.Title} {(state.Down ? "▼" : "▲")}";
        Apply(list);
        e.Handled = true;
    }

    private static void Apply(ListView list)
    {
        if (list.GetValue(StateProperty) is not State state || CollectionViewSource.GetDefaultView(list.ItemsSource) is not ListCollectionView view) return;
        var path = (state.Column?.DisplayMemberBinding as Binding)?.Path.Path;
        view.LiveSortingProperties.Clear();
        if (path is not null) view.LiveSortingProperties.Add(path); // Een lopende torrent verandert in dezelfde regel en schuift dan mee.
        view.CustomSort = path is null ? null : new ListOrder(row => Read(row, path), state.Down);
        if (view.CanChangeLiveSorting) view.IsLiveSorting = path is not null;
    }

    /// <summary>Leest dezelfde waarde als de kolom: "Naam", "Row.Name" of "[2]".</summary>
    private static object? Read(object? row, string path)
    {
        if (row is ToolRow cells && path.StartsWith('[')) return cells[int.Parse(path.Trim('[', ']'))];
        foreach (var name in path.Split('.')) row = row?.GetType().GetProperty(name)?.GetValue(row);
        return row;
    }
}
