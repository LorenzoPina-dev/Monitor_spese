using ExpenseApp.Application.DTOs;

namespace ExpenseApp.Application.Interfaces;

/// <summary>
/// Servizio di sola lettura per l'alimentazione dei grafici (LiveCharts2). Per contratto
/// architetturale, OGNI metodo di questa interfaccia legge ESCLUSIVAMENTE dalla tabella
/// pre-aggregata MonthlySummaries: mai una SUM/GROUP BY su Expenses a runtime.
/// Questo è ciò che garantisce rendering "istantaneo" (&lt; 5ms) indipendentemente
/// dal numero di spese storiche presenti nel database.
/// </summary>
public interface IAnalyticsService
{
    /// <summary>
    /// Tutti i bucket mensili (una riga per ogni combinazione mese/categoria) di un
    /// determinato anno. Usato per il grafico "andamento spese per categoria nell'anno".
    /// </summary>
    Task<IReadOnlyList<MonthlySummaryDto>> GetMonthlySummariesForYearAsync(int year, CancellationToken cancellationToken = default);

    /// <summary>
    /// Ripartizione per categoria di un singolo mese (es. grafico a torta "Ottobre 2025").
    /// </summary>
    Task<IReadOnlyList<MonthlySummaryDto>> GetCategoryBreakdownForMonthAsync(int year, int month, CancellationToken cancellationToken = default);

    /// <summary>
    /// Trend pluriennale di una singola categoria (es. "Alimentari negli ultimi 5 anni"),
    /// un punto per ogni mese nell'intervallo [fromYear, toYear].
    /// </summary>
    Task<IReadOnlyList<MonthlySummaryDto>> GetCategoryTrendAsync(
        Guid categoryId,
        int fromYear,
        int toYear,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Totale speso in un determinato mese, su tutte le categorie. Somma pochi valori
    /// già aggregati (al più una riga per categoria esistente), quindi istantanea.
    /// </summary>
    Task<decimal> GetTotalForMonthAsync(int year, int month, CancellationToken cancellationToken = default);

    /// <summary>
    /// Totale speso in un determinato anno, su tutte le categorie.
    /// </summary>
    Task<decimal> GetTotalForYearAsync(int year, CancellationToken cancellationToken = default);

    /// <summary>
    /// Totale speso per ogni singolo giorno di un mese (Heatmap del calendario). ECCEZIONE
    /// MOTIVATA alla regola generale della classe ("solo MonthlySummaries"): la
    /// pre-aggregazione ha granularità mensile, non giornaliera, quindi qui è necessario
    /// interrogare la tabella Expenses. Il costo resta comunque contenuto: il filtro su
    /// Date sfrutta IX_Expenses_Date ed è limitato a un singolo mese (al più ~31 righe di
    /// output, indipendentemente da quante spese storiche esistano in totale).
    /// </summary>
    Task<IReadOnlyList<DailySpendingDto>> GetDailySpendingForMonthAsync(int year, int month, CancellationToken cancellationToken = default);

    /// <summary>
    /// Per ogni categoria con almeno un movimento nel periodo, confronta la spesa del mese
    /// selezionato con la media mensile degli <paramref name="historyMonths"/> mesi
    /// immediatamente precedenti (esclusi quelli senza alcun movimento). Alimenta il Radar
    /// Chart "profilo di spesa del mese vs media storica". Legge solo MonthlySummaries.
    /// </summary>
    Task<IReadOnlyList<CategoryRadarPointDto>> GetRadarComparisonAsync(
        int year,
        int month,
        int historyMonths = 6,
        CancellationToken cancellationToken = default);
}
