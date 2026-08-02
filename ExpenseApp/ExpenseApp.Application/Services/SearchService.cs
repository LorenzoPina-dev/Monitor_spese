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
/// Il filtro testuale libero (Text) opera invece su Title/Description tramite LIKE:
/// SQLite non può usare un indice B-Tree per un "contains" (%testo%), quindi su dataset
/// molto grandi (30.000+ righe) è la clausola più costosa dei filtri disponibili.
/// Se in futuro la ricerca testuale diventasse il caso d'uso dominante, l'estensione
/// naturale è affiancare una tabella virtuale SQLite FTS5 (full-text index) collegata
/// a Expenses tramite trigger, mantenendo però invariata la firma di ISearchService.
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
        IQueryable<Expense> result = context.Expenses.AsNoTracking();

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

        if (!string.IsNullOrWhiteSpace(query.Text))
        {
            var pattern = $"%{query.Text.Trim()}%";
            result = result.Where(e => EF.Functions.Like(e.Title, pattern) ||
                                        (e.Description != null && EF.Functions.Like(e.Description, pattern)));
        }

        return result;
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
