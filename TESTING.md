# Testing & Quality — ExpenseApp

Questo documento riassume lo stato della suite di test, come eseguirla, e i problemi
noti identificati durante la revisione della codebase, con le relative raccomandazioni.
Non sostituisce i commenti XML nel codice (molto dettagliati e già la fonte primaria di
verità architetturale): li riassume e li collega tra loro da un punto di vista di
qualità/rischio.

> **Aggiornamento.** I tre problemi concreti individuati in una prima revisione (il bug
> di perdita dati in `SecurityService`, §2.3, e le due osservazioni bonus in §3) sono
> stati **corretti e coperti da nuovi test**. Le due raccomandazioni architetturali
> più ampie (deep pagination §2.1 e full-text search §2.2) restano **volutamente
> posticipate**, come già spiegato nelle rispettive sezioni: richiederebbero un cambio
> di firma pubblica delle API e non sono giustificate dai benchmark misurati oggi.

## 1. Struttura della suite di test

| Progetto | Target | Cosa copre |
|---|---|---|
| `ExpenseApp.Domain.Tests` | `net8.0` | Invarianti di dominio (`Expense`, `Category`, `MonthlySummary`): validazioni, factory method, incapsulamento. Nessun I/O, nessuna dipendenza MAUI: la suite più veloce e più stabile. |
| `ExpenseApp.Application.Tests` | `net8.0-windows10.0.19041.0` (richiede workload .NET MAUI per Windows) | Test funzionali dei 4 Service (`ExpenseService`, `CategoryService`, `AnalyticsService`, `SearchService`) contro un vero motore SQLite; test di **performance** (`Performance/QueryPerformanceTests.cs`) e **scalabilità** (`Scalability/ScalabilityTests.cs`) su dataset di 1.000–30.000 spese; test di **sicurezza/cifratura** (`Security/SqlCipherEncryptionTests.cs`, `Security/SecurityServiceCryptoTests.cs`). |
| `ExpenseApp.UI.Tests` | `net8.0-windows10.0.19041.0` | Test funzionali dei 3 ViewModel (`MainViewModel`, `AddExpenseViewModel`, `AnalyticsViewModel`) in host headless (nessuna Shell MAUI reale in esecuzione). |

Framework: xUnit + FluentAssertions + coverlet.collector. Ogni test che tocca il
database crea un file SQLite temporaneo isolato (`SqliteTestDatabase`, una copia per
progetto per non introdurre dipendenze "test → test") ed esegue un cleanup best-effort
in `DisposeAsync`.

### Come eseguire i test

```powershell
# Dalla cartella ExpenseApp/ (dove si trova ExpenseApp.sln)
dotnet test ExpenseApp.sln
```

Requisiti:
- .NET 8 SDK.
- Workload **.NET MAUI** installato (`dotnet workload install maui`), necessario perché
  `ExpenseApp.Application.Tests` e `ExpenseApp.UI.Tests` referenziano progetti che
  targettizzano piattaforme MAUI (vedi commento nel `.csproj` di
  `ExpenseApp.Application.Tests` per la motivazione di questa scelta).
- Per isolare una sola suite: `dotnet test ExpenseApp.Domain.Tests`, ecc.
- I test di performance/scalabilità stampano i tempi misurati su `ITestOutputHelper`:
  eseguire con `dotnet test --logger "console;verbosity=detailed"` per vederli.

### Cosa manca deliberatamente

Nessun test end-to-end reale su dispositivo/emulatore (Appium, Maui.TestUtils o
equivalente). I comandi dei ViewModel che invocano `Shell.Current.GoToAsync` sul ramo
di successo (`NavigateToAddExpenseCommand`, `NavigateToAnalyticsCommand`,
`EditExpenseCommand`, e il ramo di successo di `SaveCommand`) non sono — e
strutturalmente non possono essere — coperti da un test headless, perché
`Shell.Current` è `null` fuori da un'app MAUI realmente in esecuzione. Sono
documentati esplicitamente come esclusi nei commenti di classe di
`MainViewModelTests` e `AddExpenseViewModelTests`, invece di essere ignorati
silenziosamente. `CancelCommand` fa eccezione dalla versione correttiva descritta in
§3: dopo il fix intercetta l'eccezione di navigazione, quindi è testabile ed è ora
coperto da `CancelCommand_ExecutesWithoutThrowing_EvenWithoutAnActiveShell`.

---

## 2. Problemi identificati e raccomandazioni

### 2.1 Deep pagination (paginazione con `Skip`/`Take` su offset elevati)

**Problema.** SQLite implementa `OFFSET` scandendo e scartando fisicamente le righe
precedenti: il costo di `Skip(n).Take(pageSize)` cresce quindi in modo proporzionale a
`n`, non è O(1) come lo sarebbe un cursore basato su keyset. Il test
`QueryPerformanceTests.GetExpensesPagedAsync_DeepPage_IdentifiesOffsetScalabilityCost`
misura e documenta esplicitamente questo costo su una pagina "profonda" (riga
~15.000 di 30.000), con una soglia volutamente più permissiva della prima pagina proprio
per non nascondere la differenza.

**Impatto pratico oggi.** Limitato: il pattern di consumo reale nell'app
(`MainViewModel`, scroll infinito) avanza sempre sequenzialmente di una pagina alla
volta, non "salta" a una pagina arbitraria. Il costo per-pagina resta quindi contenuto
anche su 30.000+ righe.

**Quando diventa un problema reale.** Se in futuro venisse aggiunta una funzionalità
tipo "vai a una data specifica" o un indice/scrollbar con salto diretto a una posizione
qualsiasi dello storico, il costo di un singolo salto profondo potrebbe superare
sensibilmente il budget di 50ms.

**Raccomandazione.** Sostituire (o affiancare, per i soli casi che ne beneficiano) la
paginazione `Skip`/`Take` con una **keyset pagination** (cursor-based): invece di
"pagina numero N", il client passa l'ultima `Date` (+ eventualmente `Id` come
tie-breaker) già caricata, e la query diventa
`WHERE Date < @ultimaDataCaricata ORDER BY Date DESC LIMIT pageSize`, pienamente
servita da `IX_Expenses_Date` con costo O(log n) indipendente dalla profondità. Questo
richiederebbe un cambio di firma in `IExpenseService`/`ISearchService` (da
`pageNumber` a un cursore opaco), quindi va pianificato come modifica intenzionale
dell'API, non come fix nascosto.

---

### 2.2 Ricerca full-text (`LIKE '%...%'`)

**Problema.** Il filtro testuale libero in `SearchService` (`SearchExpensesQuery.Text`)
usa `EF.Functions.Like(e.Title, "%...%")` su `Title`/`Description`. Un pattern con
wildcard iniziale (`%testo%`) non può sfruttare un indice B-Tree standard: SQLite deve
degradare a una scansione completa della tabella `Expenses`. Il test
`QueryPerformanceTests.SearchAsync_TextFilter_IdentifiesFullTableScanCost` misura questo
costo con una soglia intenzionalmente più larga di quella dei filtri indicizzati
(`Date`/`CategoryId`), proprio per evidenziare — non nascondere — il divario.

**Impatto pratico oggi.** Su 30.000 righe resta comunque rapido con SQLite (tabella
comunque piccola per gli standard di un motore B-Tree), quindi non è un problema
bloccante nello scope attuale (10 anni di storico personale).

**Raccomandazione.** Se la ricerca testuale diventasse un caso d'uso ad alta frequenza,
o il volume di dati crescesse oltre i benchmark attuali, introdurre una tabella virtuale
**SQLite FTS5**, sincronizzata con `Expenses` tramite trigger `AFTER INSERT/UPDATE/DELETE`
(o un `SaveChanges` interceptor EF Core), mantenendo invariata la firma pubblica di
`ISearchService.SearchAsync` — la migrazione resterebbe quindi interna a
`SearchService`/`AppDbContext`, senza impatto sui ViewModel. Consigliamo di
**posticipare** questo intervento finché i benchmark reali (non ipotetici) non mostrino
la necessità, per non introdurre complessità (sincronizzazione trigger↔tabella) senza
un beneficio misurato.

---

### 2.3 ✅ CORRETTO (era 🔴 BUG REALE) — `SecurityService`: fallback silenzioso su fallimento di lettura da `SecureStorage`, con rischio di perdita dati

**Dove (prima del fix).** `ExpenseApp.Infrastructure/Security/SecurityService.cs`, metodo
privato `TryGetPassphraseAsync`:

```csharp
private static async Task<string?> TryGetPassphraseAsync()
{
    try
    {
        return await SecureStorage.Default.GetAsync(PassphraseStorageKey).ConfigureAwait(false);
    }
    catch (Exception)
    {
        // ... trattiamo il caso come "chiave assente" e ne generiamo una nuova ...
        return null;
    }
}
```

**Il problema.** `TryGetPassphraseAsync` catturava **qualsiasi** eccezione sollevata da
`SecureStorage.Default.GetAsync` — inclusi guasti *transitori* (un momentaneo problema
del Keystore Android, un lock, un errore post-aggiornamento OS) — e la traduceva
indiscriminatamente in "nessuna chiave esiste ancora". `GetOrCreateDatabasePassphraseAsync`
a quel punto generava una **nuova** passphrase casuale e la **salvava sovrascrivendo**
quella (eventualmente) preesistente in `SecureStorage`, senza mai verificare se sul
disco esisteva già un file di database fisico cifrato con la passphrase precedente.

**Perché era un rischio concreto, non solo teorico.** Esistono scenari realistici in cui
il file del DB esiste ma la lettura di `SecureStorage` fallisce o restituisce dati non
corrispondenti:
- Su Android, l'invalidazione del Keystore dopo un cambio di PIN/biometria del
  dispositivo può causare eccezioni in lettura sulle voci esistenti.
- Backup/ripristino del dispositivo (Android Auto Backup, iCloud/iTunes backup):
  Keychain (iOS) e alcune configurazioni di Keystore/EncryptedSharedPreferences
  (Android) sono **tipicamente esclusi** dai backup applicativi per policy di sicurezza
  della piattaforma, mentre i file applicativi "normali" (incluso il DB SQLite in
  `FileSystem.AppDataDirectory`) possono invece essere inclusi. Era esattamente lo
  scenario peggiore: **il DB cifrato sopravvive al ripristino, la chiave no**.
- Bug/regressioni in implementazioni OEM non standard di `EncryptedSharedPreferences`
  su alcuni dispositivi Android di fascia bassa.

**Impatto (prima del fix).** In tutti questi casi, il codice generava silenziosamente
una chiave nuova e la scriveva sopra quella vecchia. Da quel momento in poi, tutte le
aperture future del database avrebbero usato la chiave sbagliata: SQLCipher non sarebbe
riuscito a decifrare le pagine esistenti (lo stesso comportamento verificato "in
positivo" da `SqlCipherEncryptionTests.Database_OpenedWithWrongPassphrase_FailsToRead`)
e l'intero storico spese dell'utente sarebbe diventato permanentemente inaccessibile —
senza alcun avviso, perché l'eccezione originale veniva inghiottita silenziosamente due
livelli più in alto.

**Fix applicato.**
1. Introdotto `DatabasePathProvider` (`ExpenseApp.Infrastructure/Data/DatabasePathProvider.cs`),
   punto unico di verità per il percorso del file `.db3`, condiviso tra
   `SqliteConnectionFactory` e `SecurityService` (prima duplicavano la stessa costante).
2. `SecurityService.TryGetPassphraseAsync` ora, quando `SecureStorage` lancia
   un'eccezione, controlla `File.Exists(DatabasePathProvider.GetDatabaseFilePath())`:
   - se il file **esiste già**, propaga una nuova eccezione dedicata e intercettabile,
     `SecureStorageUnavailableException` (`ExpenseApp.Infrastructure/Security/SecureStorageUnavailableException.cs`),
     **senza generare né sovrascrivere alcuna chiave**;
   - se il file **non esiste**, il fallimento viene trattato come primo avvio genuino
     (comportamento invariato rispetto a prima, l'unico caso in cui era già sicuro).
3. `MauiProgram.InitializeDatabase` intercetta esplicitamente `SecureStorageUnavailableException`
   e interrompe l'avvio con un `InvalidOperationException` diagnosticabile, invece di
   proseguire silenziosamente. Una UI di errore dedicata (con opzione di nuovo
   tentativo o un reset esplicito confermato dall'utente) resta un passo successivo
   consigliato, volutamente fuori dallo scope di questo bootstrap.
4. `RegenerateDatabasePassphraseAsync` resta **intenzionalmente** immutato: è l'unico
   metodo in cui la sovrascrittura è sempre esplicitamente richiesta dal chiamante
   (es. rotazione chiave con `PRAGMA rekey` a corredo), quindi non è soggetto alla
   stessa protezione.
5. Per rendere il fix testabile senza dipendere da `Microsoft.Maui.Storage` (non
   disponibile in un host XUnit headless), `SecurityService` ora dipende da una nuova
   astrazione `ISecureStorageAdapter` (iniettata via DI, con `MauiSecureStorageAdapter`
   come implementazione reale) e da un costruttore interno che accetta un controllo
   `Func<bool> databaseFileAlreadyExists` iniettabile (abilitato per
   `ExpenseApp.Application.Tests` tramite `InternalsVisibleTo` nel `.csproj` di
   Infrastructure).
6. Nuovo test `SecurityServicePassphraseRecoveryTests`
   (`ExpenseApp.Application.Tests/Security/`), con 4 casi: fallimento di storage + DB
   esistente → eccezione, nessuna scrittura; fallimento di storage + nessun DB → primo
   avvio, chiave generata; chiave già presente → restituita senza rigenerare;
   `RegenerateDatabasePassphraseAsync` continua a sovrascrivere esplicitamente quando
   richiesto.

Questo era il punto da correggere assolutamente prima del rilascio in produzione (un
percorso di perdita dati silenziosa, non solo un errore gestito male): è stato risolto
in questa passata.

---

## 3. Altre osservazioni (bonus, emerse durante la stesura dei test) — ✅ CORRETTE

Questi due punti minori erano emersi analizzando `ExpenseApp.UI.Tests`, fuori dai 3
punti inizialmente richiesti; sono stati corretti in un secondo passaggio insieme al
bug di `SecurityService`:

- **`AddExpenseViewModel` — categorie non caricate in modalità "Nuova spesa".**
  `MainViewModel.NavigateToAddExpenseAsync` navigava con
  `Shell.Current.GoToAsync(nameof(Views.AddExpensePage))`, **senza** alcun parametro
  `Id`. Il `QueryProperty` che valorizza `ExpenseId` non veniva quindi mai toccato dallo
  Shell in questo percorso, `OnExpenseIdChanged` non scattava, e di conseguenza
  `LoadCategoriesAsync` non veniva mai invocato per una spesa nuova: il Picker categorie
  rischiava di apparire vuoto alla prima apertura del form in creazione.
  **Fix applicato:** `NavigateToAddExpenseAsync` naviga ora esplicitamente con
  `Id={Guid.Empty}` come query parameter. Questo fa scattare `OnExpenseIdChanged` (il
  valore passa da `null` a `Guid.Empty`, quindi cambia), caricando le categorie, mentre
  `AddExpenseViewModel.IsEditMode` continua a trattare `Guid.Empty` esplicitamente come
  "non è una modifica" (era già così nella sua definizione originale), quindi non si
  attiva per errore la modalità modifica. I test in `AddExpenseViewModelTests`
  continuano a invocare `InitializeAsync` via reflection dove serve verificare il solo
  caricamento categorie in isolamento, indipendentemente dal meccanismo di navigazione.

- **`AddExpenseViewModel.CancelCommand` non intercettava l'eccezione di navigazione.**
  A differenza del ramo di successo di `SaveCommand` (che avvolge
  `Shell.Current.GoToAsync("..")` in un `try/catch` generico), `CancelCommand` chiamava
  `Shell.Current.GoToAsync("..")` senza alcuna protezione, propagando in un host senza
  Shell attiva un'eccezione non gestita.
  **Fix applicato:** aggiunto un `try/catch` attorno alla chiamata, per coerenza con
  `SaveCommand`. Coperto ora dal test
  `CancelCommand_ExecutesWithoutThrowing_EvenWithoutAnActiveShell` in
  `AddExpenseViewModelTests`.

---

## 3.1 Bug aggiuntivi emersi alla prima esecuzione reale della suite (post ambiente)

Durante la prima esecuzione completa (dopo aver risolto i problemi di ambiente/toolchain
documentati in `GUIDA.md` §9 — SDK multipli, workload MAUI, package reference impliciti),
sono emersi 9 fallimenti reali, mai osservati prima perché la suite non era mai arrivata
ad eseguirsi contro un vero motore SQLite. Tutti corretti:

- **✅ CORRETTO — `ORDER BY`/`SUM` su colonne `decimal` non supportati dal provider EF Core
  Sqlite.** SQLite non ha un tipo nativo per `decimal`: il provider EF Core Sqlite, con la
  mappatura di default (`HasColumnType("decimal(18,2)")`), non riesce a tradurre in SQL né
  `ORDER BY` né `SUM` su queste colonne (`NotSupportedException`), perché la rappresentazione
  a precisione arbitraria usata internamente non è ordinabile/sommabile nativamente dal
  motore. Colpiva: l'ordinamento per importo in `SearchService` e tutte le aggregazioni in
  `AnalyticsService` (`GetTotalForMonthAsync`, `GetTotalForYearAsync`,
  `GetCategoryBreakdownForMonthAsync`). **Fix**: `Expense.Amount` e
  `MonthlySummary.TotalAmount` sono ora mappate con `.HasConversion<double>()` in
  `AppDbContext` (colonna fisica `REAL`, nativamente ordinabile/sommabile da SQLite). Il
  Domain Layer continua a esporre `decimal` invariato: la conversione avviene solo al
  confine con la persistenza. Trade-off accettato: precisione IEEE-754 a doppia precisione
  (~15-17 cifre significative), ampiamente sufficiente per importi di spesa personale.
  *Nota per chi ha già un file `expenseapp.db3` locale creato prima di questo fix*: va
  eliminato (lo schema non usa migrazioni versionate ma `EnsureCreated`), altrimenti le
  vecchie colonne `TEXT` non sono compatibili con la nuova mappatura `REAL`.

- **✅ CORRETTO (bug nel test, non nel prodotto) —
  `AnalyticsServiceTests.GetMonthlySummariesForYearAsync_ReturnsOnlyRequestedYear`
  si aspettava 2 righe, il prodotto ne restituisce correttamente 3.** Il metodo
  restituisce una riga per ogni combinazione (Mese, Categoria) — esattamente la
  granularità richiesta da `AnalyticsViewModel` per costruire una serie separata per
  categoria nel grafico. Corretta l'aspettativa del test (2 → 3), nessuna modifica al
  codice applicativo.

- **✅ CORRETTO (bug nel test, non nel prodotto) —
  `AnalyticsServiceTests.GetCategoryTrendAsync_FiltersByCategoryAndYearRange` usava
  `BeInAscendingOrder(s => s.Year * 100 + s.Month)`.** La overload di FluentAssertions che
  accetta un'espressione richiede un semplice member access, non un'espressione calcolata
  (lancia `ArgumentException` in fase di validazione del percorso membro). Corretto
  proiettando prima la chiave calcolata in una sequenza di `int`
  (`trend.Select(s => s.Year * 100 + s.Month).Should().BeInAscendingOrder()`), poi
  verificandola con l'overload parameterless.

---

## 4. Riepilogo copertura per progetto

| Area | Test | Note |
|---|---|---|
| Dominio (`Expense`, `Category`, `MonthlySummary`) | `ExpenseApp.Domain.Tests` | Validazioni, factory, incapsulamento |
| Transazionalità Expenses↔MonthlySummaries | `ExpenseServiceTests` | Add/Update/Delete, cambio bucket, cambio categoria/mese |
| Categorie (CRUD + vincoli) | `CategoryServiceTests` | Unicità nome, blocco cancellazione con spese collegate |
| Grafici (solo `MonthlySummaries`) | `AnalyticsServiceTests` | Include un test di conformità architetturale che intercetta l'SQL eseguito per garantire che nessuna query tocchi `Expenses` |
| Ricerca multi-filtro | `SearchServiceTests` | Testo, data, categoria, importo, ordinamento, combinazioni |
| Cifratura SQLCipher (AES-256) | `SqlCipherEncryptionTests` | Verifica end-to-end sul file fisico, non solo "configurazione nel codice" |
| Generazione chiave (entropia/unicità) | `SecurityServiceCryptoTests` | Via reflection sul generatore, non testabile via `SecureStorage` reale fuori da un'app MAUI |
| Fix perdita dati su fallimento SecureStorage | `SecurityServicePassphraseRecoveryTests` | Verifica il comportamento corretto in §2.3: nessuna sovrascrittura silenziosa quando il DB esiste già |
| Performance query (soglie CI-safe) | `QueryPerformanceTests` | Prima pagina, pagina profonda, ricerca testuale, filtri indicizzati, grafici |
| Scalabilità (1k/10k/30k righe) | `ScalabilityTests` | Dimostra tempo di risposta ~costante per `AnalyticsService`, RAM limitata a `PageSize` per le liste |
| ViewModel — lista principale | `MainViewModelTests` | Paginazione, scroll infinito, delete, refresh, gestione errori |
| ViewModel — form spesa | `AddExpenseViewModelTests` | Creazione, modifica, validazioni di dominio, prefill dati esistenti |
| ViewModel — grafici | `AnalyticsViewModelTests` | Serie per categoria, ripartizione mensile, navigazione anno/mese |
