namespace ExpenseApp.Application.Common;

/// <summary>
/// Risultato di un'operazione applicativa priva di valore di ritorno (es. Delete).
/// Incapsula esito ed eventuale messaggio d'errore senza obbligare la Presentation Layer
/// a fare try/catch su <see cref="ExpenseApp.Domain.Exceptions.DomainException"/>: i Services
/// catturano le violazioni di dominio (validazioni su Amount, Title, ecc.) e le traducono
/// in un Result.Failure, mantenendo il flusso di controllo del ViewModel lineare e testabile.
/// </summary>
public class Result
{
    public bool IsSuccess { get; }
    public string? Error { get; }

    protected Result(bool isSuccess, string? error)
    {
        if (isSuccess && error is not null)
        {
            throw new InvalidOperationException("Un Result di successo non può avere un messaggio d'errore.");
        }

        if (!isSuccess && string.IsNullOrWhiteSpace(error))
        {
            throw new InvalidOperationException("Un Result fallito deve avere un messaggio d'errore.");
        }

        IsSuccess = isSuccess;
        Error = error;
    }

    public static Result Success() => new(true, null);

    public static Result Failure(string error) => new(false, error);

    public static Result<T> Success<T>(T value) => new(value, true, null);

    public static Result<T> Failure<T>(string error) => new(default, false, error);
}

/// <summary>
/// Variante generica di <see cref="Result"/> che veicola anche un valore (es. l'ExpenseDto
/// appena creato/aggiornato) in caso di successo.
/// </summary>
public sealed class Result<T> : Result
{
    public T? Value { get; }

    internal Result(T? value, bool isSuccess, string? error) : base(isSuccess, error)
    {
        Value = value;
    }
}
