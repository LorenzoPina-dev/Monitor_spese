using ExpenseApp.Application.Common;
using ExpenseApp.Application.DTOs;

namespace ExpenseApp.Application.Interfaces;

/// <summary>
/// Servizio di ricerca full-criteria sullo storico spese (testo libero, intervallo di
/// data, categoria, range di importo). Distinto da IExpenseService per Single Responsibility:
/// IExpenseService gestisce il ciclo di vita (scrittura + transazioni), ISearchService
/// compone query di sola lettura arbitrariamente complesse senza mai toccare lo stato.
/// </summary>
public interface ISearchService
{
    /// <summary>
    /// Esegue la ricerca componendo dinamicamente solo i filtri effettivamente valorizzati
    /// in <paramref name="query"/>, restituendo una pagina di risultati con conteggio totale.
    /// </summary>
    Task<PagedResult<ExpenseDto>> SearchAsync(SearchExpensesQuery query, CancellationToken cancellationToken = default);
}
