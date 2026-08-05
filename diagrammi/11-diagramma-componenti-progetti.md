# Diagramma dei Componenti — Progetti della Solution (.sln)

Mappa dei progetti fisici (`.csproj`) nella solution `ExpenseApp.sln` e delle relative
dipendenze di progetto (`ProjectReference`), coerenti con la Clean Architecture: le
dipendenze puntano sempre verso il basso.

```mermaid
flowchart TB
    subgraph SOL["ExpenseApp.sln"]
        direction TB

        UI["📱 ExpenseApp.UI\n(.NET MAUI — Android/iOS/Windows/MacCatalyst)\nCommunityToolkit.Mvvm, LiveChartsCore.SkiaSharpView.Maui"]
        UITests["🧪 ExpenseApp.UI.Tests"]

        APP["⚙️ ExpenseApp.Application\n(class library, netX)\nMicrosoft.EntityFrameworkCore (solo per query IQueryable)"]
        APPTests["🧪 ExpenseApp.Application.Tests"]

        INFRA["🗄️ ExpenseApp.Infrastructure\n(class library)\nMicrosoft.EntityFrameworkCore.Sqlite,\nSQLitePCLRaw.bundle_e_sqlite3mc,\nMicrosoft.Maui.Storage (SecureStorage)"]

        DOMAIN["💎 ExpenseApp.Domain\n(class library, ZERO dipendenze esterne)"]
        DOMAINTests["🧪 ExpenseApp.Domain.Tests"]

        BuildProps["Directory.Build.props\n(impostazioni condivise MSBuild)"]
    end

    UI --> APP
    UI --> INFRA
    UI --> DOMAIN

    APP --> INFRA
    APP --> DOMAIN

    INFRA --> DOMAIN

    UITests --> UI
    UITests --> APP
    APPTests --> APP
    APPTests --> INFRA
    APPTests --> DOMAIN
    DOMAINTests --> DOMAIN

    BuildProps -.-> UI
    BuildProps -.-> APP
    BuildProps -.-> INFRA
    BuildProps -.-> DOMAIN

    style DOMAIN fill:#dff5e1,stroke:#2e7d32
    style INFRA fill:#e3f2fd,stroke:#1565c0
    style APP fill:#fff8e1,stroke:#f9a825
    style UI fill:#fce4ec,stroke:#ad1457
    style DOMAINTests fill:#f5f5f5,stroke:#757575
    style APPTests fill:#f5f5f5,stroke:#757575
    style UITests fill:#f5f5f5,stroke:#757575
```

## Osservazioni

- **`ExpenseApp.Domain`** non ha alcun `ProjectReference` in uscita: è il nucleo puro,
  testabile in isolamento (`ExpenseApp.Domain.Tests`), senza dipendenze da EF Core o MAUI.
- **`ExpenseApp.Application`** referenzia sia `Domain` (entità, eccezioni) sia
  `Infrastructure` (per `IAppDbContextFactory`/`AppDbContext`, usati direttamente dai
  Service per costruire query LINQ/`IQueryable`) — una scelta pragmatica che si discosta
  leggermente dalla Clean Architecture "da manuale" (dove Application dipenderebbe solo da
  interfacce astratte definite al suo interno, con Infrastructure che le implementa), ma
  che riflette il codice realmente presente nel repository.
- **`ExpenseApp.UI`** è l'unico progetto eseguibile (MAUI, multi-piattaforma) e l'unico
  composition root (`MauiProgram.cs`): referenzia tutti e 3 i layer sottostanti solo per
  poterli assemblare via DI, ma nel codice usa quasi esclusivamente le interfacce di
  `Application` (`I*Service`).
- **Progetti di test** (`*.Tests`): uno per layer testabile in isolamento, seguendo la
  stessa struttura a specchio della solution principale.
