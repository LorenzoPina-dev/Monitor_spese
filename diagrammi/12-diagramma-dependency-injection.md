# Diagramma Dependency Injection — Ciclo di vita dei servizi registrati

Tutta la registrazione avviene in `MauiProgram.CreateMauiApp()`, composta da tre estensioni
in sequenza: `AddExpenseAppInfrastructure()` → `AddExpenseAppApplication()` →
`RegisterPresentation()`.

```mermaid
flowchart TB
    subgraph Infra_DI["AddExpenseAppInfrastructure() — tutti Singleton"]
        S1["ISecureStorageAdapter\n→ MauiSecureStorageAdapter"]
        S2["ISecurityService\n→ SecurityService"]
        S3["ISqliteConnectionFactory\n→ SqliteConnectionFactory"]
        S4["IAppDbContextFactory\n→ AppDbContextFactory"]
        S1 --> S2 --> S3 --> S4
    end

    subgraph App_DI["AddExpenseAppApplication() — tutti Singleton (stateless)"]
        A1["IExpenseService\n→ ExpenseService"]
        A2["IAnalyticsService\n→ AnalyticsService"]
        A3["ISearchService\n→ SearchService"]
        A4["ICategoryService\n→ CategoryService"]
        A5["IBudgetService\n→ BudgetService"]
        A6["IDataPortabilityService\n→ DataPortabilityService"]
    end

    subgraph Pres_DI["RegisterPresentation()"]
        P1["AppShell — Singleton"]
        P2["MainPage — Singleton"]
        P3["MainViewModel — Singleton"]
        P4["AnalyticsPage — Singleton"]
        P5["AnalyticsViewModel — Singleton"]
        P6["AddExpensePage — Transient"]
        P7["AddExpenseViewModel — Transient"]
    end

    S4 -.->|iniettato in ogni Service| A1
    S4 -.-> A2
    S4 -.-> A3
    S4 -.-> A4
    S4 -.-> A5
    S4 -.-> A6

    A1 -.->|IExpenseService, ISearchService, ICategoryService| P3
    A3 -.-> P3
    A4 -.-> P3

    A1 -.->|IExpenseService, ICategoryService| P7

    A2 -.->|IAnalyticsService, IBudgetService,\nICategoryService, IDataPortabilityService| P5
    A5 -.-> P5
    A4 -.-> P5
    A6 -.-> P5

    P3 -.-> P2
    P5 -.-> P4
    P7 -.-> P6

    style Infra_DI fill:#e3f2fd,stroke:#1565c0
    style App_DI fill:#fff8e1,stroke:#f9a825
    style Pres_DI fill:#fce4ec,stroke:#ad1457
```

## Perché queste scelte di lifetime

- **`IAppDbContextFactory` come Singleton**: la factory stessa è stateless una volta
  inizializzata (mantiene solo la connection string cifrata in cache); i `DbContext` che
  produce sono invece sempre istanze nuove e short-lived, create on-demand da chi le usa
  (`await using var context = _dbContextFactory.CreateDbContext();`).
- **Service applicativi come Singleton**: ogni Service è stateless (non mantiene alcun
  `DbContext` tra una chiamata e l'altra), quindi può essere condiviso senza rischi di
  concorrenza/stato residuo.
- **`MainViewModel`/`AnalyticsViewModel` come Singleton**: un solo stato "vivo" per
  l'intera sessione dell'app, coerente con l'essere le uniche due destinazioni raggiungibili
  dalla navigazione principale Shell.
- **`AddExpenseViewModel`/`AddExpensePage` come Transient**: ogni navigazione (sia "Nuova
  spesa" sia "Modifica spesa") crea un'istanza pulita del form, evitando che lo stato di
  una modifica precedente "trapeli" nella successiva.
