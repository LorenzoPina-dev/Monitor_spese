using System.Diagnostics;
using ExpenseApp.Application.DTOs;
using ExpenseApp.Application.Services;
using FluentAssertions;
using Xunit;
using Xunit.Abstractions;

namespace ExpenseApp.Application.Tests.Performance;

/// <summary>
/// Stress test di <see cref="SearchService.SearchAsync"/> su TUTTE le combinazioni possibili
/// dei filtri esposti dalla pagina principale (ricerca/elenco spese): Categoria, Testo
/// (Titolo/Descrizione), Anno, Mese.
///
/// A differenza di Performance/QueryPerformanceTests (che isola un filtro alla volta contro
/// 30.000 righe, per identificare il costo strutturale di ciascuna clausola), questo file
/// risponde alla domanda pratica: "qualunque sia la combinazione di filtri che l'utente
/// compone in UI, resta sempre veloce anche con 1.000.000 di spese?".
///
/// Le combinazioni sono generate come INSIEME DELLE PARTI (power set) dei 4 filtri sopra:
/// 2^4 = 16 combinazioni, dalla ricerca senza filtri (sola paginazione) a tutti e 4 i filtri
/// applicati insieme in AND. Questo garantisce copertura automatica anche se in futuro un
/// filtro venisse rimosso/aggiunto: basta aggiornare <see cref="BuildAllCombinations"/>.
///
/// Riusa la fixture condivisa "MediumDataset" (1.000.000 spese, 12 categorie, 100 anni di
/// storico — vedi <see cref="MediumDatasetFixture"/>) invece di seminare un proprio dataset:
/// seminare 1.000.000 di righe costa diversi secondi, e questa classe condivide la
/// collection con <see cref="DashboardStressTests"/> proprio per pagare quel costo una sola
/// volta per l'intera suite.
/// </summary>
[Collection("MediumDataset")]
public sealed class SearchFilterStressTests
{
    // Soglia "larga" per macchina di sviluppo/CI, stessa logica di QueryPerformanceTests
    // (target di prodotto su dispositivo reale: <50ms). Le combinazioni che includono il
    // filtro testuale (LIKE '%...%', non indicizzabile — vedi commento XML su SearchService)
    // ottengono una soglia raddoppiata, coerente con SearchAsync_TextFilter_IdentifiesFullTableScanCost
    // in QueryPerformanceTests.
    private const int IndexedFiltersThresholdMs = 300;
    private const int TextFilterThresholdMs = IndexedFiltersThresholdMs * 2;

    // Sottostringa scelta per matchare un numero di righe realistico e non banale (le spese
    // seminate da TestDataGenerator hanno titolo "Spesa di test #{i}" per i in [0, 1_000_000)):
    // "123" come sottostringa del numero compare in #123, #1230-#1239, #12300-#12399,
    // #123000-#123999 e in numeri come #51234, quindi esercita un LIKE con un numero di righe
    // risultato non trascurabile, a differenza di una sottostringa che isola una singola riga.
    private const string TextFilterSubstring = "Spesa di test #123";

    private readonly MediumDatasetFixture _fixture;
    private readonly ITestOutputHelper _output;

    public SearchFilterStressTests(MediumDatasetFixture fixture, ITestOutputHelper output)
    {
        _fixture = fixture;
        _output = output;
    }

    [Fact]
    public async Task SearchAsync_AllFilterCombinations_RespondWithinBudget()
    {
        var sut = new SearchService(_fixture.Database);
        var combinations = BuildAllCombinations();

        // Warm-up: un giro completo di tutte le combinazioni, non misurato, esclude il
        // costo one-time di compilazione dei piani di query SQLite per ciascuna forma di
        // query generata (stesso principio di DashboardStressTests/QueryPerformanceTests).
        foreach (var combo in combinations)
        {
            await sut.SearchAsync(combo.Query);
        }

        var timings = new List<(string Label, bool HasTextFilter, long Ms, int TotalCount)>();

        foreach (var combo in combinations)
        {
            var stopwatch = Stopwatch.StartNew();
            var result = await sut.SearchAsync(combo.Query);
            stopwatch.Stop();

            timings.Add((combo.Label, combo.HasTextFilter, stopwatch.ElapsedMilliseconds, result.TotalCount));
        }

        _output.WriteLine(
            $"=== SearchAsync: tutte le {combinations.Count} combinazioni di filtri " +
            $"(Categoria/Testo/Anno/Mese) | dataset: {MediumDatasetFixture.TotalExpenses} spese, " +
            $"{MediumDatasetFixture.CategoryCount} categorie, {MediumDatasetFixture.YearsOfHistory} anni di storico ===");

        foreach (var (label, hasTextFilter, ms, totalCount) in timings.OrderByDescending(t => t.Ms))
        {
            var marker = hasTextFilter ? "[LIKE]" : "      ";
            _output.WriteLine($"{marker} {label,-42} {ms,6} ms   (righe corrispondenti: {totalCount,9})");
        }

        var totalMs = timings.Sum(t => t.Ms);
        _output.WriteLine(new string('-', 72));
        _output.WriteLine($"{"TOTALE (tutte le combinazioni in sequenza)",-49} {totalMs,6} ms");

        foreach (var (label, hasTextFilter, ms, _) in timings)
        {
            var threshold = hasTextFilter ? TextFilterThresholdMs : IndexedFiltersThresholdMs;
            ms.Should().BeLessThan(threshold,
                $"la combinazione \"{label}\" ha impiegato {ms}ms, oltre la soglia di sicurezza " +
                $"{threshold}ms per macchina di sviluppo/CI ({(hasTextFilter ? "include filtro testuale, full scan" : "solo filtri indicizzati")})");
        }
    }

    /// <summary>
    /// Genera l'insieme delle parti dei 4 filtri (Categoria, Testo, Anno, Mese): 16
    /// combinazioni, da "nessun filtro" a "tutti e 4 insieme". Anno e Mese, quando
    /// combinati, si applicano in AND esattamente come farebbe l'utente in UI selezionando
    /// sia un anno che un mese specifico (vedi commento XML su SearchExpensesQuery.Month:
    /// Month è indipendente dall'anno, quindi filtra "quel mese, in qualunque anno" a meno
    /// che non sia ristretto da DateFrom/DateTo).
    /// </summary>
    private List<(string Label, SearchExpensesQuery Query, bool HasTextFilter)> BuildAllCombinations()
    {
        var categoryId = _fixture.Categories[0].Id;
        var year = DateTime.Today.Year;
        var month = DateTime.Today.Month;

        var yearStart = new DateTime(year, 1, 1);
        var yearEnd = new DateTime(year, 12, 31);

        var result = new List<(string, SearchExpensesQuery, bool)>();

        for (var flags = 0; flags < 16; flags++)
        {
            var includeCategory = (flags & 1) != 0;
            var includeText = (flags & 2) != 0;
            var includeYear = (flags & 4) != 0;
            var includeMonth = (flags & 8) != 0;

            var query = new SearchExpensesQuery(
                Text: includeText ? TextFilterSubstring : null,
                DateFrom: includeYear ? yearStart : null,
                DateTo: includeYear ? yearEnd : null,
                Month: includeMonth ? month : null,
                CategoryId: includeCategory ? categoryId : null);

            var labelParts = new List<string>();
            if (includeCategory) labelParts.Add("Categoria");
            if (includeText) labelParts.Add("Testo");
            if (includeYear) labelParts.Add($"Anno({year})");
            if (includeMonth) labelParts.Add($"Mese({month})");

            var label = labelParts.Count == 0 ? "Nessun filtro (solo paginazione)" : string.Join(" + ", labelParts);

            result.Add((label, query, includeText));
        }

        return result;
    }
}
