namespace ExpenseApp.Application.DTOs;

/// <summary>
/// Totale speso in un singolo giorno. Alimenta la Heatmap del calendario in AnalyticsPage.
/// A differenza degli altri DTO di IAnalyticsService, questo richiede necessariamente una
/// query sulla tabella Expenses (mai su MonthlySummaries, che aggrega solo a livello di
/// mese/categoria e non ha granularità giornaliera): vedi il commento su
/// AnalyticsService.GetDailySpendingForMonthAsync per i dettagli di questa eccezione
/// motivata alla regola "AnalyticsService legge solo MonthlySummaries".
/// </summary>
public sealed record DailySpendingDto(DateTime Date, decimal TotalAmount);
