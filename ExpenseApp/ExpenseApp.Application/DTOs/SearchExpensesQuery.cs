using ExpenseApp.Application.Interfaces;

namespace ExpenseApp.Application.DTOs;


/// <summary>
/// Campo su cui ordinare i risultati di ricerca. Limitato a colonne indicizzate o comunque
/// economiche da ordinare (Date sfrutta IX_Expenses_Date / IX_Expenses_Date_CategoryId;
/// Amount e Title non sono indicizzati ma operano comunque solo sulla pagina corrente
/// grazie a Skip/Take applicato lato server prima della materializzazione).
/// </summary>
public enum ExpenseSortField
{
    Date,
    Amount,
    Title
}

/// <summary>
/// Rappresenta tutti i criteri di filtro/ordinamento/paginazione per la ricerca di spese.
/// Ogni filtro è opzionale (null = "non applicare"): <see cref="ISearchService"/> costruisce
/// dinamicamente la IQueryable componendo solo le clausole Where effettivamente richieste,
/// per non penalizzare le query semplici (es. solo range di data) con condizioni superflue.
/// </summary>
public sealed record SearchExpensesQuery(
    string? Text = null,
    DateTime? DateFrom = null,
    DateTime? DateTo = null,
    Guid? CategoryId = null,
    decimal? MinAmount = null,
    decimal? MaxAmount = null,
    ExpenseSortField SortBy = ExpenseSortField.Date,
    bool Descending = true,
    int PageNumber = 1,
    int PageSize = 50);
