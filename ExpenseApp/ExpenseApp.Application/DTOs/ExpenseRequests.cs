namespace ExpenseApp.Application.DTOs;

/// <summary>
/// Payload in ingresso per la creazione di una nuova spesa. Volutamente non coincide
/// con <see cref="ExpenseDto"/> (che è invece un dato in uscita, arricchito con la
/// categoria): separare i due contratti evita che la UI possa "reinviare" un DTO
/// letto dal server con campi che non dovrebbe poter impostare (es. Id).
/// </summary>
public sealed record CreateExpenseRequest(
    decimal Amount,
    string Title,
    string? Description,
    DateTime Date,
    Guid CategoryId);

/// <summary>
/// Payload in ingresso per l'aggiornamento di una spesa esistente (form "Modifica spesa").
/// Contiene sempre tutti i campi modificabili: il Service applica le modifiche in blocco
/// tramite <see cref="ExpenseApp.Domain.Entities.Expense.ApplyChanges"/> per evitare
/// più aggiornamenti separati di UpdatedAtUtc e più tocchi alla MonthlySummary.
/// </summary>
public sealed record UpdateExpenseRequest(
    decimal Amount,
    string Title,
    string? Description,
    DateTime Date,
    Guid CategoryId);
