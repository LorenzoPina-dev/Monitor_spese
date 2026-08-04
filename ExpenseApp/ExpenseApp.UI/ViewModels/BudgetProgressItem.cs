namespace ExpenseApp.UI.ViewModels;

/// <summary>
/// Modello di presentazione per una riga del Bullet Graph (barra di avanzamento budget)
/// in AnalyticsPage. Deriva da <see cref="ExpenseApp.Application.DTOs.BudgetDto"/> ma
/// aggiunge campi già pronti per il binding diretto (colore soglia, larghezza barra
/// clampata) così la View non contiene alcuna logica di calcolo.
/// </summary>
public sealed class BudgetProgressItem
{
    public required Guid BudgetId { get; init; }
    public required Guid CategoryId { get; init; }
    public required string CategoryName { get; init; }
    public required decimal LimitAmount { get; init; }
    public required decimal SpentAmount { get; init; }

    /// <summary>Rapporto speso/limite, NON clampato: può superare 1.0 in caso di sforamento.</summary>
    public required double ProgressRatio { get; init; }

    /// <summary>
    /// Rapporto clampato a [0,1], pensato per il binding diretto a WidthRequest/larghezza
    /// proporzionale della barra di riempimento (una barra non può visivamente "sforare"
    /// il proprio contenitore, anche quando il budget è stato superato).
    /// </summary>
    public double ClampedProgressRatio => Math.Min(1.0, ProgressRatio);

    /// <summary>
    /// Colore semaforico della barra: verde sotto il 75% del budget, giallo tra 75% e 100%,
    /// rosso oltre il 100% (sforamento). Soglie fisse, coerenti con l'uso comune dei Bullet
    /// Graph come indicatore "a colpo d'occhio" citato dalla richiesta originale.
    /// </summary>
    public Color StatusColor => ProgressRatio switch
    {
        >= 1.0 => Color.FromArgb("#F44336"), // rosso: budget superato
        >= 0.75 => Color.FromArgb("#FF9800"), // giallo/arancio: in avvicinamento alla soglia
        _ => Color.FromArgb("#4CAF50") // verde: sotto controllo
    };

    public string ProgressLabel => $"{SpentAmount:C} / {LimitAmount:C} ({ProgressRatio:P0})";
}
