using ExpenseApp.Application.DTOs;
using ExpenseApp.Application.Interfaces;
using ExpenseApp.Application.Mapping;
using ExpenseApp.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace ExpenseApp.Application.Services;

/// <inheritdoc cref="IAnalyticsService" />
/// <remarks>
/// Nessun metodo di questa classe interroga MAI la tabella Expenses: tutti leggono
/// esclusivamente MonthlySummaries (al più poche centinaia di righe anche dopo 10 anni
/// di utilizzo intenso: 12 mesi * 10 anni * ~20 categorie ≈ 2.400 righe), che è ciò
/// che garantisce il requisito di rendering "istantaneo" dei grafici LiveCharts2.
/// </remarks>
public sealed class AnalyticsService : IAnalyticsService
{
    private readonly IAppDbContextFactory _dbContextFactory;

    public AnalyticsService(IAppDbContextFactory dbContextFactory)
    {
        _dbContextFactory = dbContextFactory;
    }

    public async Task<IReadOnlyList<MonthlySummaryDto>> GetMonthlySummariesForYearAsync(
        int year,
        CancellationToken cancellationToken = default)
    {
        await using var context = _dbContextFactory.CreateDbContext();

        return await context.MonthlySummaries
            .AsNoTracking()
            .Where(ms => ms.Year == year)
            .Join(context.Categories.AsNoTracking(), ms => ms.CategoryId, c => c.Id, (ms, c) => new { Summary = ms, Category = c })
            .OrderBy(x => x.Summary.Month)
            .ThenBy(x => x.Category.Name)
            .Select(x => new MonthlySummaryDto(
                x.Summary.Year,
                x.Summary.Month,
                x.Summary.CategoryId,
                x.Category.Name,
                x.Category.ColorHex,
                x.Summary.TotalAmount,
                x.Summary.ExpenseCount))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<MonthlySummaryDto>> GetCategoryBreakdownForMonthAsync(
        int year,
        int month,
        CancellationToken cancellationToken = default)
    {
        await using var context = _dbContextFactory.CreateDbContext();

        return await context.MonthlySummaries
            .AsNoTracking()
            .Where(ms => ms.Year == year && ms.Month == month)
            .Join(context.Categories.AsNoTracking(), ms => ms.CategoryId, c => c.Id, (ms, c) => new { Summary = ms, Category = c })
            .OrderByDescending(x => x.Summary.TotalAmount)
            .Select(x => new MonthlySummaryDto(
                x.Summary.Year,
                x.Summary.Month,
                x.Summary.CategoryId,
                x.Category.Name,
                x.Category.ColorHex,
                x.Summary.TotalAmount,
                x.Summary.ExpenseCount))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<MonthlySummaryDto>> GetCategoryTrendAsync(
        Guid categoryId,
        int fromYear,
        int toYear,
        CancellationToken cancellationToken = default)
    {
        await using var context = _dbContextFactory.CreateDbContext();

        // Filtro primario su CategoryId: sfrutta IX_MonthlySummaries_CategoryId,
        // molto più selettivo della PK (Year, Month, CategoryId) quando l'intervallo
        // di anni è ampio ma la categoria è fissa.
        return await context.MonthlySummaries
            .AsNoTracking()
            .Where(ms => ms.CategoryId == categoryId && ms.Year >= fromYear && ms.Year <= toYear)
            .Join(context.Categories.AsNoTracking(), ms => ms.CategoryId, c => c.Id, (ms, c) => new { Summary = ms, Category = c })
            .OrderBy(x => x.Summary.Year)
            .ThenBy(x => x.Summary.Month)
            .Select(x => new MonthlySummaryDto(
                x.Summary.Year,
                x.Summary.Month,
                x.Summary.CategoryId,
                x.Category.Name,
                x.Category.ColorHex,
                x.Summary.TotalAmount,
                x.Summary.ExpenseCount))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<decimal> GetTotalForMonthAsync(int year, int month, CancellationToken cancellationToken = default)
    {
        await using var context = _dbContextFactory.CreateDbContext();

        return await context.MonthlySummaries
            .AsNoTracking()
            .Where(ms => ms.Year == year && ms.Month == month)
            .SumAsync(ms => (decimal?)ms.TotalAmount, cancellationToken)
            .ConfigureAwait(false) ?? 0m;
    }

    public async Task<decimal> GetTotalForYearAsync(int year, CancellationToken cancellationToken = default)
    {
        await using var context = _dbContextFactory.CreateDbContext();

        return await context.MonthlySummaries
            .AsNoTracking()
            .Where(ms => ms.Year == year)
            .SumAsync(ms => (decimal?)ms.TotalAmount, cancellationToken)
            .ConfigureAwait(false) ?? 0m;
    }
}
