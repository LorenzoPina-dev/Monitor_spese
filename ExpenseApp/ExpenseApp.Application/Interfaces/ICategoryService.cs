using ExpenseApp.Application.Common;
using ExpenseApp.Application.DTOs;

namespace ExpenseApp.Application.Interfaces;

/// <summary>
/// Servizio applicativo per la gestione delle categorie di spesa. Necessario come
/// dipendenza di AddExpenseViewModel (popolare il picker categorie) e delle schermate
/// di configurazione dell'app.
/// </summary>
public interface ICategoryService
{
    Task<IReadOnlyList<CategoryDto>> GetAllAsync(CancellationToken cancellationToken = default);

    Task<CategoryDto?> GetByIdAsync(Guid categoryId, CancellationToken cancellationToken = default);

    Task<Result<CategoryDto>> CreateAsync(string name, string colorHex, string iconName, CancellationToken cancellationToken = default);

    Task<Result<CategoryDto>> UpdateAsync(Guid categoryId, string name, string colorHex, string iconName, CancellationToken cancellationToken = default);

    /// <summary>
    /// Elimina una categoria SOLO se non esistono spese collegate (protegge l'integrità
    /// referenziale già garantita a livello di schema da DeleteBehavior.Restrict,
    /// restituendo però un errore applicativo leggibile invece di un'eccezione SQLite).
    /// </summary>
    Task<Result> DeleteAsync(Guid categoryId, CancellationToken cancellationToken = default);
}
