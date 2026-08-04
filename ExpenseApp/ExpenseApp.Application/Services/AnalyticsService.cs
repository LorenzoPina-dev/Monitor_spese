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

    public async Task<IReadOnlyList<DailySpendingDto>> GetDailySpendingForMonthAsync(
        int year,
        int month,
        CancellationToken cancellationToken = default)
    {
        await using var context = _dbContextFactory.CreateDbContext();

        var from = new DateTime(year, month, 1);
        var to = from.AddMonths(1).AddDays(-1);

        // Unica eccezione della classe alla regola "solo MonthlySummaries" (vedi commento
        // XML su IAnalyticsService.GetDailySpendingForMonthAsync): qui la granularità
        // richiesta (per giorno) non esiste nella pre-aggregazione. Il filtro Date sfrutta
        // comunque IX_Expenses_Date, e l'intervallo è limitato a un solo mese.
        //
        // FIX: EF Core Sqlite non riesce a tradurre in SQL un GroupBy seguito da una
        // proiezione DIRETTA nel costruttore di un record (Select(g => new
        // DailySpendingDto(...))) quando è concatenato un OrderBy successivo — genera
        // InvalidOperationException "could not be translated" a runtime (mai in fase di
        // build: nessun test aveva ancora esercitato un mese con più di un giorno di spesa
        // insieme a un OrderBy). La soluzione è separare le due fasi: si esegue lato
        // database SOLO la GroupBy + Sum con una proiezione anonima (pattern che EF Core
        // Sqlite sa tradurre), poi si materializza con ToListAsync, e SOLO A QUEL PUNTO,
        // in memoria su una lista già piccola (al più ~31 righe, un mese), si ordina e si
        // costruisce il DTO finale.
        var rawTotals = await context.Expenses
            .AsNoTracking()
            .Where(e => e.Date >= from && e.Date <= to)
            .GroupBy(e => e.Date)
            .Select(g => new { Date = g.Key, Total = g.Sum(e => e.Amount) })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return rawTotals
            .OrderBy(x => x.Date)
            .Select(x => new DailySpendingDto(x.Date, x.Total))
            .ToList();
    }

    public async Task<IReadOnlyList<CategoryRadarPointDto>> GetRadarComparisonAsync(
        int year,
        int month,
        int historyMonths = 6,
        CancellationToken cancellationToken = default)
    {
        await using var context = _dbContextFactory.CreateDbContext();

        // Intervallo dei mesi "storici" precedenti a quello selezionato: calcolato per
        // valore assoluto di mesi trascorsi (Year*12+Month) invece che con aritmetica diretta
        // su Year/Month, per gestire correttamente il cambio d'anno (es. mese=2, storia=6
        // mesi → deve includere Ago-Dic dell'anno precedente + Gen dell'anno corrente).
        var targetAbsoluteMonth = (year * 12) + month;
        var historyStartAbsoluteMonth = targetAbsoluteMonth - historyMonths;

        var currentMonthTotals = await context.MonthlySummaries
            .AsNoTracking()
            .Where(ms => ms.Year == year && ms.Month == month)
            .Join(context.Categories.AsNoTracking(), ms => ms.CategoryId, c => c.Id, (ms, c) => new { ms.CategoryId, c.Name, c.ColorHex, ms.TotalAmount })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        // Carica gli aggregati storici e filtra/raggruppa lato client: l'intervallo di mesi
        // storici attraversa al più un paio d'anni solari (historyMonths tipicamente ≤ 12),
        // quindi il volume di righe coinvolte resta comunque piccolo (poche decine anche con
        // molte categorie), e il calcolo per "mese assoluto" non è banale da tradurre in SQL.
        var historicalRaw = await context.MonthlySummaries
            .AsNoTracking()
            .Where(ms => (ms.Year * 12) + ms.Month >= historyStartAbsoluteMonth && (ms.Year * 12) + ms.Month < targetAbsoluteMonth)
            .Join(context.Categories.AsNoTracking(), ms => ms.CategoryId, c => c.Id, (ms, c) => new { ms.CategoryId, c.Name, c.ColorHex, ms.TotalAmount })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var historicalByCategory = historicalRaw
            .GroupBy(x => new { x.CategoryId, x.Name, x.ColorHex })
            .ToDictionary(g => g.Key.CategoryId, g => g.Sum(x => x.TotalAmount) / historyMonths);

        // Unione delle categorie presenti nel mese corrente O nello storico: una categoria
        // spesa solo storicamente (0 questo mese) deve comunque comparire nel radar, e
        // viceversa una categoria nuova (mai spesa prima) deve comparire con media 0.
        var allCategoryIds = currentMonthTotals.Select(x => x.CategoryId)
            .Union(historicalByCategory.Keys)
            .Distinct();

        var currentByCategory = currentMonthTotals.ToDictionary(x => x.CategoryId, x => x);

        var result = new List<CategoryRadarPointDto>();
        foreach (var categoryId in allCategoryIds)
        {
            var hasCurrent = currentByCategory.TryGetValue(categoryId, out var current);
            var name = hasCurrent ? current!.Name : historicalRaw.First(x => x.CategoryId == categoryId).Name;
            var colorHex = hasCurrent ? current!.ColorHex : historicalRaw.First(x => x.CategoryId == categoryId).ColorHex;
            var currentAmount = hasCurrent ? current!.TotalAmount : 0m;
            var historicalAverage = historicalByCategory.TryGetValue(categoryId, out var avg) ? avg : 0m;

            result.Add(new CategoryRadarPointDto(categoryId, name, colorHex, currentAmount, historicalAverage));
        }

        return result.OrderBy(x => x.CategoryName).ToList();
    }
}
