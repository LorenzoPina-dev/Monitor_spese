# Diagramma di Sequenza — Import/Export dati (IDataPortabilityService)

Due formati distinti: **JSON** (backup/ripristino completo e fedele, con Id originali) e
**CSV** (solo spese, per uso esterno tipo Excel). L'import è sempre una **sostituzione
completa**, mai un merge: cancella tutti i dati esistenti prima di inserire quelli nuovi,
in un'unica transazione.

```mermaid
sequenceDiagram
    actor Utente
    participant Page as AnalyticsPage
    participant VM as AnalyticsViewModel
    participant Svc as DataPortabilityService
    participant Ctx as AppDbContext
    participant Db as SQLite (Categories/Expenses/Budgets/MonthlySummaries)
    participant FS as File system (JSON/CSV)

    rect rgb(230, 245, 255)
    Note over Utente,FS: EXPORT
    Utente->>Page: tap "Esporta JSON"
    Page->>VM: ExportJsonCommand()
    VM->>Svc: ExportToJsonAsync(ct)
    Svc->>Ctx: CreateDbContext()
    Svc->>Db: SELECT Categories, Expenses, Budgets (AsNoTracking)
    Db-->>Svc: liste ExportedCategoryDto/ExportedExpenseDto/ExportedBudgetDto
    Svc->>Svc: costruisce ExportBundleDto(SchemaVersion, ExportedAtUtc, ...)
    Svc->>Svc: JsonSerializer.Serialize (WriteIndented)
    Svc-->>VM: string jsonContent
    VM->>FS: salva file / condivide
    VM-->>Page: StatusMessage = "Export completato"
    end

    rect rgb(255, 245, 230)
    Note over Utente,FS: IMPORT (SOSTITUZIONE COMPLETA)
    Utente->>Page: seleziona file + tap "Importa JSON"
    Page->>VM: ImportJsonCommand()
    VM->>FS: legge file selezionato
    FS-->>VM: jsonContent
    VM->>Svc: ImportFromJsonAsync(jsonContent, ct)
    Svc->>Ctx: CreateDbContext()
    Svc->>Svc: deserializza ExportBundleDto

    alt JSON malformato o SchemaVersion incompatibile
        Svc-->>VM: Result.Failure<ImportSummaryDto>("errore parsing")
    else contenuto valido
        Svc->>Db: BEGIN TRANSACTION
        Svc->>Db: ClearAllDataAsync()\n(DELETE Categories, Expenses, Budgets, MonthlySummaries)
        Note over Db: Cancellazione TOTALE preventiva:\nse fallisce qualcosa dopo,\nrollback riporta al DB originale
        Svc->>Db: INSERT Categories (da ExportedCategoryDto, Id originali)
        Svc->>Db: INSERT Expenses (da ExportedExpenseDto, Id/timestamp originali)
        Svc->>Db: INSERT Budgets (da ExportedBudgetDto, Id originali)
        Svc->>Svc: RecomputeAllMonthlySummariesAsync()
        Note over Svc: MonthlySummaries NON è nel bundle:\nricalcolata da zero dalle Expenses importate
        Svc->>Db: COMMIT TRANSACTION
        Svc-->>VM: Result.Success(ImportSummaryDto\n{CategoriesCreated, ExpensesCreated, BudgetsCreated, Warnings})
    end

    VM-->>Page: StatusMessage / ErrorMessage
    Page-->>Utente: mostra esito import (conteggi + eventuali warning)
    end

    rect rgb(240, 255, 240)
    Note over Utente,FS: EXPORT/IMPORT CSV (solo Expenses)
    Utente->>VM: ExportCsvCommand() / ImportCsvCommand()
    VM->>Svc: ExportExpensesToCsvAsync(ct) / ImportExpensesFromCsvAsync(csvContent, ct)
    Note over Svc: Import CSV crea automaticamente\nle categorie citate per nome se non esistono.\nStessa logica "sostituzione completa" del JSON.
    end
```
