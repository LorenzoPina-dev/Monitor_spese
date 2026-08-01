using ExpenseApp.Application.DTOs;
using ExpenseApp.Domain.Entities;

namespace ExpenseApp.Application.Mapping;

/// <summary>
/// Metodi di estensione per la conversione da entità di dominio a DTO applicativi.
/// Centralizzati qui per evitare che la logica di mapping si disperda/duplichi tra
/// i vari Services (ExpenseService, AnalyticsService, SearchService).
/// </summary>
internal static class MappingExtensions
{
    public static CategoryDto ToDto(this Category category) =>
        new(category.Id, category.Name, category.ColorHex, category.IconName);

    public static ExpenseDto ToDto(this Expense expense, Category category) =>
        new(
            expense.Id,
            expense.Amount,
            expense.Title,
            expense.Description,
            expense.Date,
            expense.CategoryId,
            category.Name,
            category.ColorHex,
            category.IconName);

    public static MonthlySummaryDto ToDto(this MonthlySummary summary, Category category) =>
        new(
            summary.Year,
            summary.Month,
            summary.CategoryId,
            category.Name,
            category.ColorHex,
            summary.TotalAmount,
            summary.ExpenseCount);
}
