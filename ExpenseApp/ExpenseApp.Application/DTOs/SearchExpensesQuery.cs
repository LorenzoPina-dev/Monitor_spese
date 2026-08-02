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
///
/// <see cref="Month"/> è VOLUTAMENTE indipendente da <see cref="DateFrom"/>/<see cref="DateTo"/>:
/// filtra sulla sola componente "mese" della data (1-12), su QUALUNQUE anno, per supportare
/// ricerche del tipo "tutte le spese di agosto, di ogni anno" — cosa che un range DateFrom/DateTo
/// (che copre un intervallo contiguo) non può esprimere da solo. Se combinato con DateFrom/DateTo
/// (es. filtro Anno impostato in UI), i due criteri si applicano insieme in AND, restringendo
/// ulteriormente allo specifico mese di quell'anno.
/// </summary>
public sealed record SearchExpensesQuery(
    string? Text = null,
    DateTime? DateFrom = null,
    DateTime? DateTo = null,
    int? Month = null,
    Guid? CategoryId = null,
    decimal? MinAmount = null,
    decimal? MaxAmount = null,
    ExpenseSortField SortBy = ExpenseSortField.Date,
    bool Descending = true,
    int PageNumber = 1,
    int PageSize = 50);
