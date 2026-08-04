namespace ExpenseApp.Application.DTOs;

/// <summary>
/// Confronto, per una singola categoria, tra la spesa del mese selezionato e la media
/// storica calcolata sugli N mesi precedenti (vedi
/// IAnalyticsService.GetRadarComparisonAsync). Alimenta il Radar Chart "profilo del mese
/// vs media storica" in AnalyticsPage.
/// </summary>
public sealed record CategoryRadarPointDto(
    Guid CategoryId,
    string CategoryName,
    string CategoryColorHex,
    decimal CurrentAmount,
    decimal HistoricalAverageAmount);
