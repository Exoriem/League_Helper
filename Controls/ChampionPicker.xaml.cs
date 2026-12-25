using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace LolWpfApp;

/// <summary>Wyszukiwarka championa z podpowiedziami (mysz albo strzałki + Enter).</summary>
public partial class ChampionPicker : UserControl
{
    private bool _updatingText;

    public ChampionPicker() => InitializeComponent();

    public IReadOnlyList<ChampionInfo> Champions { get; set; } = [];

    /// <summary>Wybrany champion; null, gdy wpisany tekst nie wskazuje jednoznacznie championa.</summary>
    public ChampionInfo? Selected { get; private set; }

    public event EventHandler? SelectedChanged;

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_updatingText) return;

        var text = SearchBox.Text.Trim();
        // Zmiana tekstu unieważnia poprzedni wybór, żeby nie dodać nie tego championa
        Select(Champions.FirstOrDefault(c => c.Name.Equals(text, StringComparison.CurrentCultureIgnoreCase)));
        ShowSuggestions(text);
    }

    private void ShowSuggestions(string text)
    {
        var matches = Champions
            .Where(c => c.Name.Contains(text, StringComparison.CurrentCultureIgnoreCase))
            .OrderByDescending(c => c.Name.StartsWith(text, StringComparison.CurrentCultureIgnoreCase))
            .ThenBy(c => c.Name)
            .ToList();
        Suggestions.ItemsSource = matches;
        Suggestions.SelectedIndex = matches.Count > 0 ? 0 : -1;
        SuggestionsPopup.IsOpen = text.Length > 0 && matches.Count > 0;
    }

    private void SearchBox_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) =>
        Dispatcher.BeginInvoke(SearchBox.SelectAll);

    private void SearchBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down when !SuggestionsPopup.IsOpen:
                ShowSuggestions("");
                SuggestionsPopup.IsOpen = Suggestions.HasItems;
                break;
            case Key.Down or Key.Up:
                int step = e.Key == Key.Down ? 1 : -1;
                Suggestions.SelectedIndex = Math.Clamp(Suggestions.SelectedIndex + step, 0, Suggestions.Items.Count - 1);
                Suggestions.ScrollIntoView(Suggestions.SelectedItem);
                break;
            case Key.Enter when SuggestionsPopup.IsOpen:
                Commit(Suggestions.SelectedItem as ChampionInfo);
                break;
            case Key.Escape when SuggestionsPopup.IsOpen:
                SuggestionsPopup.IsOpen = false;
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private void Suggestions_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(Suggestions, (DependencyObject)e.OriginalSource) is ListBoxItem item)
            Commit(item.DataContext as ChampionInfo);
    }

    private void Commit(ChampionInfo? champion)
    {
        if (champion == null) return;
        SuggestionsPopup.IsOpen = false;

        _updatingText = true;
        SearchBox.Text = champion.Name;
        SearchBox.CaretIndex = champion.Name.Length;
        _updatingText = false;

        Select(champion);
    }

    private void Select(ChampionInfo? champion)
    {
        if (Selected == champion) return;
        Selected = champion;
        SelectedChanged?.Invoke(this, EventArgs.Empty);
    }
}
