# Diagramma di Sequenza — Avvio dell'applicazione (Composition Root)

Mostra l'inizializzazione di `MauiProgram.CreateMauiApp()`: assemblaggio dei 4 layer via
DI, apertura del database cifrato, creazione schema, seed dati di default.

```mermaid
sequenceDiagram
    participant OS as Bootstrap nativo\n(MainActivity/AppDelegate)
    participant MP as MauiProgram
    participant DI as ServiceCollection (DI Container)
    participant SqlCipher as SqlCipherInitializer
    participant SecStore as SecurityService / SecureStorage
    participant ConnFactory as SqliteConnectionFactory
    participant CtxFactory as AppDbContextFactory
    participant Db as AppDbContext / SQLite file
    participant Fts as ExpensesFtsSchemaInitializer

    OS->>MP: CreateMauiApp()
    MP->>MP: UseMauiApp<App>(), UseSkiaSharp(), UseLiveCharts()
    MP->>DI: builder.Services.AddExpenseAppInfrastructure()
    DI->>SqlCipher: EnsureInitialized()
    Note over SqlCipher: Registra provider nativo\nSQLite3 Multiple Ciphers\n(idempotente)
    DI->>DI: registra ISecureStorageAdapter,\nISecurityService, ISqliteConnectionFactory,\nIAppDbContextFactory (Singleton)

    MP->>DI: builder.Services.AddExpenseAppApplication()
    DI->>DI: registra IExpenseService, IAnalyticsService,\nISearchService, ICategoryService,\nIBudgetService, IDataPortabilityService (Singleton)

    MP->>DI: RegisterPresentation(services)
    DI->>DI: registra AppShell, MainPage/MainViewModel (Singleton),\nAnalyticsPage/AnalyticsViewModel (Singleton),\nAddExpensePage/AddExpenseViewModel (Transient)

    MP->>DI: builder.Build()
    DI-->>MP: MauiApp app (container pronto)

    MP->>CtxFactory: InitializeDatabase(app.Services)
    CtxFactory->>ConnFactory: CreateEncryptedConnectionStringAsync()
    ConnFactory->>SecStore: GetOrCreateDatabasePassphraseAsync()

    alt passphrase esistente in SecureStorage
        SecStore-->>ConnFactory: passphrase (Base64, 256 bit)
    else primo avvio
        SecStore->>SecStore: GenerateSecurePassphrase() (CSPRNG)
        SecStore->>SecStore: SetAsync(PassphraseStorageKey, newPassphrase)
        SecStore-->>ConnFactory: nuova passphrase
    else SecureStorage illeggibile + DB già esistente su disco
        SecStore-->>ConnFactory: throw SecureStorageUnavailableException
        ConnFactory-->>MP: propaga eccezione
        MP->>MP: throw InvalidOperationException\n(avvio interrotto, richiede intervento utente)
    end

    ConnFactory-->>CtxFactory: connection string cifrata\n(cipher=sqlcipher&legacy=4)
    CtxFactory->>CtxFactory: cache connection string

    MP->>Db: context.Database.EnsureCreated()
    Note over Db: Crea tabelle/indici da\nAppDbContext.OnModelCreating\n(solo se DB non esiste già)
    MP->>Db: EnsureBudgetsTableExists(context)
    Note over Db: CREATE TABLE IF NOT EXISTS\n(retrocompatibilità DB pre-Budget)

    MP->>Fts: ExpensesFtsSchemaInitializer.EnsureCreatedAsync(context)
    alt FTS5/trigram disponibile sulla piattaforma
        Fts->>Db: CREATE VIRTUAL TABLE Expenses_Fts + trigger + backfill
    else non disponibile
        Fts-->>MP: eccezione catturata e loggata\n(NON blocca l'avvio, solo ricerca degradata)
    end

    MP->>Db: SeedDefaultCategoriesIfEmpty(context)
    alt nessuna categoria presente
        Db->>Db: INSERT 6 categorie di default\n(Alimentari, Trasporti, Casa, Svago, Salute, Altro)
    end

    MP-->>OS: MauiApp pronta, mostra AppShell/MainPage
```
