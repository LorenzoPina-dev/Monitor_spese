using ExpenseApp.Application.Common;
using ExpenseApp.Application.DTOs;
using ExpenseApp.Application.Interfaces;
using ExpenseApp.Application.Mapping;
using ExpenseApp.Domain.Entities;
using ExpenseApp.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace ExpenseApp.Application.Services;

/// <inheritdoc cref="ISearchService" />
/// <remarks>
/// I filtri su Date e (Date, CategoryId) sfruttano gli indici B-Tree dedicati definiti in
/// AppDbContext (IX_Expenses_Date, IX_Expenses_Date_CategoryId, IX_Expenses_CategoryId).
///
/// Il filtro testuale libero (Text) opera invece sulla tabella virtuale FTS5 "Expenses_Fts"
/// (tokenizer trigram, creata e mantenuta sincronizzata da <see cref="Infrastructure.Data.ExpensesFtsSchemaInitializer"/>)
/// invece che con un LIKE diretto su Expenses.Title/Description: un indice B-Tree normale non
/// può ottimizzare un "contains" (%testo%, corrispondenza a metà stringa), ma l'indice trigram
/// sì, riducendo il costo da uno scan completo della tabella a una ricerca sostanzialmente
/// indipendente dal numero totale di spese — vedi BuildTextFilteredQuery più sotto e
/// https://www.sqlite.org/fts5.html#the_trigram_tokenizer.
/// </remarks>
public sealed class SearchService : ISearchService
{
    private readonly IAppDbContextFactory _dbContextFactory;

    public SearchService(IAppDbContextFactory dbContextFactory)
    {
        _dbContextFactory = dbContextFactory;
    }

    public async Task<PagedResult<ExpenseDto>> SearchAsync(
        SearchExpensesQuery query,
        CancellationToken cancellationToken = default)
    {
        await using var context = _dbContextFactory.CreateDbContext();

        var filtered = BuildFilteredQuery(context, query);

        var pageNumber = Math.Max(1, query.PageNumber);
        var pageSize = Math.Clamp(query.PageSize, 1, 200);

        var totalCount = await filtered.CountAsync(cancellationToken).ConfigureAwait(false);
        if (totalCount == 0)
        {
            return PagedResult<ExpenseDto>.Empty(pageNumber, pageSize);
        }

        var ordered = ApplySort(filtered, query.SortBy, query.Descending);

        var items = await ordered
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .Join(context.Categories.AsNoTracking(), e => e.CategoryId, c => c.Id, (e, c) => new { Expense = e, Category = c })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var dtos = items.Select(x => x.Expense.ToDto(x.Category)).ToList();

        return new PagedResult<ExpenseDto>(dtos, pageNumber, pageSize, totalCount);
    }

    /// <summary>
    /// Compone dinamicamente le clausole Where a partire dai soli filtri effettivamente
    /// valorizzati in <paramref name="query"/>. Ogni filtro condizionale viene applicato
    /// in ordine di selettività/costo crescente: prima i filtri che sfruttano indici
    /// (Date, CategoryId, range Date+CategoryId), poi quelli senza indice (Amount, Text),
    /// così SQLite può ridurre il working set prima di valutare le condizioni più costose.
    /// </summary>
    private static IQueryable<Expense> BuildFilteredQuery(AppDbContext context, SearchExpensesQuery query)
    {
        // Punto di partenza della query: se c'è un filtro testuale, si parte dalla tabella
        // FTS5 (già ristretta alle sole righe che matchano) invece che dall'intera Expenses —
        // vedi BuildTextFilteredQuery. Tutti i filtri successivi (Date/Month/CategoryId/Amount)
        // si compongono con normale LINQ SOPRA questa base, in entrambi i casi.
        IQueryable<Expense> result = string.IsNullOrWhiteSpace(query.Text)
            ? context.Expenses.AsNoTracking()
            : BuildTextFilteredQuery(context, query.Text.Trim());

        if (query.DateFrom.HasValue)
        {
            var from = query.DateFrom.Value.Date;
            result = result.Where(e => e.Date >= from);
        }

        if (query.DateTo.HasValue)
        {
            var to = query.DateTo.Value.Date;
            result = result.Where(e => e.Date <= to);
        }

        if (query.Month.HasValue)
        {
            // FIX: filtro "mese, indipendentemente dall'anno" (es. tutte le spese di agosto
            // di ogni anno). Non può sfruttare IX_Expenses_Date (che indicizza l'intera data,
            // non la sola componente mese): EF Core Sqlite traduce Date.Month in una funzione
            // SQL (strftime), quindi qui si perde il seek su indice e si passa a una scansione
            // (eventualmente ristretta dal filtro CategoryId/DateFrom/DateTo se presenti,
            // essendo applicati prima). Accettabile: è un filtro raro rispetto alla semplice
            // navigazione cronologica, e comunque limitato dalla paginazione a valle.
            var month = query.Month.Value;
            result = result.Where(e => e.Date.Month == month);
        }

        if (query.CategoryId.HasValue)
        {
            var categoryId = query.CategoryId.Value;
            result = result.Where(e => e.CategoryId == categoryId);
        }

        if (query.MinAmount.HasValue)
        {
            var min = query.MinAmount.Value;
            result = result.Where(e => e.Amount >= min);
        }

        if (query.MaxAmount.HasValue)
        {
            var max = query.MaxAmount.Value;
            result = result.Where(e => e.Amount <= max);
        }

        return result;
    }

    /// <summary>
    /// Punto di partenza della query quando è presente un filtro testuale: interroga la tabella
    /// virtuale FTS5 "Expenses_Fts" (tokenizer trigram, vedi <see cref="Infrastructure.Data.ExpensesFtsSchemaInitializer"/>)
    /// invece di fare un LIKE diretto su Expenses.Title/Description. La query LIKE '%...%' resta
    /// IDENTICA nella forma (stessa sintassi, stessa semantica "contiene ovunque", nessuna nuova
    /// escape rispetto a prima: '%'/'_' nel testo dell'utente restano wildcard, invariato rispetto
    /// alla versione precedente), cambia solo la tabella su cui viene eseguita: SQLite può così
    /// sfruttare l'indice trigram anziché uno scan completo di Expenses.
    ///
    /// EF Core non traduce via LINQ un LIKE su una tabella diversa da quella mappata dall'entità,
    /// quindi qui si usa SQL raw componibile (FromSqlInterpolated, che parametrizza in modo sicuro
    /// il valore interpolato invece di concatenarlo nella stringa SQL): il resto dei filtri in
    /// BuildFilteredQuery si applica poi con normale LINQ SOPRA questa query di partenza, esattamente
    /// come sul percorso senza filtro testuale — nessuna duplicazione della logica di filtro.
    /// </summary>
    private static IQueryable<Expense> BuildTextFilteredQuery(AppDbContext context, string text)
    {
        var pattern = $"%{text}%";

        return context.Expenses
            .FromSqlInterpolated($"""
                SELECT e.* FROM "Expenses" e
                JOIN "Expenses_Fts" f ON f.rowid = e.rowid
                WHERE f.Title LIKE {pattern} OR f.Description LIKE {pattern}
                """)
            .AsNoTracking();
    }

    private static IQueryable<Expense> ApplySort(IQueryable<Expense> query, ExpenseSortField sortBy, bool descending)
    {
        return sortBy switch
        {
            ExpenseSortField.Amount => descending
                ? query.OrderByDescending(e => e.Amount).ThenByDescending(e => e.Date)
                : query.OrderBy(e => e.Amount).ThenBy(e => e.Date),

            ExpenseSortField.Title => descending
                ? query.OrderByDescending(e => e.Title).ThenByDescending(e => e.Date)
                : query.OrderBy(e => e.Title).ThenBy(e => e.Date),

            // Date è il default: è anche l'unico ordinamento pienamente coperto da indice
            // (IX_Expenses_Date / IX_Expenses_Date_CategoryId).
            _ => descending
                ? query.OrderByDescending(e => e.Date)
                : query.OrderBy(e => e.Date),
        };
    }
}
