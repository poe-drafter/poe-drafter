namespace PoESlotOptimizer.App.Services;

/// <summary>
/// Pure data-only model for Avalonia DataGrid column headers.
/// Using a data object + DataTemplate in App.axaml ensures Avalonia instantiates a fresh
/// TextBlock per ContentPresenter instead of sharing a single Visual instance across column
/// drag-reorders, tab switches, or re-layouts (which throws InvalidOperationException:
/// "already has a visual parent ContentPresenter").
/// </summary>
public sealed class ColumnHeaderInfo
{
    public string Text { get; set; } = "";
    public string Tip { get; set; } = "";

    public override string ToString() => Text;
}
