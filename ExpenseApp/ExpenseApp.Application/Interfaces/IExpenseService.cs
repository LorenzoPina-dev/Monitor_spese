using ExpenseApp.Application.Common;
using ExpenseApp.Application.DTOs;

namespace ExpenseApp.Application.Interfaces;

/// <summary>
/// Servizio applicativo per il ciclo di vita CRUD delle spese. È l'UNICO punto di ingresso
/// autorizzato a scrivere sulla tabella Expenses: ogni Add/Update/Delete aggiorna, nella
/// STESSA transazione DB, anche il bucket MonthlySummary corrispondente, garantendo che i
/// grafici (che leggono solo MonthlySummaries) non vedano mai uno stato incoerente.
/// </summary>
public interface IExpenseService
{
    /// <summary>
    /// Crea una nuova spesa e incrementa atomicamente la MonthlySummary del mese/categoria
    /// di destinazione (creandola se è il primo movimento per quella combinazione).
    /// </summary>
    Task<Result<ExpenseDto>> AddExpenseAsync(CreateExpenseRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Aggiorna una spesa esistente. Se importo, mese o categoria cambiano, sposta
    /// atomicamente il valore tra le MonthlySummary di origine e destinazione.
    /// </summary>
    Task<Result<ExpenseDto>> UpdateExpenseAsync(Guid expenseId, UpdateExpenseRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Elimina una spesa e decrementa atomicamente la MonthlySummary corrispondente.
    /// </summary>
    Task<Result> DeleteExpenseAsync(Guid expenseId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Recupera una singola spesa per Id, oppure null se non esiste (nessuna eccezione:
    /// "non trovato" è un esito atteso, non un errore).
    /// </summary>
    Task<ExpenseDto?> GetByIdAsync(Guid expenseId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Elenco spese paginato, ordinato per data decrescente (le più recenti prime),
    /// pensato per la lista principale dell'app con scroll infinito.
    /// </summary>
    Task<PagedResult<ExpenseDto>> GetExpensesPagedAsync(int pageNumber, int pageSize, CancellationToken cancellationToken = default);

    /// <summary>
    /// Elenco spese paginato filtrato per intervallo di data, sfrutta direttamente
    /// IX_Expenses_Date / IX_Expenses_Date_CategoryId.
    /// </summary>
    Task<PagedResult<ExpenseDto>> GetExpensesByDateRangeAsync(
        DateTime dateFrom,
        DateTime dateTo,
        int pageNumber,
        int pageSize,
        CancellationToken cancellationToken = default);
}
