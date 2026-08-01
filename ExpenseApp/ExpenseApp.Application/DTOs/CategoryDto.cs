namespace ExpenseApp.Application.DTOs;

/// <summary>
/// Rappresentazione a sola lettura di una <see cref="ExpenseApp.Domain.Entities.Category"/>,
/// pensata per il binding diretto in UI (liste categorie, picker, legende dei grafici).
/// Essendo un record immutabile, elimina il rischio che la Presentation Layer modifichi
/// per errore uno stato che dovrebbe invece passare sempre dai metodi del Service
/// (che a loro volta invocano i metodi di dominio incapsulati su Category).
/// </summary>
public sealed record CategoryDto(
    Guid Id,
    string Name,
    string ColorHex,
    string IconName);
