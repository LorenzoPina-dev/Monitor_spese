namespace ExpenseApp.Application.DTOs;

/// <summary>
/// Rappresentazione a sola lettura di un bucket <see cref="ExpenseApp.Domain.Entities.MonthlySummary"/>,
/// arricchito con i dati della categoria per il rendering diretto nei grafici LiveCharts2
/// (colore della serie, nome in legenda) senza ulteriori lookup.
///
/// È l'UNICO DTO che AnalyticsService restituisce ai grafici: viene proiettato
/// esclusivamente dalla tabella pre-aggregata MonthlySummaries, mai da un SUM/GROUP BY
/// a runtime sulla tabella Expenses, così da garantire rendering &lt; 5ms anche con
/// 10+ anni di storico.
/// </summary>
public sealed record MonthlySummaryDto(
    int Year,
    int Month,
    Guid CategoryId,
    string CategoryName,
    string CategoryColorHex,
    decimal TotalAmount,
    int ExpenseCount);
