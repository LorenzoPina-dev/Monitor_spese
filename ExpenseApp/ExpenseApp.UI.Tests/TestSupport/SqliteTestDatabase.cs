using ExpenseApp.Infrastructure.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace ExpenseApp.UI.Tests.TestSupport;

/// <summary>
/// Copia minima e locale di ExpenseApp.Application.Tests/TestSupport/SqliteTestDatabase,
/// per non creare una dipendenza "test project → test project" tra i due progetti (che
/// complicherebbe la discovery dei test in Visual Studio senza benefici reali). Stessa
/// identica logica: un file SQLite temporaneo isolato per test, non cifrato (i ViewModel
/// non hanno alcuna conoscenza della cifratura, delegata interamente a Infrastructure).
/// </summary>
public sealed class SqliteTestDatabase : IAppDbContextFactory, IAsyncDisposable
{
    private readonly DbContextOptions<AppDbContext> _options;

    // Connessione posseduta esplicitamente da QUESTA istanza, tenuta aperta per tutta la sua vita
    // (stessa tecnica della copia in ExpenseApp.Application.Tests): isola completamente il cleanup
    // in DisposeAsync a QUESTA connessione, senza bisogno di SqliteConnection.ClearAllPools()
    // (globale al processo: interferirebbe con test concorrenti di altre classi, xUnit esegue
    // classi diverse in parallelo di default).
    private readonly SqliteConnection _connection;

    public string FilePath { get; }

    public SqliteTestDatabase()
    {
        // Con Microsoft.EntityFrameworkCore.Sqlite.Core (vedi csproj), nessun bundle nativo viene
        // auto-inizializzato da EF Core: va registrato esplicitamente il provider SQLite3 Multiple
        // Ciphers PRIMA di aprire questa connessione (anche se qui non cifrata), per evitare che
        // resti privo di un provider registrato del tutto. Idempotente e sicuro anche in esecuzione
        // parallela tra classi di test diverse.
        SqlCipherInitializer.EnsureInitialized();

        FilePath = Path.Combine(Path.GetTempPath(), $"expenseapp_uitest_{Guid.NewGuid():N}.db3");

        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = FilePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Private,
        }.ConnectionString;

        _connection = new SqliteConnection(connectionString);
        _connection.Open();

        _options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_connection).Options;
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public AppDbContext CreateDbContext() => new(_options);

    public async Task InitializeSchemaAsync()
    {
        await using var context = CreateDbContext();
        await context.Database.EnsureCreatedAsync();
    }

    public async ValueTask DisposeAsync()
    {
        // CORREZIONE: prima si chiamava SqliteConnection.ClearAllPools() (globale al processo).
        // Ora la connessione e' posseduta da QUESTA istanza: si chiude e libera solo il proprio
        // pool nativo scoped alla propria connection string (unica per via del GUID nel percorso
        // del file), senza toccare le connessioni di altri test in esecuzione concorrente.
        await _connection.CloseAsync();
        SqliteConnection.ClearPool(_connection);
        await _connection.DisposeAsync();

        await Task.Run(() =>
        {
            TryDelete(FilePath);
            TryDelete(FilePath + "-wal");
            TryDelete(FilePath + "-shm");
        });
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
    }
}
