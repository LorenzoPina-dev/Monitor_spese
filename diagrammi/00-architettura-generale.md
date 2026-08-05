# Architettura Generale — ExpenseApp (Clean Architecture, .NET MAUI)

Panoramica dei 4 layer del progetto e della direzione delle dipendenze
(sempre dal basso verso l'alto: `Domain ← Infrastructure ← Application ← UI`).
Composition root: `ExpenseApp.UI/MauiProgram.cs`.

```mermaid
flowchart TB
    subgraph UI["🖥️ ExpenseApp.UI — Presentation Layer (.NET MAUI + CommunityToolkit.Mvvm)"]
        direction TB
        Shell["AppShell (Shell)"]
        Views["Views\n(MainPage, AddExpensePage, AnalyticsPage)"]
        VMs["ViewModels\n(MainViewModel, AddExpenseViewModel, AnalyticsViewModel)"]
        MauiProgram["MauiProgram.cs\n(Composition Root / DI bootstrap)"]
        Shell --> Views --> VMs
    end

    subgraph APP["⚙️ ExpenseApp.Application — Application Layer"]
        direction TB
        Interfaces["Interfaces\n(IExpenseService, ICategoryService, IBudgetService,\nIAnalyticsService, ISearchService, IDataPortabilityService)"]
        Services["Services\n(implementazioni concrete)"]
        DTOs["DTOs\n(ExpenseDto, CategoryDto, BudgetDto, MonthlySummaryDto, ...)"]
        Common["Common\n(Result, PagedResult, CsvUtils)"]
        Mapping["Mapping\n(MappingExtensions — Entity → DTO)"]
        Services --> Interfaces
        Services --> Mapping
        Services --> DTOs
    end

    subgraph INFRA["🗄️ ExpenseApp.Infrastructure — Infrastructure Layer"]
        direction TB
        Data["Data\n(AppDbContext, AppDbContextFactory,\nSqliteConnectionFactory, ExpensesFtsSchemaInitializer,\nSqlCipherInitializer, DatabasePathProvider)"]
        Security["Security\n(SecurityService, ISecureStorageAdapter)"]
        Data --> Security
    end

    subgraph DOMAIN["💎 ExpenseApp.Domain — Domain Layer (nessuna dipendenza esterna)"]
        direction TB
        Entities["Entities\n(Expense, Category, Budget, MonthlySummary)"]
        Exceptions["Exceptions\n(DomainException)"]
        Entities --> Exceptions
    end

    UI -->|usa via DI: I*Service| APP
    APP -->|usa: IAppDbContextFactory, AppDbContext| INFRA
    APP -->|mappa/valida| DOMAIN
    INFRA -->|EF Core mappa direttamente| DOMAIN
    MauiProgram -.->|assembla tutti i layer| UI
    MauiProgram -.-> APP
    MauiProgram -.-> INFRA

    style DOMAIN fill:#dff5e1,stroke:#2e7d32
    style INFRA fill:#e3f2fd,stroke:#1565c0
    style APP fill:#fff8e1,stroke:#f9a825
    style UI fill:#fce4ec,stroke:#ad1457
```

## Principi chiave osservati nel codice

- **Domain Layer puro**: entità (`Expense`, `Category`, `Budget`, `MonthlySummary`) con
  costruttori privati + factory method statici (`Create`/`Reconstruct`), nessun setter
  pubblico, invarianti di business validate internamente e centralizzate.
- **Pre-aggregazione (`MonthlySummary`)**: ogni scrittura su `Expenses` aggiorna, nella
  stessa transazione DB, il bucket `MonthlySummary` corrispondente. `IAnalyticsService`
  legge quasi esclusivamente da `MonthlySummaries` (mai `SUM`/`GROUP BY` su `Expenses` a
  runtime), tranne l'eccezione motivata della Heatmap giornaliera.
- **`Result` / `Result<T>`**: pattern per propagare errori applicativi senza eccezioni non
  gestite verso i ViewModel.
- **`IAppDbContextFactory`**: crea `AppDbContext` short-lived per operazione (pattern
  "unit of work per operazione"), adatto al ciclo di vita di MAUI (niente "scoped" come
  in ASP.NET).
- **Sicurezza**: database SQLite cifrato con SQLCipher (AES-256), chiave gestita da
  `ISecurityService` tramite `SecureStorage` nativo (Keychain/Keystore).
- **Ricerca full-text**: tabella virtuale FTS5 con tokenizer trigram (`Expenses_Fts`),
  sincronizzata da trigger SQL, usata da `SearchService` per il filtro testuale libero.
- **DI**: ogni layer espone un proprio `ServiceCollectionExtensions.AddExpenseApp*()`,
  composti in sequenza dentro `MauiProgram.CreateMauiApp()` (unico composition root).
