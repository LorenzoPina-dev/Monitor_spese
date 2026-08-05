# Diagramma Entità-Relazione — Database SQLite/SQLCipher

Schema fisico generato da `AppDbContext.OnModelCreating` (via `EnsureCreated`, nessuna
migrazione EF Core versionata). Database cifrato con SQLCipher (AES-256).

```mermaid
erDiagram
    Categories {
        TEXT Id PK "GUID"
        TEXT Name UK "max 60 char, UNIQUE"
        TEXT ColorHex "max 9 char (#RRGGBBAA)"
        TEXT IconName "max 100 char"
    }

    Expenses {
        TEXT Id PK "GUID"
        REAL Amount "decimal -> double conversion"
        TEXT Title "max 120 char"
        TEXT Description "max 500 char, nullable"
        TEXT Date "IX_Expenses_Date"
        TEXT CategoryId FK "IX_Expenses_CategoryId"
        TEXT CreatedAtUtc
        TEXT UpdatedAtUtc
    }

    MonthlySummaries {
        INTEGER Year PK "composite PK"
        INTEGER Month PK "composite PK"
        TEXT CategoryId PK,FK "composite PK, IX_MonthlySummaries_CategoryId"
        REAL TotalAmount "decimal -> double conversion"
        INTEGER ExpenseCount
    }

    Budgets {
        TEXT Id PK "GUID"
        TEXT CategoryId FK "IX_Budgets_CategoryId_Year_Month (UNIQUE)"
        INTEGER Year
        INTEGER Month
        REAL LimitAmount "decimal -> double conversion"
    }

    Expenses_Fts {
        TEXT Title "FTS5 virtual table, tokenizer=trigram"
        TEXT Description "content='Expenses', content_rowid='rowid'"
    }

    Categories ||--o{ Expenses : "1:N (DeleteBehavior.Restrict)"
    Categories ||--o{ MonthlySummaries : "1:N (DeleteBehavior.Restrict)"
    Categories ||--o{ Budgets : "1:N (DeleteBehavior.Restrict)"
    Expenses ||--|| Expenses_Fts : "sync via trigger AFTER INSERT/UPDATE/DELETE (rowid)"
```

## Indici definiti

| Tabella | Indice | Colonne | Tipo | Scopo |
|---|---|---|---|---|
| Categories | (implicito PK) | `Id` | B-Tree PK | Lookup diretto |
| Categories | (unique) | `Name` | B-Tree UNIQUE | Evita duplicati (frammenterebbero MonthlySummary) |
| Expenses | `IX_Expenses_Date` | `Date` | B-Tree | Filtri/ordinamento per intervallo temporale |
| Expenses | `IX_Expenses_Date_CategoryId` | `Date, CategoryId` | B-Tree composito | Query più frequente: "spese di un periodo per categoria" |
| Expenses | `IX_Expenses_CategoryId` | `CategoryId` | B-Tree | Lookup diretti per categoria (es. delete-check) |
| MonthlySummaries | (PK composita) | `Year, Month, CategoryId` | B-Tree PK | Pattern d'accesso principale dei grafici |
| MonthlySummaries | `IX_MonthlySummaries_CategoryId` | `CategoryId` | B-Tree | Trend pluriennale di una categoria (range Year ampio) |
| Budgets | (unique) | `CategoryId, Year, Month` | B-Tree UNIQUE | Un solo budget per combinazione (upsert-safe) |
| Expenses_Fts | trigram | `Title, Description` | FTS5 virtual (external content) | Ricerca "contiene ovunque" senza LIKE full-scan |

## Vincoli e comportamenti di cascata

- **`DeleteBehavior.Restrict`** su tutte le FK verso `Categories`: impedisce l'eliminazione
  di una categoria finché esistono righe collegate in `Expenses`/`MonthlySummaries`/
  `Budgets`. L'Application Layer (`CategoryService.DeleteAsync`) verifica preventivamente
  l'esistenza di spese collegate, per restituire un errore applicativo leggibile invece di
  lasciare propagare l'eccezione SQLite del vincolo.
- **`Expenses_Fts`** è una tabella "external content" (non duplica il testo): tre trigger
  (`Expenses_Fts_ai`, `Expenses_Fts_ad`, `Expenses_Fts_au`) la mantengono sincronizzata ad
  ogni INSERT/DELETE/UPDATE su `Expenses`.
- **PRAGMA attivi**: `foreign_keys = ON`, `journal_mode = WAL` (letture concorrenti durante
  scritture), `synchronous = NORMAL` (compromesso sicuro con WAL).
