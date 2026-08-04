using ExpenseApp.Application.Common;
using ExpenseApp.Application.DTOs;

namespace ExpenseApp.Application.Interfaces;

/// <summary>
/// Servizio applicativo per la gestione dei budget mensili per categoria. Alimenta il
/// Bullet Graph (barra di avanzamento) in AnalyticsPage: ogni BudgetDto restituito include
/// sia il limite impostato dall'utente sia la spesa reale già sostenuta (da MonthlySummary),
/// così la UI non deve incrociare due chiamate separate.
/// </summary>
public interface IBudgetService
{
    /// <summary>
    /// Tutti i budget impostati per un mese/anno, con la spesa reale già calcolata.
    /// Include SOLO le categorie per cui l'utente ha esplicitamente impostato un budget
    /// (nessuna riga automatica per le altre categorie).
    /// </summary>
    Task<IReadOnlyList<BudgetDto>> GetBudgetsForMonthAsync(int year, int month, CancellationToken cancellationToken = default);

    /// <summary>
    /// Crea o aggiorna (upsert) il budget di una categoria per un mese/anno: se esiste già
    /// un budget per quella combinazione, ne aggiorna il limite; altrimenti ne crea uno nuovo.
    /// </summary>
    Task<Result<BudgetDto>> SetBudgetAsync(Guid categoryId, int year, int month, decimal limitAmount, CancellationToken cancellationToken = default);

    Task<Result> DeleteBudgetAsync(Guid budgetId, CancellationToken cancellationToken = default);
}
