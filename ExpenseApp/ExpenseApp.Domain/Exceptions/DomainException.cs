namespace ExpenseApp.Domain.Exceptions;

/// <summary>
/// Eccezione lanciata quando viene violata una regola di business del Domain Layer.
/// Va sempre preferita a eccezioni generiche (ArgumentException, InvalidOperationException)
/// per rendere esplicito che si tratta di una violazione di invariante di dominio,
/// distinguibile e gestibile in modo specifico dai layer superiori (Application/Presentation).
/// </summary>
public sealed class DomainException : Exception
{
    public DomainException(string message) : base(message)
    {
    }

    public DomainException(string message, Exception innerException) : base(message, innerException)
    {
    }
}
