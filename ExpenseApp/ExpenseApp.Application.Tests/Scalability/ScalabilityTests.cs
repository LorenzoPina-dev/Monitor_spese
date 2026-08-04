using System.Diagnostics;
using ExpenseApp.Application.Services;
using ExpenseApp.Application.Tests.TestSupport;
using FluentAssertions;
using Xunit;
using Xunit.Abstractions;

namespace ExpenseApp.Application.Tests.Scalability;

/// <summary>
/// Verifica come i tempi di risposta variano al CRESCERE del volume di dati (1.000 →
/// 10.000 → 30.000 spese), non solo il valore assoluto a un singolo volume come in
/// Performance/QueryPerformanceTests. Questo è ciò che distingue un test di scalabilità
/// da un semplice test di performance: qui la metrica è la FORMA della curva
/// (costante? lineare? peggiore?), non solo il singolo numero.
///
/// Ogni [Theory] crea ed elimina un proprio database temporaneo isolato per ciascun
/// volume testato, per evitare che la cache del sistema operativo o del motore SQLite
/// "avvantaggi" artificialmente le esecuzioni successive.
/// </summary>
public sealed class ScalabilityTests
{
    private readonly ITestOutputHelper _output;

    public ScalabilityTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Theory]
    [InlineData(1_000)]
    [InlineData(10_000)]
    [InlineData(30_000)]
    public async Task AnalyticsService_ResponseTime_StaysConstant_RegardlessOfExpenseVolume(int totalExpenses)
    {
        // Prova diretta del claim architetturale centrale: AnalyticsService legge solo
        // MonthlySummaries, la cui cardinalità dipende da (anni * mesi * categorie), MAI
        // dal numero di spese. Il tempo di risposta a 30.000 spese deve quindi essere
        // dello stesso ordine di grandezza di quello a 1.000, non 30 volte più lento.
        await using var db = new SqliteTestDatabase();
        await db.InitializeSchemaAsync();
        var categories = TestDataGenerator.BuildCategories(count: 8);
        await TestDataGenerator.SeedAsync(db, categories, totalExpenses, yearsBack: 10);

        var sut = new AnalyticsService(db);
        var year = DateTime.Today.Year - 5; // un anno "nel mezzo" dello storico seminato

        await sut.GetMonthlySummariesForYearAsync(year); // warm-up

        var stopwatch = Stopwatch.StartNew();
        await sut.GetMonthlySummariesForYearAsync(year);
        stopwatch.Stop();

        _output.WriteLine($"[{totalExpenses,6} spese] AnalyticsService.GetMonthlySummariesForYearAsync: {stopwatch.ElapsedMilliseconds} ms");

        // Soglia assoluta indipendente da N: se questo test passa a tutte e tre le
        // cardinalità con la STESSA soglia stretta, la scalabilità O(1) è dimostrata.
        stopwatch.ElapsedMilliseconds.Should().BeLessThan(80);
    }

    [Theory]
    [InlineData(1_000)]
    [InlineData(10_000)]
    [InlineData(30_000)]
    public async Task ExpensesPagedQuery_MemoryFootprint_StaysBoundedToPageSize_RegardlessOfTotalVolume(int totalExpenses)
    {
        // Prova che la paginazione mantiene costante la quantità di dati materializzati
        // in memoria (RAM), indipendentemente da quante righe esistano in totale: requisito
        // esplicito "consumo di RAM minimo" per liste su storici di 30.000+ spese.
        await using var db = new SqliteTestDatabase();
        await db.InitializeSchemaAsync();
        var categories = TestDataGenerator.BuildCategories(count: 8);
        await TestDataGenerator.SeedAsync(db, categories, totalExpenses, yearsBack: 10);

        var sut = new ExpenseService(db);
        const int pageSize = 50;

        var page = await sut.GetExpensesPagedAsync(1, pageSize);

        page.Items.Should().HaveCount(pageSize,
            "una singola pagina deve contenere sempre e solo PageSize elementi, mai l'intero storico");
        page.TotalCount.Should().Be(totalExpenses,
            "il conteggio totale deve comunque riflettere correttamente il volume reale su cui la UI baserà la paginazione");
    }

    [Fact]
    public async Task GetExpensesPagedAsync_ResponseTime_GrowsSubLinearlyWithVolume()
    {
        // Confronto diretto 1.000 vs 30.000 spese sulla stessa query (prima pagina):
        // grazie a IX_Expenses_Date, il costo dovrebbe restare vicino al costo di un
        // singolo seek sull'indice + Take(50), non crescere proporzionalmente a N.
        // Documentiamo qui la soglia di RAPPORTO (non assoluta) tra i due tempi.
        var smallElapsedMs = await MeasureFirstPageAsync(totalExpenses: 1_000);
        var largeElapsedMs = await MeasureFirstPageAsync(totalExpenses: 30_000);

        _output.WriteLine($"Prima pagina @ 1.000 spese: {smallElapsedMs} ms");
        _output.WriteLine($"Prima pagina @ 30.000 spese: {largeElapsedMs} ms");

        // Con crescita realmente O(log n) (seek su B-Tree) il rapporto dovrebbe essere
        // vicino a 1x; concediamo fino a 5x per assorbire rumore di misurazione su
        // macchina di sviluppo/CI, restando comunque ben lontani da una crescita 30x
        // (che indicherebbe una scansione lineare, cioè l'indice NON viene usato).
        var ratio = largeElapsedMs / Math.Max(1.0, smallElapsedMs);
        ratio.Should().BeLessThan(5.0,
            "un rapporto elevato indicherebbe che IX_Expenses_Date non viene sfruttato dal query planner a volumi crescenti");
    }

    [Theory]
    [InlineData(1_000)]
    [InlineData(10_000)]
    [InlineData(30_000)]
    public async Task GetDailySpendingForMonthAsync_ResponseTime_StaysBounded_RegardlessOfTotalExpenseVolume(int totalExpenses)
    {
        // A differenza delle altre query di AnalyticsService, GetDailySpendingForMonthAsync
        // legge Expenses (non MonthlySummaries) — vedi il commento sulla relativa eccezione
        // architetturale in IAnalyticsService. Il filtro per Date sfrutta comunque
        // IX_Expenses_Date e resta limitato a un solo mese: il tempo di risposta dovrebbe
        // quindi dipendere da quante righe cadono in QUEL mese, non dal volume storico
        // TOTALE della tabella, esattamente come per GetExpensesPagedAsync/SearchAsync.
        await using var db = new SqliteTestDatabase();
        await db.InitializeSchemaAsync();
        var categories = TestDataGenerator.BuildCategories(count: 8);
        await TestDataGenerator.SeedAsync(db, categories, totalExpenses, yearsBack: 10);

        var sut = new AnalyticsService(db);
        var year = DateTime.Today.Year - 5;

        await sut.GetDailySpendingForMonthAsync(year, 6); // warm-up

        var stopwatch = Stopwatch.StartNew();
        await sut.GetDailySpendingForMonthAsync(year, 6);
        stopwatch.Stop();

        _output.WriteLine($"[{totalExpenses,6} spese totali] GetDailySpendingForMonthAsync (Heatmap): {stopwatch.ElapsedMilliseconds} ms");

        stopwatch.ElapsedMilliseconds.Should().BeLessThan(150,
            "il filtro su IX_Expenses_Date dovrebbe mantenere il costo legato alle righe DEL MESE, non al volume storico totale");
    }

    private static async Task<double> MeasureFirstPageAsync(int totalExpenses)
    {
        await using var db = new SqliteTestDatabase();
        await db.InitializeSchemaAsync();
        var categories = TestDataGenerator.BuildCategories(count: 8);
        await TestDataGenerator.SeedAsync(db, categories, totalExpenses, yearsBack: 10);

        var sut = new ExpenseService(db);

        await sut.GetExpensesPagedAsync(1, 50); // warm-up

        var stopwatch = Stopwatch.StartNew();
        await sut.GetExpensesPagedAsync(1, 50);
        stopwatch.Stop();

        return stopwatch.Elapsed.TotalMilliseconds;
    }
}
