namespace ExpenseApp.Application.DTOs;

/// <summary>
/// Modelli di serializzazione per l'export/import JSON completo (backup/ripristino).
/// Deliberatamente SEPARATI dai DTO "di lettura" (CategoryDto, ExpenseDto...): quelli sono
/// pensati per il binding UI e possono evolvere liberamente; questi sono un CONTRATTO DI
/// FORMATO FILE che deve restare stabile/retrocompatibile tra versioni dell'app (da qui
/// anche <see cref="ExportBundleDto.SchemaVersion"/>).
/// </summary>
public sealed record ExportedCategoryDto(Guid Id, string Name, string ColorHex, string IconName);

public sealed record ExportedExpenseDto(
    Guid Id,
    decimal Amount,
    string Title,
    string? Description,
    DateTime Date,
    Guid CategoryId,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc);

public sealed record ExportedBudgetDto(Guid Id, Guid CategoryId, int Year, int Month, decimal LimitAmount);

/// <summary>
/// Contenuto completo di un export JSON: categorie, spese e budget. Le MonthlySummaries
/// NON vengono esportate: sono un dato derivato, ricalcolato automaticamente dalle spese
/// ad ogni import (vedi DataPortabilityService.RecomputeAllMonthlySummariesAsync).
/// </summary>
public sealed record ExportBundleDto(
    int SchemaVersion,
    DateTime ExportedAtUtc,
    IReadOnlyList<ExportedCategoryDto> Categories,
    IReadOnlyList<ExportedExpenseDto> Expenses,
    IReadOnlyList<ExportedBudgetDto> Budgets);

/// <summary>
/// Esito di un'operazione di import: quante entità sono state create ex-novo, quante
/// aggiornate (upsert su Id già esistente), ed eventuali avvisi non bloccanti (es. righe
/// CSV scartate perché malformate) da mostrare all'utente dopo l'import.
/// </summary>
public sealed record ImportSummaryDto(
    int CategoriesCreated,
    int CategoriesUpdated,
    int ExpensesCreated,
    int ExpensesUpdated,
    int BudgetsCreated,
    int BudgetsUpdated,
    IReadOnlyList<string> Warnings);
