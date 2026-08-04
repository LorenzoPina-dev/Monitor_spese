using System.Diagnostics;
using ExpenseApp.Application.DTOs;
using ExpenseApp.Application.Services;
using FluentAssertions;
using Xunit;
using Xunit.Abstractions;

namespace ExpenseApp.Application.Tests.Performance;

/// <summary>
/// Stress test end-to-end: simula l'apertura COMPLETA dell'app (MainPage + AnalyticsPage,
/// tutti e 6 i grafici implementati, budget, ricerca) su un dataset di 10.000 spese
/// distribuite su 12 categorie e 10 anni, misurando sia i tempi INDIVIDUALI di ogni query
/// sia il tempo CUMULATIVO se venissero eseguite tutte in sequenza (il caso peggiore
/// realistico: in pratica AnalyticsViewModel le esegue quasi tutte await-per-await, come
/// visto nel bug risolto in LoadMonthBreakdownCommand — questo test riproduce esattamente
/// quel percorso).
///
/// A differenza di Performance/QueryPerformanceTests (che isola singole query contro
/// 30.000 righe) e Scalability/ScalabilityTests (che confronta la FORMA della curva a
/// volumi crescenti), questo file risponde alla domanda pratica: "se apro l'app con un
/// account che ha usato ExpenseApp per anni, quanto aspetto prima di vedere qualcosa?"
/// </summary>
[Collection("MediumDataset")]
public sealed class DashboardStressTests
{
    // Soglia "larga" per macchina di sviluppo/CI, stessa logica di QueryPerformanceTests:
    // il target di prodotto su dispositivo reale è più stretto (<50ms per i grafici).
    private const int PerQueryCiSafeThresholdMs = 300;
    private const int FullDashboardCiSafeThresholdMs = 1500;

    private readonly MediumDatasetFixture _fixture;
    private readonly ITestOutputHelper _output;

    public DashboardStressTests(MediumDatasetFixture fixture, ITestOutputHelper output)
    {
        _fixture = fixture;
        _output = output;
    }

    [Fact]
    public async Task FullDashboardLoad_AcrossAllChartsAndLists_CompletesWithinBudget()
    {
        var analytics = new AnalyticsService(_fixture.Database);
        var budgetService = new BudgetService(_fixture.Database);
        var expenseService = new ExpenseService(_fixture.Database);
        var searchService = new SearchService(_fixture.Database);
        var categoryService = new CategoryService(_fixture.Database);

        var year = DateTime.Today.Year;
        var month = DateTime.Today.Month;
        var categoryId = _fixture.Categories[0].Id;

        // Warm-up: un giro completo, non misurato, esclude il costo one-time di
        // compilazione dei piani di query SQLite (vedi stesso principio in
        // QueryPerformanceTests), per riflettere lo scenario di un'app già avviata da
        // qualche istante piuttosto che il primissimo cold-start del processo.
        await RunFullDashboardCycleAsync(analytics, budgetService, expenseService, searchService, categoryService, year, month, categoryId);

        var timings = new List<(string Label, long Ms)>
        {
            ("Lista spese (pagina 1, MainPage)", await MeasureAsync(() => expenseService.GetExpensesPagedAsync(1, 50))),
            ("Ricerca filtrata (anno+categoria)", await MeasureAsync(() => searchService.SearchAsync(
                new SearchExpensesQuery(DateFrom: new DateTime(year, 1, 1), DateTo: new DateTime(year, 12, 31), CategoryId: categoryId)))),
            ("Categorie (Picker)", await MeasureAsync(() => categoryService.GetAllAsync())),
            ("Andamento annuale (Stacked Bar)", await MeasureAsync(() => analytics.GetMonthlySummariesForYearAsync(year))),
            ("Totale anno", await MeasureAsync(() => analytics.GetTotalForYearAsync(year))),
            ("Ripartizione categoria (Donut + Treemap)", await MeasureAsync(() => analytics.GetCategoryBreakdownForMonthAsync(year, month))),
            ("Totale mese", await MeasureAsync(() => analytics.GetTotalForMonthAsync(year, month))),
            ("Spesa giornaliera (Heatmap)", await MeasureAsync(() => analytics.GetDailySpendingForMonthAsync(year, month))),
            ("Radar (mese vs media storica)", await MeasureAsync(() => analytics.GetRadarComparisonAsync(year, month, historyMonths: 6))),
            ("Budget (Bullet Graph)", await MeasureAsync(() => budgetService.GetBudgetsForMonthAsync(year, month)))
        };

        var totalMs = timings.Sum(t => t.Ms);

        _output.WriteLine(
            $"=== Apertura completa app (MainPage + AnalyticsPage, tutti i grafici) " +
            $"| dataset: {MediumDatasetFixture.TotalExpenses} spese, {MediumDatasetFixture.CategoryCount} categorie, " +
            $"{MediumDatasetFixture.YearsOfHistory} anni di storico ===");

        foreach (var (label, ms) in timings.OrderByDescending(t => t.Ms))
        {
            _output.WriteLine($"{label,-38} {ms,6} ms");
        }

        _output.WriteLine(new string('-', 48));
        _output.WriteLine($"{"TOTALE (se eseguite in sequenza)",-38} {totalMs,6} ms");

        foreach (var (label, ms) in timings)
        {
            ms.Should().BeLessThan(PerQueryCiSafeThresholdMs,
                $"\"{label}\" ha impiegato {ms}ms, oltre la soglia di sicurezza {PerQueryCiSafeThresholdMs}ms per macchina di sviluppo/CI");
        }

        totalMs.Should().BeLessThan(FullDashboardCiSafeThresholdMs,
            $"il caricamento CUMULATIVO di tutti i grafici e le liste ha impiegato {totalMs}ms: " +
            $"anche sommando ogni singola query nel caso peggiore (nessun parallelismo), l'apertura " +
            "della schermata non dovrebbe mai avvicinarsi al secondo percepito dall'utente.");
    }

    [Fact]
    public async Task FullDashboardLoad_RunInParallel_IsFasterThanSequential()
    {
        // AnalyticsViewModel.LoadMonthBreakdownAsync esegue le sue chiamate in sequenza
        // (await uno dopo l'altro, non Task.WhenAll): questo test misura quanto tempo si
        // risparmierebbe SE in futuro si decidesse di parallelizzarle, per capire se vale
        // la pena della maggiore complessità (gestione di più DbContext concorrenti, dato
        // che AppDbContext non è thread-safe e ciascuna query userebbe la propria istanza
        // tramite _dbContextFactory.CreateDbContext(), come già avviene naturalmente).
        var analytics = new AnalyticsService(_fixture.Database);
        var budgetService = new BudgetService(_fixture.Database);
        var year = DateTime.Today.Year;
        var month = DateTime.Today.Month;

        // Warm-up
        await Task.WhenAll(
            analytics.GetCategoryBreakdownForMonthAsync(year, month),
            analytics.GetDailySpendingForMonthAsync(year, month),
            analytics.GetRadarComparisonAsync(year, month, 6),
            budgetService.GetBudgetsForMonthAsync(year, month));

        var sequentialStopwatch = Stopwatch.StartNew();
        await analytics.GetCategoryBreakdownForMonthAsync(year, month);
        await analytics.GetDailySpendingForMonthAsync(year, month);
        await analytics.GetRadarComparisonAsync(year, month, 6);
        await budgetService.GetBudgetsForMonthAsync(year, month);
        sequentialStopwatch.Stop();

        var parallelStopwatch = Stopwatch.StartNew();
        await Task.WhenAll(
            analytics.GetCategoryBreakdownForMonthAsync(year, month),
            analytics.GetDailySpendingForMonthAsync(year, month),
            analytics.GetRadarComparisonAsync(year, month, 6),
            budgetService.GetBudgetsForMonthAsync(year, month));
        parallelStopwatch.Stop();

        _output.WriteLine($"4 query del mese in sequenza: {sequentialStopwatch.ElapsedMilliseconds} ms");
        _output.WriteLine($"Le stesse 4 query in parallelo (Task.WhenAll): {parallelStopwatch.ElapsedMilliseconds} ms");
        _output.WriteLine(
            parallelStopwatch.ElapsedMilliseconds < sequentialStopwatch.ElapsedMilliseconds
                ? "→ La parallelizzazione porterebbe un beneficio misurabile."
                : "→ Nessun beneficio significativo: a questo volume SQLite/IO non sono il collo di bottiglia " +
                  "dominante, la complessità aggiuntiva non sembra giustificata.");

        // Nessuna asserzione hard qui: è un test ESPLORATIVO che produce un dato per
        // decidere consapevolmente se ottimizzare, non un requisito di correttezza.
    }

    private static async Task RunFullDashboardCycleAsync(
        AnalyticsService analytics,
        BudgetService budgetService,
        ExpenseService expenseService,
        SearchService searchService,
        CategoryService categoryService,
        int year,
        int month,
        Guid categoryId)
    {
        await expenseService.GetExpensesPagedAsync(1, 50);
        await searchService.SearchAsync(new SearchExpensesQuery(
            DateFrom: new DateTime(year, 1, 1), DateTo: new DateTime(year, 12, 31), CategoryId: categoryId));
        await categoryService.GetAllAsync();
        await analytics.GetMonthlySummariesForYearAsync(year);
        await analytics.GetTotalForYearAsync(year);
        await analytics.GetCategoryBreakdownForMonthAsync(year, month);
        await analytics.GetTotalForMonthAsync(year, month);
        await analytics.GetDailySpendingForMonthAsync(year, month);
        await analytics.GetRadarComparisonAsync(year, month, historyMonths: 6);
        await budgetService.GetBudgetsForMonthAsync(year, month);
    }

    private static async Task<long> MeasureAsync<T>(Func<Task<T>> action)
    {
        var stopwatch = Stopwatch.StartNew();
        await action().ConfigureAwait(false);
        stopwatch.Stop();
        return stopwatch.ElapsedMilliseconds;
    }
}
