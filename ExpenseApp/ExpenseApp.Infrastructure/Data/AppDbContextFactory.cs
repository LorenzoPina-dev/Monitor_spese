using Microsoft.EntityFrameworkCore;

namespace ExpenseApp.Infrastructure.Data;

/// <summary>
/// Astrazione per la creazione di istanze di <see cref="AppDbContext"/>.
/// Preferita rispetto all'iniezione diretta di un singolo <see cref="AppDbContext"/> scoped,
/// perché in MAUI il ciclo di vita "scoped" tradizionale di ASP.NET non esiste: le ViewModel
/// vivono spesso più a lungo di una singola operazione DB, quindi ogni operazione crea
/// (tramite questa factory, con overhead minimo) un DbContext short-lived e lo dispone
/// subito dopo l'uso (pattern "unit of work per operazione").
/// </summary>
public interface IAppDbContextFactory
{
    /// <summary>
    /// Da invocare una sola volta all'avvio dell'app (tipicamente da MauiProgram):
    /// recupera/genera la passphrase SQLCipher e prepara la connection string,
    /// così le chiamate successive a <see cref="CreateDbContext"/> restano sincrone
    /// e performanti (nessuna latenza di SecureStorage ad ogni query).
    /// </summary>
    Task InitializeAsync();

    /// <summary>
    /// Crea una nuova istanza di AppDbContext pronta all'uso. Il chiamante è
    /// responsabile del Dispose (idealmente tramite "await using").
    /// </summary>
    AppDbContext CreateDbContext();
}

public sealed class AppDbContextFactory : IAppDbContextFactory
{
    private readonly ISqliteConnectionFactory _connectionFactory;
    private string? _cachedConnectionString;
    private readonly SemaphoreSlim _initLock = new(1, 1);

    public AppDbContextFactory(ISqliteConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task InitializeAsync()
    {
        if (_cachedConnectionString is not null)
        {
            return;
        }

        await _initLock.WaitAsync().ConfigureAwait(false);
        try
        {
            _cachedConnectionString ??= await _connectionFactory
                .CreateEncryptedConnectionStringAsync()
                .ConfigureAwait(false);
        }
        finally
        {
            _initLock.Release();
        }
    }

    public AppDbContext CreateDbContext()
    {
        if (_cachedConnectionString is null)
        {
            // Fail-fast esplicito piuttosto che un NullReferenceException a valle:
            // segnala un errore di composizione/ordine di avvio (InitializeAsync
            // dimenticato in MauiProgram) in modo chiaro e diagnosticabile.
            throw new InvalidOperationException(
                $"{nameof(AppDbContextFactory)} non è stato inizializzato. " +
                $"Invocare {nameof(InitializeAsync)}() durante l'avvio dell'app prima di creare un DbContext.");
        }

        var optionsBuilder = new DbContextOptionsBuilder<AppDbContext>();
        optionsBuilder.UseSqlite(_cachedConnectionString);

        return new AppDbContext(optionsBuilder.Options);
    }
}
