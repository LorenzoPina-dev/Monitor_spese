# Diagramma di Sequenza — Creazione di una nuova spesa (AddExpenseAsync)

Mostra la transazione atomica che aggiorna sia `Expenses` sia `MonthlySummaries`, garanzia
architetturale chiave: i grafici (che leggono solo `MonthlySummaries`) non vedono mai uno
stato incoerente.

```mermaid
sequenceDiagram
    actor Utente
    participant Page as AddExpensePage
    participant VM as AddExpenseViewModel
    participant Svc as ExpenseService
    participant Ctx as AppDbContext
    participant Tx as DB Transaction (SQLite)
    participant Cat as Categories table
    participant Exp as Expenses table
    participant Sum as MonthlySummaries table

    Utente->>Page: compila form + tap "Salva"
    Page->>VM: SaveCommand()
    VM->>VM: costruisce CreateExpenseRequest
    VM->>Svc: AddExpenseAsync(request, ct)

    Svc->>Ctx: dbContextFactory.CreateDbContext()
    Svc->>Ctx: EnsurePragmasAsync(ct)
    Note over Ctx: PRAGMA foreign_keys=ON,\njournal_mode=WAL\n(PRIMA della transazione)
    Svc->>Tx: BeginTransactionAsync(ct)

    Svc->>Cat: FirstOrDefaultAsync(CategoryId)
    alt categoria non trovata
        Svc-->>VM: Result.Failure("categoria non esiste più")
    else categoria trovata
        Svc->>Svc: Expense.Create(amount, title, description, date, categoryId)
        alt violazione invariante dominio
            Svc-->>VM: Result.Failure(DomainException.Message)
        else validazione OK
            Svc->>Exp: context.Expenses.Add(expense)
            Svc->>Sum: GetOrCreateSummaryAsync(year, month, categoryId)
            alt bucket non esiste
                Svc->>Sum: MonthlySummary.CreateEmpty(...)
                Svc->>Sum: context.MonthlySummaries.Add(summary)
            end
            Svc->>Sum: summary.ApplyExpenseAdded(amount)
            Svc->>Ctx: SaveChangesAsync(ct)
            Ctx-->>Exp: INSERT INTO Expenses
            Ctx-->>Sum: INSERT/UPDATE MonthlySummaries
            Svc->>Tx: CommitAsync(ct)
            Note over Tx: Atomico: se una delle due\nscritture fallisce, ROLLBACK totale
            Svc-->>VM: Result.Success(expense.ToDto(category))
        end
    end

    alt eccezione non gestita durante la transazione
        Svc->>Tx: RollbackAsync(ct)
        Svc-->>VM: rilancia eccezione
    end

    VM->>Page: naviga indietro / mostra esito
    Page-->>Utente: conferma visiva
```
