# Diagramma di Classe — ExpenseApp.Infrastructure

Persistenza (EF Core + SQLite/SQLCipher) e sicurezza (gestione chiave di cifratura).
`AppDbContext` mappa direttamente le entità del Domain Layer (nessun modello di
persistenza duplicato: EF Core popola le proprietà con setter privati via reflection).

```mermaid
classDiagram
    class AppDbContext {
        <<sealed, DbContext>>
        +DbSet~Expense~ Expenses
        +DbSet~Category~ Categories
        +DbSet~MonthlySummary~ MonthlySummaries
        +DbSet~Budget~ Budgets
        +AppDbContext(options)
        #OnConfiguring(optionsBuilder) void
        +SaveChangesAsync(ct) Task~int~
        +EnsurePragmasAsync(ct) Task
        #OnModelCreating(modelBuilder) void
        -ConfigureCategory(modelBuilder)$ void
        -ConfigureExpense(modelBuilder)$ void
        -ConfigureMonthlySummary(modelBuilder)$ void
        -ConfigureBudget(modelBuilder)$ void
    }

    class IAppDbContextFactory {
        <<interface>>
        +InitializeAsync() Task
        +CreateDbContext() AppDbContext
    }

    class AppDbContextFactory {
        <<sealed>>
        -ISqliteConnectionFactory _connectionFactory
        -string? _cachedConnectionString
        -SemaphoreSlim _initLock
        +AppDbContextFactory(connectionFactory)
        +InitializeAsync() Task
        +CreateDbContext() AppDbContext
    }

    class ISqliteConnectionFactory {
        <<interface>>
        +CreateEncryptedConnectionStringAsync() Task~string~
        +string DatabaseFilePath
    }

    class SqliteConnectionFactory {
        <<sealed>>
        -ISecurityService _securityService
        +SqliteConnectionFactory(securityService)
        +DatabaseFilePath string
        +CreateEncryptedConnectionStringAsync() Task~string~
    }

    class DatabasePathProvider {
        <<static>>
        -const string DatabaseFileName = "expenseapp.db3"
        +GetDatabaseFilePath()$ string
    }

    class SqlCipherInitializer {
        <<static>>
        -bool _initialized$
        -object Lock$
        +EnsureInitialized()$ void
    }

    class SqlCipherConnectionStringHelper {
        <<static>>
        +BuildEncryptedDataSource(databaseFilePath)$ string
    }

    class ExpensesFtsSchemaInitializer {
        <<static>>
        -const string FtsTableName = "Expenses_Fts"
        +EnsureCreatedAsync(context, ct)$ Task
        -TableExistsAsync(connection, ct)$ Task~bool~
        -ExecuteAsync(connection, transaction, sql, ct)$ Task
    }

    class ISecurityService {
        <<interface>>
        +GetOrCreateDatabasePassphraseAsync() Task~string~
        +RegenerateDatabasePassphraseAsync() Task~string~
        +ClearDatabasePassphrase() void
    }

    class SecurityService {
        <<sealed>>
        -const string PassphraseStorageKey$
        -const int KeySizeInBytes = 32
        -SemaphoreSlim InitializationLock$
        -ISecureStorageAdapter _secureStorage
        -Func~bool~ _databaseFileAlreadyExists
        +SecurityService(secureStorage)
        +GetOrCreateDatabasePassphraseAsync() Task~string~
        +RegenerateDatabasePassphraseAsync() Task~string~
        +ClearDatabasePassphrase() void
        -TryGetPassphraseAsync() Task~string?~
        -GenerateSecurePassphrase()$ string
    }

    class ISecureStorageAdapter {
        <<interface>>
        +GetAsync(key) Task~string?~
        +SetAsync(key, value) Task
        +Remove(key) bool
    }

    class MauiSecureStorageAdapter {
        <<sealed>>
        +GetAsync(key) Task~string?~
        +SetAsync(key, value) Task
        +Remove(key) bool
    }

    class SecureStorageUnavailableException {
        <<sealed, Exception>>
        +SecureStorageUnavailableException(message, innerException)
    }

    IAppDbContextFactory <|.. AppDbContextFactory
    ISqliteConnectionFactory <|.. SqliteConnectionFactory
    ISecurityService <|.. SecurityService
    ISecureStorageAdapter <|.. MauiSecureStorageAdapter

    AppDbContextFactory --> ISqliteConnectionFactory : usa
    AppDbContextFactory ..> AppDbContext : crea istanze
    SqliteConnectionFactory --> ISecurityService : usa
    SqliteConnectionFactory ..> DatabasePathProvider : usa
    SqliteConnectionFactory ..> SqlCipherConnectionStringHelper : usa
    SecurityService --> ISecureStorageAdapter : usa
    SecurityService ..> DatabasePathProvider : usa (default ctor)
    SecurityService ..> SecureStorageUnavailableException : lancia
    ExpensesFtsSchemaInitializer ..> AppDbContext : opera su

    AppDbContext ..> Expense : DbSet
    AppDbContext ..> Category : DbSet
    AppDbContext ..> MonthlySummary : DbSet
    AppDbContext ..> Budget : DbSet

    class Expense {
        <<Domain Entity>>
    }
    class Category {
        <<Domain Entity>>
    }
    class MonthlySummary {
        <<Domain Entity>>
    }
    class Budget {
        <<Domain Entity>>
    }
```

## Note tecniche rilevanti

- **SQLCipher via SQLite3 Multiple Ciphers**: `SqlCipherInitializer.EnsureInitialized()`
  registra il provider nativo `bundle_e_sqlite3mc` presso `SQLitePCLRaw`, invocato una sola
  volta all'avvio (idempotente). Lo schema di cifratura SQLCipher va selezionato
  esplicitamente per-connessione (`cipher=sqlcipher&legacy=4` nell'URI), a differenza del
  precedente `bundle_e_sqlcipher` (deprecato).
- **PRAGMA e transazioni**: `EnsurePragmasAsync` (foreign_keys, WAL, synchronous NORMAL)
  deve essere invocato **prima** di aprire una transazione esplicita: SQLite rifiuta di
  cambiare `journal_mode` mentre una transazione è già attiva.
- **Conversione `decimal → double`**: EF Core Sqlite non traduce in SQL `ORDER BY`/`SUM`
  su colonne `decimal` a precisione arbitraria; `Amount`, `TotalAmount`, `LimitAmount`
  sono quindi mappati con `.HasConversion<double>()`.
- **`IAppDbContextFactory` invece di `AppDbContext` scoped**: in MAUI non esiste un ciclo
  di vita "scoped" come in ASP.NET; ogni operazione crea un `DbContext` short-lived
  tramite la factory (pattern "unit of work per operazione").
- **FTS5 trigram**: `ExpensesFtsSchemaInitializer` crea in modo idempotente la tabella
  virtuale `Expenses_Fts` (external content, tokenizer trigram) + trigger di sync, per
  abilitare ricerche `LIKE '%testo%'` indicizzate.
