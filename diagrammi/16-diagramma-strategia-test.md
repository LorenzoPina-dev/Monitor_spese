# Diagramma della Strategia di Test — ExpenseApp

Struttura dei 4 progetti di test (uno "a specchio" per ogni layer testabile), con enfasi
sulle categorie di test presenti in `ExpenseApp.Application.Tests` (unit, performance,
scalabilità, sicurezza) — segno di un progetto con requisiti non funzionali espliciti
(10+ anni di storico, 30.000+ spese, rendering grafici < 5ms, cifratura AES-256).

```mermaid
flowchart TB
    subgraph DomainTests["🧪 ExpenseApp.Domain.Tests"]
        DT1["ExpenseTests\n(validazioni, factory, ApplyChanges)"]
        DT2["CategoryTests\n(validazioni nome/colore/icona)"]
        DT3["MonthlySummaryTests\n(ApplyExpenseAdded/Removed/AmountDelta,\ninvariante TotalAmount >= 0)"]
    end

    subgraph AppTests["🧪 ExpenseApp.Application.Tests"]
        direction TB

        subgraph UnitSvc["Services (unit test contro SQLite reale in-memory/temp file)"]
            AT1["ExpenseServiceTests\n(CRUD + transazioni atomiche\nExpenses+MonthlySummaries)"]
            AT2["CategoryServiceTests\n(unicità nome, delete-guard)"]
            AT3["BudgetServiceTests\n(upsert, LEFT JOIN SpentAmount)"]
            AT4["AnalyticsServiceTests\n(query su MonthlySummaries,\neccezione Heatmap su Expenses)"]
            AT5["SearchServiceTests\n(filtri dinamici, FTS5 trigram)"]
            AT6["DataPortabilityServiceTests\n(export/import JSON+CSV,\nsostituzione completa)"]
        end

        subgraph Perf["Performance"]
            PT1["QueryPerformanceTests"]
            PT2["DashboardStressTests"]
            PT3["SearchFilterStressTests"]
            PT4["MediumDatasetFixture"]
            PT5["LargeDatasetFixture\n(dataset ~30.000+ righe simulate)"]
        end

        subgraph Scale["Scalability"]
            SC1["ScalabilityTests\n(comportamento al crescere\ndello storico)"]
        end

        subgraph Sec["Security"]
            SEC1["SecurityServiceCryptoTests\n(generazione passphrase CSPRNG)"]
            SEC2["SecurityServicePassphraseRecoveryTests\n(scenario TESTING.md §2.3:\nSecureStorage illeggibile + DB esistente)"]
            SEC3["SqlCipherEncryptionTests\n(verifica cifratura AES-256 reale\nsul file .db3)"]
        end

        subgraph Support["TestSupport"]
            TS1["SqliteTestDatabase\n(implementa IAppDbContextFactory\ncon file temporaneo isolato)"]
            TS2["TestDataGenerator\n(seed dati realistici per i test)"]
        end
    end

    subgraph UITests["🧪 ExpenseApp.UI.Tests"]
        UT1["MainViewModelTests"]
        UT2["AddExpenseViewModelTests"]
        UT3["AnalyticsViewModelTests"]
        UT4["TestSupport\n(mock/stub dei Service applicativi)"]
    end

    DomainTests -.->|nessuna dipendenza esterna,\ntest puri in isolamento| DomainTests

    UnitSvc --> Support
    Perf --> Support
    Scale --> Support
    Sec -.->|usa file reali temporanei,\nnon SqliteTestDatabase in-memory| Sec

    UITests -->|mock IExpenseService,\nICategoryService, ecc.| UnitSvc

    style DomainTests fill:#dff5e1,stroke:#2e7d32
    style AppTests fill:#fff8e1,stroke:#f9a825
    style UITests fill:#fce4ec,stroke:#ad1457
    style Sec fill:#ffebee,stroke:#c62828
    style Perf fill:#e8eaf6,stroke:#3949ab
    style Scale fill:#e0f7fa,stroke:#00838f
```

## Pattern chiave nella strategia di test

- **`SqliteTestDatabase`** implementa `IAppDbContextFactory` appoggiandosi a un file
  SQLite temporaneo isolato (uno per test), invece del percorso reale gestito da
  `SqliteConnectionFactory` (che dipende da `Microsoft.Maui.Storage`, non disponibile in
  un host di unit test headless). Questo è **esattamente il motivo architetturale** per
  cui tutti i Service dipendono dall'astrazione `IAppDbContextFactory` e non da
  `SqliteConnectionFactory` direttamente: permette di testare tutta la logica applicativa
  (incluse le transazioni atomiche Expenses↔MonthlySummaries) contro un vero motore
  SQLite, senza toccare MAUI.
- **Test di sicurezza dedicati** (`SqlCipherEncryptionTests`): verificano che il file
  `.db3` sia realmente cifrato (non solo che l'app "funzioni"), e che lo scenario di
  `SecureStorage` illeggibile con DB preesistente sollevi
  `SecureStorageUnavailableException` invece di generare silenziosamente una nuova
  chiave (bug reale documentato in `TESTING.md §2.3`, corretto con fix specifico in
  `SecurityService`).
- **Test di performance/scalabilità separati dai test funzionali**: `LargeDatasetFixture`
  simula lo scenario limite dichiarato dal progetto (10+ anni di storico, 30.000+ spese),
  verificando che la pre-aggregazione `MonthlySummary` mantenga i tempi di query
  costanti indipendentemente dal volume di `Expenses`.
