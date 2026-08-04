using ExpenseApp.Infrastructure.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace ExpenseApp.Application.Tests.TestSupport;

/// <summary>
/// Implementa <see cref="IAppDbContextFactory"/> appoggiandosi a un file SQLite temporaneo
/// e isolato (uno per istanza), invece che al percorso reale gestito da
/// SqliteConnectionFactory (che dipende da Microsoft.Maui.Storage.FileSystem/SecureStorage,
/// non disponibili in un host di unit test).
///
/// Questo è esattamente il punto di estensione per cui ExpenseService/AnalyticsService/
/// SearchService/CategoryService dipendono dall'ASTRAZIONE IAppDbContextFactory e non
/// direttamente da SqliteConnectionFactory: possiamo testare tutta la logica applicativa
/// (incluse le transazioni atomiche) contro un vero motore SQLite, senza toccare MAUI.
///
/// Di default il database NON è cifrato (Password non impostata): la cifratura SQLCipher
/// è testata separatamente e in modo mirato in Security/SqlCipherEncryptionTests, dove
/// conta verificare la cifratura in sé, non la logica dei Services.
/// </summary>
public sealed class SqliteTestDatabase : IAppDbContextFactory, IAsyncDisposable
{
    private readonly DbContextOptions<AppDbContext> _options;

    // Connessione posseduta esplicitamente da QUESTA istanza (una per test, vedi IAsyncLifetime
    // in ExpenseServiceTests e affini) e tenuta aperta per tutta la sua vita. EF Core, quando gli
    // si passa un'istanza di SqliteConnection (overload UseSqlite(DbConnection)) invece di una
    // connection string, la riusa così com'è per ogni DbContext creato da CreateDbContext() e NON
    // la mette nel pool ADO.NET condiviso a livello di processo. Questo isola completamente la
    // pulizia in DisposeAsync a QUESTA connessione: niente più bisogno di
    // SqliteConnection.ClearAllPools() (che è globale al processo — vedi commento in DisposeAsync).
    private readonly SqliteConnection _connection;

    public string FilePath { get; }

    public string ConnectionString { get; }

    public SqliteTestDatabase(string? passphrase = null)
    {
        // Con Microsoft.EntityFrameworkCore.Sqlite.Core (vedi csproj), nessun bundle nativo viene
        // auto-inizializzato da EF Core: va registrato esplicitamente, PRIMA di aprire qualunque
        // connessione (anche non cifrata, come questa quando passphrase e' null), il provider
        // SQLite3 Multiple Ciphers. Idempotente: sicuro da chiamare da ogni test/istanza, anche
        // in esecuzione parallela tra classi di test diverse (xUnit).
        SqlCipherInitializer.EnsureInitialized();

        FilePath = Path.Combine(Path.GetTempPath(), $"expenseapp_test_{Guid.NewGuid():N}.db3");

        var connectionStringBuilder = new SqliteConnectionStringBuilder
        {
            // Quando c'e' una passphrase, il Data Source e' un URI "file:" con i parametri
            // cipher=sqlcipher&legacy=4 (vedi SqlCipherConnectionStringHelper): con SQLite3
            // Multiple Ciphers lo schema SQLCipher non e' piu' il default (a differenza del
            // vecchio bundle_e_sqlcipher) e va selezionato esplicitamente per ogni connessione.
            // Senza passphrase (DB non cifrato per i test che non riguardano la sicurezza)
            // basta il percorso semplice: nessuno schema di cifratura viene attivato.
            DataSource = string.IsNullOrEmpty(passphrase)
                ? FilePath
                : SqlCipherConnectionStringHelper.BuildEncryptedDataSource(FilePath),
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Private,
        };

        if (!string.IsNullOrEmpty(passphrase))
        {
            connectionStringBuilder.Password = passphrase;
        }

        ConnectionString = connectionStringBuilder.ConnectionString;

        _connection = new SqliteConnection(ConnectionString);
        _connection.Open();

        var optionsBuilder = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(_connection);

        _options = optionsBuilder.Options;
    }

    /// <summary>
    /// No-op: a differenza della factory reale, qui la connection string è già pronta
    /// dal costruttore (nessuna passphrase da recuperare da SecureStorage in modo asincrono).
    /// </summary>
    public Task InitializeAsync() => Task.CompletedTask;

    public AppDbContext CreateDbContext() => new(_options);

    /// <summary>
    /// Chiude la connessione di QUESTA istanza e ne libera l'handle nativo sul file. A differenza
    /// di una semplice _connection.CloseAsync(), qui serve anche SqliteConnection.ClearPool(...):
    /// Microsoft.Data.Sqlite mantiene un pool INTERNO dell'handle sqlite3 nativo per ogni singola
    /// connection string, distinto dal pool ADO.NET "di alto livello"; Close() da solo restituisce
    /// la connessione a QUEL pool ma non chiude davvero il file a livello di sistema operativo
    /// (serve per il riuso rapido tra CreateDbContext() successivi). ClearPool(_connection),
    /// a differenza del vecchio ClearAllPools() globale, svuota SOLO il pool associato alla
    /// connection string di QUESTA istanza (resa comunque unica dal GUID nel percorso del file),
    /// quindi non tocca le connessioni/i pool di altri test in esecuzione concorrente.
    /// Serve nei rari casi in cui un test debba rilasciare deterministicamente il lock sul file
    /// fisico PRIMA della fine del proprio ciclo di vita: es. per leggerne i byte grezzi da disco
    /// o per riaprirlo con una passphrase diversa (vedi Security/SqlCipherEncryptionTests). Dopo
    /// la chiamata, ogni ulteriore CreateDbContext()/uso della connessione non è più valido: usarla
    /// solo come ultima operazione prima di ispezionare il file dall'esterno.
    /// </summary>
    public async Task CloseConnectionAsync()
    {
        await _connection.CloseAsync();
        SqliteConnection.ClearPool(_connection);
    }

    /// <summary>
    /// Crea lo schema (tabelle + indici) sul file temporaneo. Da invocare una volta sola
    /// all'inizio di ogni test (o della fixture, per i test di performance/scalabilità
    /// con dataset condiviso).
    /// </summary>
    public async Task InitializeSchemaAsync()
    {
        await using var context = CreateDbContext();
        await context.Database.EnsureCreatedAsync();

        // Crea la tabella virtuale FTS5 (tokenizer trigram) e i trigger di sincronizzazione
        // usati da SearchService per il filtro testuale: vedi ExpensesFtsSchemaInitializer.
        // Eseguito qui, PRIMA di qualunque seed, cosi' i trigger sono gia' attivi quando
        // TestDataGenerator.SeedAsync inserisce le spese (l'indice si popola incrementalmente,
        // riga per riga, esattamente come accadrebbe in produzione durante l'uso reale dell'app).
        await ExpensesFtsSchemaInitializer.EnsureCreatedAsync(context);
    }

    public async ValueTask DisposeAsync()
    {
        // CORREZIONE: prima si chiamava SqliteConnection.ClearAllPools() per liberare il file
        // prima di eliminarlo. Il problema è che ClearAllPools() è GLOBALE A TUTTO IL PROCESSO:
        // chiude i pool di connessione di OGNI test, non solo di questo. xUnit esegue classi di
        // test diverse in parallelo di default, quindi il DisposeAsync di un test poteva chiudere
        // la connessione nativa SQLite di un test concorrente ancora in esecuzione in un'altra
        // classe, causando un ObjectDisposedException su 'SQLitePCL.sqlite3' del tutto estraneo
        // al test che stava effettivamente terminando (flakiness intermittente in Test Explorer).
        //
        // Ora ogni istanza possiede la propria SqliteConnection esplicita (vedi costruttore):
        // basta chiuderla e liberarne il pool nativo (ClearPool, scoped a QUESTA connection
        // string), senza toccare i pool degli altri test -- stessa ragione spiegata in dettaglio
        // su CloseConnectionAsync().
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
            // Best-effort cleanup: un file temporaneo rimasto orfano in %TEMP% non
            // compromette la correttezza dei test, solo un po' di spazio disco.
        }
    }
}
