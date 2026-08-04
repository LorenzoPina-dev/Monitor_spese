namespace ExpenseApp.UI.ViewModels;

/// <summary>
/// Singola cella della Heatmap del calendario (AnalyticsPage). Include anche i giorni di
/// "riempimento" prima del primo/dopo l'ultimo giorno del mese (<see cref="IsInCurrentMonth"/>
/// = false), necessari per allineare correttamente la griglia a 7 colonne (Lun-Dom) qualunque
/// sia il giorno della settimana in cui cade il primo del mese.
/// </summary>
public sealed class HeatmapDayItem
{
    public DateTime Date { get; init; }
    public decimal Amount { get; init; }
    public bool IsInCurrentMonth { get; init; }
    public bool HasSpending { get; init; }

    /// <summary>Colore di sfondo della cella, già calcolato in base all'intensità della spesa.</summary>
    public Color CellColor { get; init; } = Colors.Transparent;

    /// <summary>Colore del testo del numero del giorno (bianco su celle scure, altrimenti grigio scuro).</summary>
    public Color TextColor { get; init; } = Colors.Black;

    public string DayLabel => Date.Day.ToString();
}
