namespace ExpenseApp.Application.DTOs;

/// <summary>
/// Rappresentazione a sola lettura di un <see cref="ExpenseApp.Domain.Entities.Budget"/>,
/// arricchita con il nome/colore categoria (per il rendering diretto in UI) e con
/// <see cref="SpentAmount"/>, ricavato da MonthlySummary della stessa combinazione
/// (Year, Month, CategoryId) — 0 se non esiste ancora nessuna spesa per quel bucket.
/// È il DTO che alimenta il Bullet Graph (barra di avanzamento budget) in AnalyticsPage.
/// </summary>
public sealed record BudgetDto(
    Guid Id,
    Guid CategoryId,
    string CategoryName,
    string CategoryColorHex,
    int Year,
    int Month,
    decimal LimitAmount,
    decimal SpentAmount)
{
    /// <summary>
    /// Percentuale di avanzamento (0.0 - 1.0+, NON clampata: un valore &gt; 1 indica
    /// sforamento del budget). La UI decide come clampare/colorare (vedi
    /// AnalyticsViewModel.BuildBudgetItems: verde/giallo/rosso in base a questa soglia).
    /// </summary>
    public double ProgressRatio => LimitAmount <= 0 ? 0d : (double)(SpentAmount / LimitAmount);
}
