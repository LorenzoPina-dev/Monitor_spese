using System.Diagnostics;
using ExpenseApp.Application.DTOs;
using ExpenseApp.Application.Services;
using Xunit;
using Xunit.Abstractions;

namespace ExpenseApp.Application.Tests.Performance;

/// <summary>
/// Misura i tempi di risposta reali delle query più usate dall'app contro un dataset di
/// 30.000 spese su 10 anni (requisito esplicito del progetto).
///
/// NOTA SULLE SOGLIE: il requisito di prodotto è "&lt; 50ms" per ricerche/grafici, misurato
/// su un dispositivo mobile reale con storage flash e motore SQLite nativo. Qui giriamo su
/// una macchina di sviluppo/CI generica, con overhead aggiuntivo di JIT, I/O su disco
/// potenzialmente condiviso/virtualizzato e nessuna cache del filesystem "calda" quanto su
/// un dispositivo con l'app già in esecuzione da tempo. Le soglie asserite sono quindi
/// deliberatamente più permissive (con un margine di sicurezza ampio) rispetto al target
/// di prodotto, ma restano comunque un campanello d'allarme utile: se una query supera
/// anche questa soglia "larga", è un problema di scalabilità reale, non solo di ambiente.
/// Un primo giro di "warm-up" (fuori misurazione) esclude il costo one-time di compilazione
/// del piano di query SQLite, coerente con lo scenario reale di un'app già avviata.
/// </summary>
[Collection("LargeDataset")]
public sealed class QueryPerformanceTests
{
    // Soglia "larga" per macchina di sviluppo/CI. Il target di prodotto su dispositivo è 50ms.
    private const int CiSafeThresholdMs = 300;

    private readonly LargeDatasetFixture _fixture;
    private readonly ITestOutputHelper _output;

    public QueryPerformanceTests(LargeDatasetFixture fixture, ITestOutputHelper output)
    {
        _fixture = fixture;
        _output = output;
    }

    [Fact]
    public async Task GetExpensesPagedAsync_FirstPage_RespondsWithinBudget()
    {
        var sut = new ExpenseService(_fixture.Database);

        await sut.GetExpensesPagedAsync(1, 50); // warm-up: esclude compilazione piano query

        var stopwatch = Stopwatch.StartNew();
        var result = await sut.GetExpensesPagedAsync(1, 50);
        stopwatch.Stop();

        _output.WriteLine($"GetExpensesPagedAsync (prima pagina, {LargeDatasetFixture.TotalExpenses} righe totali): {stopwatch.ElapsedMilliseconds} ms");

        Assert.Equal(50, result.Items.Count);
        Assert.True(stopwatch.ElapsedMilliseconds < CiSafeThresholdMs,
            $"Prima pagina troppo lenta: {stopwatch.ElapsedMilliseconds}ms (soglia {CiSafeThresholdMs}ms). " +
            "Verificare che IX_Expenses_Date sia effettivamente usato dal query planner (EXPLAIN QUERY PLAN).");
    }

    [Fact]
    public async Task GetExpensesPagedAsync_DeepPage_IdentifiesOffsetScalabilityCost()
    {
        // PROBLEMA NOTO (documentato, non "nascosto" dal test): SQLite implementa
        // OFFSET scansionando e scartando le righe precedenti, quindi il costo di
        // Skip/Take cresce linearmente con il numero di pagina, non è O(1) come un
        // cursore basato su keyset (WHERE Date < @ultimaDataCaricata). Per il pattern
        // di scroll infinito usato dall'app (avanzamento sequenziale di pagina in
        // pagina) l'impatto pratico è limitato; per un ipotetico "salta alla pagina
        // 500" l'impatto sarebbe invece significativo. Questo test misura e registra
        // il costo, con una soglia più permissiva della prima pagina, proprio per
        // documentare la differenza invece di nasconderla.
        var sut = new ExpenseService(_fixture.Database);
        const int deepPageNumber = 300; // riga ~15.000 su 30.000, a metà dello storico

        await sut.GetExpensesPagedAsync(deepPageNumber, 50); // warm-up

        var stopwatch = Stopwatch.StartNew();
        var result = await sut.GetExpensesPagedAsync(deepPageNumber, 50);
        stopwatch.Stop();

        _output.WriteLine($"GetExpensesPagedAsync (pagina profonda #{deepPageNumber}): {stopwatch.ElapsedMilliseconds} ms");

        Assert.Equal(50, result.Items.Count);
        Assert.True(stopwatch.ElapsedMilliseconds < CiSafeThresholdMs * 2,
            $"Pagina profonda anomale lenta: {stopwatch.ElapsedMilliseconds}ms. " +
            "Se questa soglia viene superata regolarmente, valutare una paginazione keyset-based.");
    }

    [Fact]
    public async Task SearchAsync_TextFilter_IdentifiesFullTableScanCost()
    {
        // STORIA: questo test misurava in origine il costo di un LIKE '%...%' diretto su
        // Expenses.Title/Description (nessun indice B-Tree standard può ottimizzare un
        // "contains"), degradato a scansione completa della tabella — da cui il nome del
        // test. SearchService ora instrada questo filtro sulla tabella virtuale FTS5
        // "Expenses_Fts" (tokenizer trigram, vedi ExpensesFtsSchemaInitializer/BuildTextFilteredQuery),
        // che sfrutta un indice trigram invece dello scan: il nome/soglia restano qui
        // invariati per continuare a fare da regression test (se qualcuno in futuro
        // bypassasse accidentalmente l'FTS tornando a un LIKE diretto, questo test lo
        // segnalerebbe comunque restando sotto la soglia larga, solo con un margine molto
        // più ampio di prima). Vedi SearchFilterStressTests per il confronto sistematico
        // su tutte le combinazioni di filtri con dataset da 1.000.000 di righe.
        var sut = new SearchService(_fixture.Database);
        var query = new DTOs.SearchExpensesQuery(Text: "Spesa di test #12345");

        await sut.SearchAsync(query); // warm-up

        var stopwatch = Stopwatch.StartNew();
        await sut.SearchAsync(query);
        stopwatch.Stop();

        _output.WriteLine($"SearchAsync con filtro testuale su {LargeDatasetFixture.TotalExpenses} righe: {stopwatch.ElapsedMilliseconds} ms");

        Assert.True(stopwatch.ElapsedMilliseconds < CiSafeThresholdMs * 2,
            $"Ricerca testuale troppo lenta: {stopwatch.ElapsedMilliseconds}ms. " +
            "Valutare l'introduzione di una tabella virtuale FTS5 se questo diventa un caso d'uso frequente.");
    }

    [Fact]
    public async Task SearchAsync_IndexedDateAndCategoryFilters_RespondWithinBudget()
    {
        var sut = new SearchService(_fixture.Database);
        var categoryId = _fixture.Categories[0].Id;
        var query = new DTOs.SearchExpensesQuery(
            DateFrom: DateTime.Today.AddYears(-1),
            DateTo: DateTime.Today,
            CategoryId: categoryId);

        await sut.SearchAsync(query); // warm-up

        var stopwatch = Stopwatch.StartNew();
        await sut.SearchAsync(query);
        stopwatch.Stop();

        _output.WriteLine($"SearchAsync con filtri indicizzati (Date+CategoryId): {stopwatch.ElapsedMilliseconds} ms");

        Assert.True(stopwatch.ElapsedMilliseconds < CiSafeThresholdMs);
    }

    [Fact]
    public async Task AnalyticsService_GetMonthlySummariesForYear_RespondsNearInstantly()
    {
        // Questo è IL test che dimostra il valore della pre-aggregazione: anche con
        // 30.000 spese nella tabella Expenses, questa query legge solo MonthlySummaries
        // (al più ~10 categorie * 12 mesi = 120 righe per anno), quindi il tempo di
        // risposta è ordini di grandezza inferiore a qualunque query su Expenses.
        var sut = new AnalyticsService(_fixture.Database);
        var currentYear = DateTime.Today.Year;

        await sut.GetMonthlySummariesForYearAsync(currentYear); // warm-up

        var stopwatch = Stopwatch.StartNew();
        await sut.GetMonthlySummariesForYearAsync(currentYear);
        stopwatch.Stop();

        _output.WriteLine($"AnalyticsService.GetMonthlySummariesForYearAsync: {stopwatch.ElapsedMilliseconds} ms");

        // Soglia molto più stretta delle query su Expenses: è esattamente il punto.
        Assert.True(stopwatch.ElapsedMilliseconds < 50,
            $"I grafici devono restare quasi istantanei indipendentemente dalla dimensione " +
            $"dello storico: {stopwatch.ElapsedMilliseconds}ms è anomalo per una query su MonthlySummaries.");
    }

    [Fact]
    public async Task AnalyticsService_GetCategoryTrend_RespondsNearInstantly()
    {
        var sut = new AnalyticsService(_fixture.Database);
        var categoryId = _fixture.Categories[0].Id;
        var fromYear = DateTime.Today.Year - LargeDatasetFixture.YearsOfHistory;
        var toYear = DateTime.Today.Year;

        await sut.GetCategoryTrendAsync(categoryId, fromYear, toYear); // warm-up

        var stopwatch = Stopwatch.StartNew();
        await sut.GetCategoryTrendAsync(categoryId, fromYear, toYear);
        stopwatch.Stop();

        _output.WriteLine($"AnalyticsService.GetCategoryTrendAsync (10 anni): {stopwatch.ElapsedMilliseconds} ms");

        Assert.True(stopwatch.ElapsedMilliseconds < 50);
    }
}
