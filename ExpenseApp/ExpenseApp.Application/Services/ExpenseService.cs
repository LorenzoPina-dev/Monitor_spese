using ExpenseApp.Application.Common;
using ExpenseApp.Application.DTOs;
using ExpenseApp.Application.Interfaces;
using ExpenseApp.Application.Mapping;
using ExpenseApp.Domain.Entities;
using ExpenseApp.Domain.Exceptions;
using ExpenseApp.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace ExpenseApp.Application.Services;

/// <inheritdoc cref="IExpenseService" />
/// <remarks>
/// Ogni metodo di scrittura (Add/Update/Delete) apre una transazione DB esplicita che
/// racchiude SEMPRE due operazioni: la modifica della riga in Expenses e l'aggiornamento
/// del bucket MonthlySummary corrispondente. Se una delle due fallisce, l'intera
/// transazione viene annullata: non può mai esistere uno stato in cui una spesa è
/// stata scritta ma l'aggregato mensile no (o viceversa), che è esattamente l'invariante
/// che permette ai grafici di fidarsi ciecamente di MonthlySummaries.
/// </remarks>
public sealed class ExpenseService : IExpenseService
{
    private readonly IAppDbContextFactory _dbContextFactory;

    public ExpenseService(IAppDbContextFactory dbContextFactory)
    {
        _dbContextFactory = dbContextFactory;
    }

    public async Task<Result<ExpenseDto>> AddExpenseAsync(
        CreateExpenseRequest request,
        CancellationToken cancellationToken = default)
    {
        await using var context = _dbContextFactory.CreateDbContext();

        // FIX: i PRAGMA (in particolare journal_mode=WAL) vanno impostati PRIMA di aprire
        // la transazione esplicita sottostante: SQLite rifiuta di cambiare journal_mode
        // mentre una transazione è già attiva ("cannot change into wal mode from within a
        // transaction"). Senza questa chiamata, l'override di SaveChangesAsync in AppDbContext
        // tentava comunque di applicare il pragma più avanti, ma essendo ormai dentro la
        // transazione aperta qui sotto, falliva sempre, impedendo qualunque nuova spesa.
        await context.EnsurePragmasAsync(cancellationToken).ConfigureAwait(false);

        await using var transaction = await context.Database
            .BeginTransactionAsync(cancellationToken)
            .ConfigureAwait(false);

        try
        {
            var category = await context.Categories
                .FirstOrDefaultAsync(c => c.Id == request.CategoryId, cancellationToken)
                .ConfigureAwait(false);

            if (category is null)
            {
                return Result.Failure<ExpenseDto>("La categoria selezionata non esiste più.");
            }

            Expense expense;
            try
            {
                expense = Expense.Create(
                    request.Amount,
                    request.Title,
                    request.Description,
                    request.Date,
                    request.CategoryId);
            }
            catch (DomainException ex)
            {
                return Result.Failure<ExpenseDto>(ex.Message);
            }

            context.Expenses.Add(expense);

            var summary = await GetOrCreateSummaryAsync(
                context, expense.Date.Year, expense.Date.Month, expense.CategoryId, cancellationToken)
                .ConfigureAwait(false);

            summary.ApplyExpenseAdded(expense.Amount);

            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

            return Result.Success(expense.ToDto(category));
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            throw;
        }
    }

    public async Task<Result<ExpenseDto>> UpdateExpenseAsync(
        Guid expenseId,
        UpdateExpenseRequest request,
        CancellationToken cancellationToken = default)
    {
        await using var context = _dbContextFactory.CreateDbContext();

        // Vedi commento in AddExpenseAsync: i PRAGMA vanno applicati prima della transazione.
        await context.EnsurePragmasAsync(cancellationToken).ConfigureAwait(false);

        await using var transaction = await context.Database
            .BeginTransactionAsync(cancellationToken)
            .ConfigureAwait(false);

        try
        {
            var expense = await context.Expenses
                .FirstOrDefaultAsync(e => e.Id == expenseId, cancellationToken)
                .ConfigureAwait(false);

            if (expense is null)
            {
                return Result.Failure<ExpenseDto>("Spesa non trovata.");
            }

            var newCategory = await context.Categories
                .FirstOrDefaultAsync(c => c.Id == request.CategoryId, cancellationToken)
                .ConfigureAwait(false);

            if (newCategory is null)
            {
                return Result.Failure<ExpenseDto>("La categoria selezionata non esiste più.");
            }

            // Catturiamo il "vecchio" bucket di appartenenza PRIMA di applicare le modifiche
            // all'entità: ci servirà per capire se la spesa deve migrare tra due
            // MonthlySummary diversi oppure restare nello stesso bucket con solo un delta.
            var oldYear = expense.Date.Year;
            var oldMonth = expense.Date.Month;
            var oldCategoryId = expense.CategoryId;
            var oldAmount = expense.Amount;

            try
            {
                expense.ApplyChanges(
                    request.Amount,
                    request.Title,
                    request.Description,
                    request.Date,
                    request.CategoryId);
            }
            catch (DomainException ex)
            {
                return Result.Failure<ExpenseDto>(ex.Message);
            }

            var newYear = expense.Date.Year;
            var newMonth = expense.Date.Month;
            var newCategoryId = expense.CategoryId;

            var sameBucket = oldYear == newYear && oldMonth == newMonth && oldCategoryId == newCategoryId;

            if (sameBucket)
            {
                // Nessuna migrazione tra bucket: applichiamo solo la differenza di importo,
                // evitando un remove+add che genererebbe due scritture invece di una.
                var delta = expense.Amount - oldAmount;
                if (delta != 0m)
                {
                    var summary = await GetOrCreateSummaryAsync(
                        context, newYear, newMonth, newCategoryId, cancellationToken)
                        .ConfigureAwait(false);

                    summary.ApplyAmountDelta(delta);
                }
            }
            else
            {
                // Migrazione tra bucket: decrementa quello di origine, incrementa (creandolo
                // se necessario) quello di destinazione.
                var oldSummary = await context.MonthlySummaries
                    .FirstOrDefaultAsync(
                        ms => ms.Year == oldYear && ms.Month == oldMonth && ms.CategoryId == oldCategoryId,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (oldSummary is not null)
                {
                    oldSummary.ApplyExpenseRemoved(oldAmount);
                }

                var newSummary = await GetOrCreateSummaryAsync(
                    context, newYear, newMonth, newCategoryId, cancellationToken)
                    .ConfigureAwait(false);

                newSummary.ApplyExpenseAdded(expense.Amount);
            }

            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

            return Result.Success(expense.ToDto(newCategory));
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            throw;
        }
    }

    public async Task<Result> DeleteExpenseAsync(Guid expenseId, CancellationToken cancellationToken = default)
    {
        await using var context = _dbContextFactory.CreateDbContext();

        // Vedi commento in AddExpenseAsync: i PRAGMA vanno applicati prima della transazione.
        await context.EnsurePragmasAsync(cancellationToken).ConfigureAwait(false);

        await using var transaction = await context.Database
            .BeginTransactionAsync(cancellationToken)
            .ConfigureAwait(false);

        try
        {
            var expense = await context.Expenses
                .FirstOrDefaultAsync(e => e.Id == expenseId, cancellationToken)
                .ConfigureAwait(false);

            if (expense is null)
            {
                return Result.Failure("Spesa non trovata.");
            }

            var summary = await context.MonthlySummaries
                .FirstOrDefaultAsync(
                    ms => ms.Year == expense.Date.Year
                          && ms.Month == expense.Date.Month
                          && ms.CategoryId == expense.CategoryId,
                    cancellationToken)
                .ConfigureAwait(false);

            summary?.ApplyExpenseRemoved(expense.Amount);

            context.Expenses.Remove(expense);

            // Pulizia: se il bucket è tornato a zero spese, lo rimuoviamo del tutto invece
            // di lasciare in MonthlySummaries una riga "vuota" che i grafici dovrebbero
            // comunque filtrare (meno rumore, meno righe da scansionare in futuro).
            if (summary is { ExpenseCount: 0 })
            {
                context.MonthlySummaries.Remove(summary);
            }

            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

            return Result.Success();
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            throw;
        }
    }

    public async Task<ExpenseDto?> GetByIdAsync(Guid expenseId, CancellationToken cancellationToken = default)
    {
        await using var context = _dbContextFactory.CreateDbContext();

        var result = await context.Expenses
            .AsNoTracking()
            .Where(e => e.Id == expenseId)
            .Join(context.Categories.AsNoTracking(), e => e.CategoryId, c => c.Id, (e, c) => new { Expense = e, Category = c })
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        return result?.Expense.ToDto(result.Category);
    }

    public async Task<PagedResult<ExpenseDto>> GetExpensesPagedAsync(
        int pageNumber,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        await using var context = _dbContextFactory.CreateDbContext();

        var baseQuery = context.Expenses.AsNoTracking();

        return await ProjectPagedAsync(context, baseQuery, e => e.Date, descending: true, pageNumber, pageSize, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<PagedResult<ExpenseDto>> GetExpensesByDateRangeAsync(
        DateTime dateFrom,
        DateTime dateTo,
        int pageNumber,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        await using var context = _dbContextFactory.CreateDbContext();

        // Sfrutta direttamente IX_Expenses_Date (o IX_Expenses_Date_CategoryId come
        // prefisso): SQLite può usare l'indice B-Tree per delimitare il range senza
        // full table scan, anche su 30.000+ righe.
        var from = dateFrom.Date;
        var to = dateTo.Date;
        var baseQuery = context.Expenses
            .AsNoTracking()
            .Where(e => e.Date >= from && e.Date <= to);

        return await ProjectPagedAsync(context, baseQuery, e => e.Date, descending: true, pageNumber, pageSize, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Recupera il bucket MonthlySummary per (year, month, categoryId), creandolo
    /// "vuoto" e tracciandolo nel context se non esiste ancora. Centralizzato qui per
    /// evitare duplicazione tra AddExpenseAsync e il ramo "migrazione bucket" di
    /// UpdateExpenseAsync.
    /// </summary>
    private static async Task<MonthlySummary> GetOrCreateSummaryAsync(
        AppDbContext context,
        int year,
        int month,
        Guid categoryId,
        CancellationToken cancellationToken)
    {
        var summary = await context.MonthlySummaries
            .FirstOrDefaultAsync(
                ms => ms.Year == year && ms.Month == month && ms.CategoryId == categoryId,
                cancellationToken)
            .ConfigureAwait(false);

        if (summary is not null)
        {
            return summary;
        }

        summary = MonthlySummary.CreateEmpty(year, month, categoryId);
        context.MonthlySummaries.Add(summary);
        return summary;
    }

    /// <summary>
    /// Applica ordinamento, Skip/Take e conteggio totale a una query di base su Expenses,
    /// materializzando il JOIN con Categories SOLO per la pagina richiesta (mai per
    /// l'intero storico): questo è ciò che mantiene costante il tempo di risposta della
    /// lista indipendentemente da quante spese siano presenti in totale.
    /// </summary>
    private static async Task<PagedResult<ExpenseDto>> ProjectPagedAsync(
        AppDbContext context,
        IQueryable<Expense> baseQuery,
        System.Linq.Expressions.Expression<Func<Expense, DateTime>> orderKey,
        bool descending,
        int pageNumber,
        int pageSize,
        CancellationToken cancellationToken)
    {
        pageNumber = Math.Max(1, pageNumber);
        pageSize = Math.Clamp(pageSize, 1, 200);

        var totalCount = await baseQuery.CountAsync(cancellationToken).ConfigureAwait(false);
        if (totalCount == 0)
        {
            return PagedResult<ExpenseDto>.Empty(pageNumber, pageSize);
        }

        var ordered = descending ? baseQuery.OrderByDescending(orderKey) : baseQuery.OrderBy(orderKey);

        var items = await ordered
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .Join(context.Categories.AsNoTracking(), e => e.CategoryId, c => c.Id, (e, c) => new { Expense = e, Category = c })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var dtos = items.Select(x => x.Expense.ToDto(x.Category)).ToList();

        return new PagedResult<ExpenseDto>(dtos, pageNumber, pageSize, totalCount);
    }
}
