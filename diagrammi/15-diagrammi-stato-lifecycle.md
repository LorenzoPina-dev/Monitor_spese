# Diagrammi di Stato — Cicli di Vita

## 1. Ciclo di vita di una `Expense`

```mermaid
stateDiagram-v2
    [*] --> Inesistente

    Inesistente --> Creata: Expense.Create(...)\n(validazioni superate)
    Inesistente --> Inesistente: Create(...) fallita\n→ DomainException → Result.Failure

    Creata --> Persistita: ExpenseService.AddExpenseAsync\n(SaveChanges + Commit transazione)
    Creata --> Inesistente: rollback transazione\n(es. categoria non trovata)

    Persistita --> Modificata: UpdateAmount / UpdateTitle /\nUpdateDescription / UpdateDate /\nReassignCategory / ApplyChanges
    Modificata --> Persistita: UpdateExpenseAsync\n(SaveChanges + Commit,\ndelta o migrazione bucket applicati)
    Modificata --> Persistita: rollback\n(validazione fallita → Result.Failure,\nstato DB invariato)

    Persistita --> Eliminata: DeleteExpenseAsync\n(rimuove riga + decrementa MonthlySummary)
    Eliminata --> [*]

    note right of Persistita
        Ad ogni transizione che tocca il DB,
        il MonthlySummary del bucket
        (Year, Month, CategoryId) viene
        aggiornato nella STESSA transazione:
        mai uno stato incoerente osservabile
        dai grafici.
    end note
```

## 2. Ciclo di vita di un bucket `MonthlySummary`

```mermaid
stateDiagram-v2
    [*] --> Inesistente

    Inesistente --> Vuoto: GetOrCreateSummaryAsync\n(MonthlySummary.CreateEmpty)
    Vuoto --> ConSpese: ApplyExpenseAdded(amount)\n(prima spesa del bucket)

    ConSpese --> ConSpese: ApplyExpenseAdded (nuova spesa)\nApplyAmountDelta (modifica in-bucket)\nApplyExpenseRemoved (rimane ExpenseCount > 0)

    ConSpese --> Vuoto: ApplyExpenseRemoved\n(ExpenseCount torna a 0)
    Vuoto --> Eliminato: DeleteExpenseAsync\n(pulizia: bucket a 0 spese\nviene rimosso dal DB)
    Eliminato --> [*]

    ConSpese --> Migrato: spesa spostata a un altro\nmese/categoria (UpdateExpenseAsync)
    Migrato --> ConSpese: bucket origine decrementato,\nbucket destinazione\nincrementato/creato

    note right of ConSpese
        Invariante: TotalAmount >= 0 sempre
        (clamp difensivo in
        ApplyExpenseRemoved contro
        arrotondamenti floating point).
    end note
```

## 3. Avvio applicazione — gestione sicurezza database (SecurityService)

```mermaid
stateDiagram-v2
    [*] --> AvvioApp

    AvvioApp --> RecuperoPassphrase: SecurityService.GetOrCreateDatabasePassphraseAsync()

    RecuperoPassphrase --> PassphraseTrovata: SecureStorage leggibile,\nchiave già presente
    RecuperoPassphrase --> PrimoAvvio: SecureStorage leggibile,\nnessuna chiave presente
    RecuperoPassphrase --> StorageIlleggibile: eccezione da SecureStorage.GetAsync

    PrimoAvvio --> PassphraseGenerata: GenerateSecurePassphrase()\n(CSPRNG, 256 bit) + SetAsync

    StorageIlleggibile --> VerificaFileDB: _databaseFileAlreadyExists()

    VerificaFileDB --> ErroreCritico: file DB ESISTE già\n→ SecureStorageUnavailableException\n(protegge da perdita dati permanente)
    VerificaFileDB --> PrimoAvvio: file DB NON esiste\n→ trattato come primo avvio genuino

    PassphraseTrovata --> DbPronto: apre connessione cifrata
    PassphraseGenerata --> DbPronto: apre connessione cifrata\n(crea nuovo file DB)

    ErroreCritico --> [*]: avvio interrotto,\nInvalidOperationException\npropagata a MauiProgram

    DbPronto --> SchemaVerificato: EnsureCreated +\nEnsureBudgetsTableExists +\nExpensesFtsSchemaInitializer
    SchemaVerificato --> AppOperativa: SeedDefaultCategoriesIfEmpty
    AppOperativa --> [*]
```
