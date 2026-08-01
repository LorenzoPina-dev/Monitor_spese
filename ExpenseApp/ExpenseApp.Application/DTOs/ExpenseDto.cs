namespace ExpenseApp.Application.DTOs;

/// <summary>
/// Rappresentazione a sola lettura di una <see cref="ExpenseApp.Domain.Entities.Expense"/>,
/// arricchita con i dati di visualizzazione della categoria (nome, colore, icona) già
/// "denormalizzati" dal Service tramite JOIN lato database: la UI (liste, dettaglio spesa)
/// non deve mai eseguire una query separata per risolvere la categoria di ogni riga.
/// </summary>
public sealed record ExpenseDto(
    Guid Id,
    decimal Amount,
    string Title,
    string? Description,
    DateTime Date,
    Guid CategoryId,
    string CategoryName,
    string CategoryColorHex,
    string CategoryIconName);
