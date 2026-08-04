using ExpenseApp.Application.DTOs;
using ExpenseApp.Application.Services;
using ExpenseApp.Application.Tests.TestSupport;
using ExpenseApp.Domain.Entities;
using ExpenseApp.Infrastructure.Data;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Xunit;

namespace ExpenseApp.Application.Tests.Services;

/// <summary>
/// Test funzionali di AnalyticsService, più un test "di conformità architetturale" che
/// intercetta l'SQL effettivamente eseguito per dimostrare (non solo per convenzione,
/// ma per fatto verificabile) che le query di lettura MENSILE/ANNUALE di questo Service
/// non toccano mai la tabella Expenses: è esattamente l'invariante che garantisce
/// grafici istantanei anche con uno storico di 30.000+ righe.
///
/// ECCEZIONE NOTA (non coperta da AllAnalyticsQueries_NeverReferenceTheExpensesTable,
/// che non chiama questo metodo): GetDailySpendingForMonthAsync interroga Expenses
/// di proposito, perché la Heatmap del calendario richiede granularità giornaliera che
/// MonthlySummaries non ha. Vedi il commento XML sul metodo in IAnalyticsService.
/// </summary>
public sealed class AnalyticsServiceTests : IAsyncLifetime
{
    private SqliteTestDatabase _db = null!;
    private AnalyticsService _sut = null!;
    private ExpenseService _expenseService = null!;
    private Category _categoryA = null!;
    private Category _categoryB = null!;

    public async Task InitializeAsync()
    {
        _db = new SqliteTestDatabase();
        await _db.InitializeSchemaAsync();
        _sut = new AnalyticsService(_db);
        _expenseService = new ExpenseService(_db);

        _categoryA = Category.Create("Alimentari", "#4CAF50", "cart");
        _categoryB = Category.Create("Trasporti", "#2196F3", "car");

        await using var context = _db.CreateDbContext();
        context.Categories.AddRange(_categoryA, _categoryB);
        await context.SaveChangesAsync();

        // Popola due anni con alcune spese per categoria, così i test hanno dati reali
        // su cui verificare filtri e somme, anziché lavorare su un DB vuoto.
        await _expenseService.AddExpenseAsync(new CreateExpenseRequest(100m, "Gen A", null, new DateTime(2024, 1, 10), _categoryA.Id));
        await _expenseService.AddExpenseAsync(new CreateExpenseRequest(50m, "Gen B", null, new DateTime(2024, 1, 15), _categoryB.Id));
        await _expenseService.AddExpenseAsync(new CreateExpenseRequest(200m, "Feb A", null, new DateTime(2024, 2, 5), _categoryA.Id));
        await _expenseService.AddExpenseAsync(new CreateExpenseRequest(75m, "Gen 2025 A", null, new DateTime(2025, 1, 10), _categoryA.Id));
    }

    public async Task DisposeAsync() => await _db.DisposeAsync();

    [Fact]
    public async Task GetMonthlySummariesForYearAsync_ReturnsOnlyRequestedYear()
    {
        var summaries = await _sut.GetMonthlySummariesForYearAsync(2024);

        // FIX: GetMonthlySummariesForYearAsync restituisce una riga per ogni
        // combinazione (Mese, Categoria) - esattamente la granularità richiesta da
        // AnalyticsViewModel per costruire una serie separata per categoria nel grafico
        // a colonne impilate (vedi AnalyticsViewModelTests, UI layer). Per l'anno 2024 nel
        // setup di questa suite ci sono 3 righe: Gennaio/Alimentari, Gennaio/Trasporti,
        // Febbraio/Alimentari. Il valore atteso era errato (2 invece di 3): non veniva mai
        // verificato perché la build multi-target non arrivava a eseguire i test in questo
        // ambiente prima del fix descritto in GUIDA.md.
        summaries.Should().HaveCount(3);
        summaries.Should().OnlyContain(s => s.Year == 2024);
    }

    [Fact]
    public async Task GetCategoryBreakdownForMonthAsync_OrdersByTotalAmountDescending()
    {
        var breakdown = await _sut.GetCategoryBreakdownForMonthAsync(2024, 1);

        breakdown.Should().HaveCount(2);
        breakdown[0].TotalAmount.Should().BeGreaterThanOrEqualTo(breakdown[1].TotalAmount);
        breakdown[0].CategoryName.Should().Be(_categoryA.Name); // 100 > 50
    }

    [Fact]
    public async Task GetCategoryTrendAsync_FiltersByCategoryAndYearRange()
    {
        var trend = await _sut.GetCategoryTrendAsync(_categoryA.Id, 2024, 2025);

        trend.Should().OnlyContain(s => s.CategoryId == _categoryA.Id);
        trend.Should().HaveCount(3); // Gen 2024, Feb 2024, Gen 2025

        // FIX: la overload di BeInAscendingOrder che accetta un'espressione richiede un
        // semplice member access (es. s => s.Year), non un'espressione calcolata come
        // "s.Year * 100 + s.Month" (FluentAssertions lancia ArgumentException in fase di
        // validazione del percorso membro, prima ancora di valutare l'ordinamento).
        // Proiettiamo prima la chiave di ordinamento in una sequenza di int, poi
        // verifichiamo quella con l'overload parameterless.
        trend.Select(s => (s.Year * 100) + s.Month).Should().BeInAscendingOrder();
    }

    [Fact]
    public async Task GetTotalForMonthAsync_SumsAcrossAllCategories()
    {
        var total = await _sut.GetTotalForMonthAsync(2024, 1);

        total.Should().Be(150m); // 100 (A) + 50 (B)
    }

    [Fact]
    public async Task GetTotalForMonthAsync_WithNoData_ReturnsZero_NotException()
    {
        var total = await _sut.GetTotalForMonthAsync(1999, 1);

        total.Should().Be(0m);
    }

    [Fact]
    public async Task GetTotalForYearAsync_SumsAcrossAllMonthsAndCategories()
    {
        var total = await _sut.GetTotalForYearAsync(2024);

        total.Should().Be(350m); // 100 + 50 + 200
    }

    [Fact]
    public async Task GetDailySpendingForMonthAsync_WithMultipleDaysOfSpending_ReturnsOneEntryPerDayOrderedByDate()
    {
        // Regressione: la query originale (GroupBy + proiezione diretta nel costruttore
        // del record + OrderBy in un'unica catena) non veniva tradotta da EF Core Sqlite
        // ("could not be translated") non appena il mese conteneva PIÙ di un giorno con
        // spese — con un solo giorno l'OrderBy era un no-op e il bug restava nascosto.
        // Questo test usa Gennaio 2024, che nel setup ha spese su DUE giorni diversi
        // (10 e 15), proprio per intercettare questo caso.
        var daily = await _sut.GetDailySpendingForMonthAsync(2024, 1);

        daily.Should().HaveCount(2);
        daily.Should().BeInAscendingOrder(d => d.Date);
        daily.Sum(d => d.TotalAmount).Should().Be(150m); // 100 (giorno 10) + 50 (giorno 15)
    }

    [Fact]
    public async Task GetDailySpendingForMonthAsync_WithNoSpending_ReturnsEmptyList_NotException()
    {
        var daily = await _sut.GetDailySpendingForMonthAsync(1999, 1);

        daily.Should().BeEmpty();
    }

    [Fact]
    public async Task GetRadarComparisonAsync_ComparesCurrentMonthAgainstHistoricalAverage()
    {
        // Il seed condiviso (InitializeAsync) ha spese storiche solo a Gen/Feb 2024, troppo
        // lontane per rientrare in una finestra di 6 mesi prima di Gen 2025 (che copre
        // Lug-Dic 2024): il test originale si aspettava che finissero nella media storica,
        // ma con historyMonths=6 la finestra non le raggiunge affatto (sono ~12-13 mesi
        // prima, non 6) - da qui il fallimento (media attesa 50, calcolata 0, correttamente).
        // Aggiungiamo dati dedicati DENTRO la finestra effettiva [Lug 2024, Dic 2024).
        await _expenseService.AddExpenseAsync(new CreateExpenseRequest(60m, "Ago 2024 A", null, new DateTime(2024, 8, 10), _categoryA.Id));
        await _expenseService.AddExpenseAsync(new CreateExpenseRequest(40m, "Ott 2024 A", null, new DateTime(2024, 10, 5), _categoryA.Id));

        var points = await _sut.GetRadarComparisonAsync(2025, 1, historyMonths: 6);

        var categoryAPoint = points.Should().ContainSingle(p => p.CategoryId == _categoryA.Id).Subject;
        categoryAPoint.CurrentAmount.Should().Be(75m); // Gen 2025 A
        // La media è sul NUMERO DI MESI RICHIESTI (6), non solo su quelli con dati:
        // due mesi con spese (Ago+Ott, 100 totali) spalmati su una finestra di 6 mesi.
        categoryAPoint.HistoricalAverageAmount.Should().Be((60m + 40m) / 6);
    }

    [Fact]
    public async Task GetRadarComparisonAsync_WithNoHistoricalData_ReturnsZeroAverage_NotException()
    {
        var points = await _sut.GetRadarComparisonAsync(2024, 1, historyMonths: 6);

        // Gen 2024 è il primo mese con dati nel seed: nessuno storico precedente possibile.
        var categoryAPoint = points.Should().ContainSingle(p => p.CategoryId == _categoryA.Id).Subject;
        categoryAPoint.HistoricalAverageAmount.Should().Be(0m);
    }

    [Fact]
    public async Task AllAnalyticsQueries_NeverReferenceTheExpensesTable()
    {
        // Test di conformità architetturale: costruiamo un DbContext gemello, con lo
        // STESSO file fisico, ma con logging SQL abilitato, per catturare i comandi
        // effettivamente inviati a SQLite ed asserire che nessuno di essi contenga
        // un riferimento alla tabella "Expenses". Se in futuro qualcuno introducesse
        // per errore una query di AnalyticsService che fa JOIN/SUM diretto su Expenses
        // (bypassando la pre-aggregazione), questo test fallisce immediatamente.
        var capturedSql = new List<string>();

        var loggingOptions = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(_db.ConnectionString)
            .LogTo(sql => capturedSql.Add(sql), LogLevel.Information)
            .EnableSensitiveDataLogging()
            .Options;

        var loggingFactory = new DelegatingDbContextFactory(loggingOptions);
        var analyticsWithLogging = new AnalyticsService(loggingFactory);

        await analyticsWithLogging.GetMonthlySummariesForYearAsync(2024);
        await analyticsWithLogging.GetCategoryBreakdownForMonthAsync(2024, 1);
        await analyticsWithLogging.GetCategoryTrendAsync(_categoryA.Id, 2024, 2025);
        await analyticsWithLogging.GetTotalForMonthAsync(2024, 1);
        await analyticsWithLogging.GetTotalForYearAsync(2024);

        var executedCommands = capturedSql.Where(s => s.Contains("SELECT", StringComparison.OrdinalIgnoreCase));

        executedCommands.Should().OnlyContain(
            sql => !sql.Contains("FROM \"Expenses\"", StringComparison.OrdinalIgnoreCase),
            "AnalyticsService deve leggere ESCLUSIVAMENTE da MonthlySummaries, mai da Expenses");
    }

    /// <summary>
    /// Piccola implementazione di supporto SOLO per il test di conformità sopra: espone
    /// DbContextOptions già pronte (comprensive di logging) tramite l'interfaccia standard
    /// IAppDbContextFactory, senza dover modificare SqliteTestDatabase per un caso d'uso
    /// così specifico.
    /// </summary>
    private sealed class DelegatingDbContextFactory : IAppDbContextFactory
    {
        private readonly DbContextOptions<AppDbContext> _options;
        public DelegatingDbContextFactory(DbContextOptions<AppDbContext> options) => _options = options;
        public Task InitializeAsync() => Task.CompletedTask;
        public AppDbContext CreateDbContext() => new(_options);
    }
}
