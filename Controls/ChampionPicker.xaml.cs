using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;

namespace LolWpfApp;

/// <summary>
/// Wybór championa: kliknięcie rozwija siatkę wszystkich postaci, a pisanie ją zawęża.
/// Tekst jest tylko filtrem - wybór zmienia dopiero kliknięcie kafelka lub Enter.
/// </summary>
public partial class ChampionPicker : UserControl
{
    private bool _updatingText;

    public ChampionPicker()
    {
        InitializeComponent();
        Loaded += AttachToWindow;
        IsVisibleChanged += (_, _) => { if (!IsVisible) ListPopup.IsOpen = false; };
    }

    /// <summary>
    /// Lista sama pilnuje zamykania po kliknięciu obok. Popup.StaysOpen=False polega na przechwyceniu myszy,
    /// które pole tekstowe zaraz po otwarciu zabiera, i kliknięcia obok przestają zamykać listę.
    /// </summary>
    private void AttachToWindow(object sender, RoutedEventArgs e)
    {
        Loaded -= AttachToWindow; // Loaded wraca przy każdym powrocie na zakładkę
        var window = Window.GetWindow(this)!;
        window.PreviewMouseDown += (_, _) =>
        {
            if (!SearchBox.IsMouseOver && !ListPopup.Child.IsMouseOver) ListPopup.IsOpen = false;
        };
        window.Deactivated += (_, _) => ListPopup.IsOpen = false;
        window.SizeChanged += (_, _) => ListPopup.IsOpen = false;

        // Pasek tytułu nie wysyła zwykłych zdarzeń myszy
        const int WM_NCLBUTTONDOWN = 0xA1;
        HwndSource.FromHwnd(new WindowInteropHelper(window).Handle)?.AddHook((IntPtr _, int message, IntPtr _, IntPtr _, ref bool _) =>
        {
            if (message == WM_NCLBUTTONDOWN) ListPopup.IsOpen = false;
            return IntPtr.Zero;
        });
    }

    public IReadOnlyList<ChampionInfo> Champions { get; set; } = [];
    public ChampionInfo? Selected { get; private set; }

    public event EventHandler? SelectedChanged;

    /// <summary>Champion kliknięty na liście (także ten sam co poprzednio).</summary>
    public event EventHandler<ChampionInfo>? Picked;
    public event EventHandler? Closed;

    /// <summary>Czyści pole wyszukiwania i rozwija pełną listę. Wybór się nie zmienia, dopóki nie wskaże się innego championa.</summary>
    public void Open()
    {
        SearchBox.Focus();
        SetText("");
        ShowList("");
    }

    public void Clear()
    {
        Select(null);
        SetText("");
    }

    private void ShowList(string text)
    {
        var filter = Letters(text);
        var matches = Champions
            .Select(c => (Champion: c, Key: Letters(c.Name)))
            .Where(x => x.Key.Contains(filter))
            .OrderByDescending(x => x.Key.StartsWith(filter))
            .Select(x => x.Champion)
            .ToList();

        ChampionList.ItemsSource = matches;
        ChampionList.SelectedItem = filter.Length == 0 ? Selected : matches.FirstOrDefault();
        EmptyText.Text = matches.Count > 0 ? ""
            : Champions.Count == 0 ? "Start the League client to load champions." : "No champion found.";
        ListPopup.IsOpen = true;
        if (ChampionList.SelectedItem != null) ChampionList.ScrollIntoView(ChampionList.SelectedItem);
    }

    /// <summary>Same litery i cyfry bez wielkości i akcentów: "Kha'Zix" -> "khazix", "Lee Sin" -> "leesin".</summary>
    private static string Letters(string text) => string.Concat(text
        .Normalize(NormalizationForm.FormD)
        .Where(c => char.IsLetterOrDigit(c) && CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
        .Select(char.ToLowerInvariant));

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_updatingText) ShowList(SearchBox.Text);
    }

    private void SearchBox_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!ListPopup.IsOpen) Open();
    }

    private void SearchBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!ListPopup.IsOpen)
        {
            if (e.Key is not (Key.Down or Key.Enter)) return;
            Open();
            e.Handled = true;
            return;
        }

        switch (e.Key)
        {
            case Key.Left: Move(-1); break;
            case Key.Right: Move(1); break;
            case Key.Up: Move(-Columns); break;
            case Key.Down: Move(Columns); break;
            case Key.Enter: Commit(ChampionList.SelectedItem as ChampionInfo); break;
            case Key.Escape: ListPopup.IsOpen = false; break;
            case Key.Tab: ListPopup.IsOpen = false; return;
            default: return;
        }
        e.Handled = true;
    }

    private int Columns
    {
        get
        {
            if (ChampionList.ItemContainerGenerator.ContainerFromIndex(0) is not ListBoxItem { ActualWidth: > 0 } item
                || System.Windows.Media.VisualTreeHelper.GetParent(item) is not WrapPanel panel) return 1;
            return Math.Max(1, (int)(panel.ActualWidth / item.ActualWidth));
        }
    }

    private void Move(int step)
    {
        int count = ChampionList.Items.Count;
        if (count == 0) return;
        int index = ChampionList.SelectedIndex;
        ChampionList.SelectedIndex = index < 0 ? 0 : Math.Clamp(index + step, 0, count - 1);
        ChampionList.ScrollIntoView(ChampionList.SelectedItem);
    }

    private void ChampionList_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(ChampionList, (DependencyObject)e.OriginalSource) is ListBoxItem item)
            Commit(item.DataContext as ChampionInfo);
    }

    private void Commit(ChampionInfo? champion)
    {
        if (champion == null) return;
        Select(champion);
        Picked?.Invoke(this, champion);
        ListPopup.IsOpen = false;
    }

    private void ListPopup_Closed(object? sender, EventArgs e)
    {
        // Pole zawsze pokazuje faktyczny wybór, a nie porzucony tekst filtra
        SetText(Selected?.Name ?? "");
        Closed?.Invoke(this, EventArgs.Empty);
    }

    private void SetText(string text)
    {
        _updatingText = true;
        SearchBox.Text = text;
        SearchBox.CaretIndex = text.Length;
        _updatingText = false;
    }

    private void Select(ChampionInfo? champion)
    {
        if (Selected == champion) return;
        Selected = champion;
        SelectedChanged?.Invoke(this, EventArgs.Empty);
    }
}
