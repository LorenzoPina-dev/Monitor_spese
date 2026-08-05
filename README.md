# ExpenseApp — Monitor Spese

App mobile/desktop multipiattaforma (.NET MAUI) per il monitoraggio delle spese personali,
progettata per reggere **10+ anni di storico e 30.000+ spese** mantenendo liste e grafici
reattivi, con il database locale **cifrato end-to-end (SQLCipher/AES-256)**.

> Questo documento spiega **come è fatta** l'app: architettura, contratti tra i layer, entità di
> dominio, servizi applicativi, funzionalità offerte. Per comandi/procedure di avvio, test, build
> e deploy vedi [`GUIDA.md`](GUIDA.md). Per lo stato dei gap e gli sviluppi futuri vedi
> [`CriticitaENext.md`](CriticitaENext.md).

---

## Indice

1. [In breve](#1-in-breve)
2. [Stack tecnologico](#2-stack-tecnologico)
3. [Architettura: Clean Architecture a 4 layer](#3-architettura-clean-architecture-a-4-layer)
4. [Domain Layer — entità e regole di business](#4-domain-layer--entità-e-regole-di-business)
5. [Infrastructure Layer — persistenza e sicurezza](#5-infrastructure-layer--persistenza-e-sicurezza)
6. [Application Layer — servizi, DTO e contratti](#6-application-layer--servizi-dto-e-contratti)
7. [Presentation Layer (UI) — MVVM, pagine, grafici](#7-presentation-layer-ui--mvvm-pagine-grafici)
8. [Il modello dati e la strategia di pre-aggregazione](#8-il-modello-dati-e-la-strategia-di-pre-aggregazione)
9. [Composition root: come tutto si aggancia (MauiProgram)](#9-composition-root-come-tutto-si-aggancia-mauiprogram)
10. [Funzionalità offerte all'utente, schermata per schermata](#10-funzionalità-offerte-allutente-schermata-per-schermata)
11. [Sicurezza](#11-sicurezza)
12. [Strategia di test](#12-strategia-di-test)
13. [Glossario dei file principali](#13-glossario-dei-file-principali)

---

## 1. In breve

ExpenseApp permette di:
- registrare, modificare ed eliminare spese (importo, titolo, descrizione opzionale, data,
  categoria);
- consultarle in una lista con **scroll infinito** e filtri (testo libero, categoria, anno, mese);
- visualizzarle in **grafici** (andamento annuale per categoria, ripartizione mensile a torta);
- (lato backend, non ancora esposto in UI — vedi `CriticitaENext.md`) impostare **budget mensili
  per categoria**, confrontare la spesa del mese con la **media storica** (radar chart),
  visualizzare una **heatmap** del calendario e un **treemap** proporzionale, **esportare/importare**
  i dati in JSON (backup completo) o CSV (solo spese).

Il requisito di prodotto più caratterizzante è la **scalabilità con lo storico**: l'app deve
restare performante (liste paginate, grafici "istantanei") indipendentemente dal fatto che
l'utente abbia 50 o 30.000 spese registrate. Questo requisito guida gran parte delle scelte
architetturali descritte in questo documento (in particolare §8).

---

## 2. Stack tecnologico

| Livello | Tecnologia |
|---|---|
| Framework UI | **.NET MAUI** (net10.0), multipiattaforma: Android, iOS, MacCatalyst, Windows |
| Pattern UI | **MVVM**, con **CommunityToolkit.Mvvm** (`[ObservableProperty]`, `[RelayCommand]` — sorgenti generativi, niente boilerplate `INotifyPropertyChanged`/`ICommand` scritto a mano) |
| ORM / persistenza | **Entity Framework Core** (`Microsoft.EntityFrameworkCore.Sqlite.Core`) su **SQLite** |
| Cifratura database | **SQLCipher (AES-256)**, tramite il provider **SQLite3 Multiple Ciphers** (`SQLitePCLRaw.bundle_e_sqlite3mc`) |
| Storage sicuro della chiave | `Microsoft.Maui.Storage.SecureStorage` (Keychain su iOS, Keystore/EncryptedSharedPreferences su Android) |
| Grafici | **LiveCharts2** (`LiveChartsCore.SkiaSharpView.Maui`), rendering via SkiaSharp |
| Grafica custom (Treemap) | `GraphicsView`/`IDrawable` nativo MAUI, nessuna libreria esterna |
| Test | **xUnit** + **FluentAssertions** + **coverlet** |
| Linguaggio | C# 14 (`LangVersion=latest`), Nullable Reference Types abilitato ovunque |

---

## 3. Architettura: Clean Architecture a 4 layer

La solution è organizzata secondo i principi della **Clean Architecture**, con dipendenze a senso
unico dal basso verso l'alto:

```
Domain  ←  Infrastructure  ←  Application  ←  UI (Presentation)
```

```
┌─────────────────────────────────────────────────────────────────┐
│                     ExpenseApp.UI (Presentation)                │
│  Views (XAML) + ViewModels (MVVM) + MauiProgram (composition    │
│  root) + Converters                                             │
└───────────────────────────────┬───────────────────────────────┘
                                 │ usa le interfacce di
┌───────────────────────────────▼───────────────────────────────┐
│                    ExpenseApp.Application                       │
│  Services (IExpenseService, IAnalyticsService, ISearchService,  │
│  ICategoryService, IBudgetService, IDataPortabilityService)     │
│  DTO, Mapping, Result/PagedResult                                │
└───────────────────────────────┬───────────────────────────────┘
                                 │ usa AppDbContext via
                                 │ IAppDbContextFactory
┌───────────────────────────────▼───────────────────────────────┐
│                   ExpenseApp.Infrastructure                     │
│  AppDbContext (EF Core), SqliteConnectionFactory,                │
│  SqlCipherInitializer, SecurityService (gestione chiave)         │
└───────────────────────────────┬───────────────────────────────┘
                                 │ mappa direttamente le entità di
┌───────────────────────────────▼───────────────────────────────┐
│                       ExpenseApp.Domain                         │
│  Expense, Category, Budget, MonthlySummary, DomainException      │
│  (nessuna dipendenza esterna: C# puro, net10.0)                  │
└─────────────────────────────────────────────────────────────────┘
```

### Deviazioni consapevoli dal manuale "da libro di testo"

Il progetto documenta esplicitamente (nei commenti XML dei `.csproj`) due scelte pragmatiche che
si discostano da una Clean Architecture "pura":

1. **`AppDbContext` mappa direttamente le entità di `Domain`** (nessun modello di persistenza
   duplicato/DTO di infrastruttura separato). EF Core popola i costruttori/setter privati delle
   entità tramite reflection, preservando comunque l'incapsulamento (niente setter pubblici,
   creazione solo tramite metodi factory — vedi §4).
2. **`ExpenseApp.Application` referenzia direttamente `ExpenseApp.Infrastructure`** (non solo le
   sue astrazioni). Motivazione dichiarata: `IAppDbContextFactory` è pensato esplicitamente per
   essere consumato "on-demand" dai Services applicativi (pattern *unit-of-work per operazione*,
   vedi §5); i Services non conoscono comunque mai dettagli concreti come SQLCipher o
   SecureStorage, solo questa astrazione.

Questi compromessi sono trattati come **debito tecnico dichiarato e motivato**, non come difetti
nascosti: sono commentati nel codice sorgente con il relativo ragionamento.

---

## 4. Domain Layer — entità e regole di business

Progetto: `ExpenseApp.Domain` (nessuna dipendenza da MAUI/EF Core/altri framework — è C# puro,
testabile in isolamento).

Pattern comune a tutte le entità: **costruttore privato + factory method statico** (`Create`,
`Reconstruct`), mai setter pubblici. Ogni istanza è quindi sempre valida fin dalla creazione
(invariante di dominio enforced a livello di tipo). Le violazioni sollevano `DomainException`
(mai eccezioni generiche come `ArgumentException`).

### `Expense` (aggregate root)

Rappresenta una singola spesa.

| Proprietà | Vincolo di dominio |
|---|---|
| `Amount` (`decimal`) | `> 0` e `≤ 1.000.000.000` (guardia contro errori di digitazione) |
| `Title` (`string`) | non vuoto, max 120 caratteri, trimmed |
| `Description` (`string?`) | opzionale, max 500 caratteri; whitespace-only → normalizzato a `null` |
| `Date` (`DateTime`) | normalizzata alla sola componente data (`.Date`), niente componente ora |
| `CategoryId` (`Guid`) | non `Guid.Empty` |
| `CreatedAtUtc` / `UpdatedAtUtc` | gestiti internamente, mai impostabili dal chiamante |

Metodi di modifica: `UpdateAmount`, `UpdateTitle`, `UpdateDescription`, `UpdateDate`,
`ReassignCategory`, e `ApplyChanges` (applica tutte le modifiche di una form "in blocco", per
evitare update multipli di `UpdatedAtUtc`). Ogni metodo valida prima di assegnare: se la
validazione fallisce, l'entità resta nello stato precedente (nessuna modifica parziale).

### `Category`

Rappresenta una categoria di spesa (es. "Alimentari").

| Proprietà | Vincolo |
|---|---|
| `Name` | non vuoto, max 60 caratteri, **unico** (vinto anche a livello di schema DB, indice unique) |
| `ColorHex` | formato `#RRGGBB` o `#AARRGGBB` (regex validata) |
| `IconName` | non vuoto (nome logico, risolto lato UI) |

Metodi: `Rename`, `ChangeColor`, `ChangeIcon`.

### `Budget`

Limite di spesa impostato dall'utente per una categoria in un mese/anno specifico.

| Proprietà | Vincolo |
|---|---|
| `CategoryId` | valido |
| `Year` | 1900–3000 |
| `Month` | 1–12 |
| `LimitAmount` | `> 0` |

`Year`/`Month`/`CategoryId` sono immutabili dopo la creazione (per "spostare" un budget se ne crea
uno nuovo); solo `LimitAmount` è aggiornabile (`UpdateLimit`).

### `MonthlySummary` — la tabella di **pre-aggregazione**

Non è un semplice DTO: è un'entità di dominio con le proprie invarianti, perché rappresenta lo
stato aggregato "totale speso in una categoria, in un mese" che deve restare **sempre coerente**
con la tabella `Expenses`. Chiave naturale composita: `(Year, Month, CategoryId)`.

| Metodo | Quando viene chiamato |
|---|---|
| `CreateEmpty` | primo inserimento in un bucket mese/categoria |
| `ApplyExpenseAdded(amount)` | nuova spesa inserita nel bucket |
| `ApplyExpenseRemoved(amount)` | spesa eliminata/spostata via dal bucket (con clamp difensivo a 0 contro arrotondamenti) |
| `ApplyAmountDelta(delta)` | spesa modificata ma resta nello stesso bucket (evita un remove+add) |
| `Reconstruct` | ricostruzione da persistenza o da un ricalcolo massivo (import dati) |

Questa entità è il cuore della strategia di performance dell'app — vedi §8.

### `DomainException`

Unica eccezione usata per violazioni di regole di business, distinguibile esplicitamente da
eccezioni tecniche/infrastrutturali dai layer superiori.

---

## 5. Infrastructure Layer — persistenza e sicurezza

Progetto: `ExpenseApp.Infrastructure` (multi-target MAUI: usa `Microsoft.Maui.Storage`).

### `AppDbContext` (EF Core)

- Espone `DbSet<Expense>`, `DbSet<Category>`, `DbSet<MonthlySummary>`, `DbSet<Budget>`.
- **Non usa navigation property** tra le entità (es. `Expense` non ha una proprietà `Category`
  di navigazione): conosce solo `CategoryId`. Il vincolo relazionale a livello di schema c'è
  comunque (`HasOne<Category>().WithMany().OnDelete(DeleteBehavior.Restrict)`), ma il dominio
  resta "piatto" e a bassa coerenza.
- Tutte le colonne `decimal` (`Expense.Amount`, `MonthlySummary.TotalAmount`, `Budget.LimitAmount`)
  sono mappate con `.HasConversion<double>()`: il provider EF Core Sqlite non riesce a tradurre in
  SQL `ORDER BY`/`SUM` su `decimal` a precisione arbitraria. Trade-off accettato e documentato:
  un `double` IEEE-754 ha ~15-17 cifre significative, ampiamente sufficienti per importi di spesa
  personale.
- **Indici di performance** su `Expenses`:
  - `IX_Expenses_Date` — singolo, per range temporali;
  - `IX_Expenses_Date_CategoryId` — composito, copre la query più frequente ("spese di un periodo
    filtrate per categoria");
  - `IX_Expenses_CategoryId` — lookup diretti per categoria (es. check pre-eliminazione).
- `MonthlySummaries` ha **chiave primaria composita** `(Year, Month, CategoryId)` (indice B-Tree
  automatico) più un indice di supporto `IX_MonthlySummaries_CategoryId` per query di trend su una
  singola categoria attraverso molti anni.
- `Budgets` ha un indice **unique** su `(CategoryId, Year, Month)`: rete di sicurezza contro
  duplicati, oltre che base per l'upsert applicativo.
- **PRAGMA critici**: `foreign_keys = ON`, `journal_mode = WAL` (letture concorrenti durante una
  scrittura, es. i grafici mentre si salva una spesa), `synchronous = NORMAL`. Applicati da
  `EnsurePragmasAsync`, che **deve** essere invocato prima di aprire una transazione esplicita
  (SQLite rifiuta di cambiare `journal_mode` con una transazione già attiva).

### Cifratura del database (SQLCipher via SQLite3 Multiple Ciphers)

Catena di responsabilità, ciascuna con una singola responsabilità:

```
SecurityService            → genera/recupera la passphrase AES-256 (SecureStorage)
        ↓
SqliteConnectionFactory     → costruisce la connection string cifrata
        ↓
SqlCipherInitializer         → registra il provider nativo SQLite3MC presso SQLitePCLRaw
        ↓
AppDbContextFactory           → crea AppDbContext short-lived, "unit of work per operazione"
```

- `SecurityService.GetOrCreateDatabasePassphraseAsync`: genera 32 byte casuali con un CSPRNG
  (`RandomNumberGenerator`), li salva Base64 in `SecureStorage`. **Protezione contro perdita
  dati**: se `SecureStorage` non è leggibile MA esiste già un file di database su disco, l'app
  **non genera silenziosamente** una nuova chiave (che renderebbe lo storico illeggibile per
  sempre) — solleva `SecureStorageUnavailableException` esplicita.
- `SqliteConnectionFactory`: costruisce la connection string con `Password` (passphrase) e un
  `Data Source` URI con i parametri `cipher=sqlcipher&legacy=4`, necessari perché SQLite3 Multiple
  Ciphers (a differenza del predecessore deprecato `bundle_e_sqlcipher`) non attiva lo schema
  SQLCipher come default.
- `AppDbContextFactory`: pattern **"unit of work per operazione"**. In MAUI non esiste un ciclo di
  vita "scoped" come in ASP.NET; i ViewModel vivono più a lungo di una singola operazione DB.
  Ogni operazione crea un `AppDbContext` short-lived tramite questa factory e lo dispone subito
  dopo l'uso (`await using`).

### `DatabasePathProvider`

Punto unico di verità per il percorso fisico del file `.db3`
(`FileSystem.Current.AppDataDirectory/expenseapp.db3`), condiviso tra `SqliteConnectionFactory` e
`SecurityService` per evitare calcoli divergenti dello stesso percorso.

---

## 6. Application Layer — servizi, DTO e contratti

Progetto: `ExpenseApp.Application`. Contiene tutta la **logica applicativa** (orchestrazione,
transazioni, validazione applicativa) — mai regole di dominio pure (quelle vivono in `Domain`) né
dettagli di persistenza/sicurezza (quelli vivono in `Infrastructure`).

### Principio dei "Result" invece delle eccezioni per il flusso di controllo

`Common/Result.cs` definisce `Result` e `Result<T>`: ogni operazione di scrittura restituisce un
esito esplicito (`IsSuccess`/`Error`) invece di lasciar propagare `DomainException` fino alla UI.
I Services catturano `DomainException` internamente e la traducono in `Result.Failure(...)`,
mantenendo il ViewModel lineare e testabile senza `try/catch` sparsi.

### `PagedResult<T>`

Fondamentale per il requisito "30.000+ spese": ogni lista restituisce **solo una pagina**
(`Items`, `PageNumber`, `PageSize`, `TotalCount`), mai l'intero storico. Calcola
`TotalPages`/`HasNextPage`/`HasPreviousPage`.

### I sei servizi applicativi (contratti)

| Interfaccia | Responsabilità | Note architetturali chiave |
|---|---|---|
| **`IExpenseService`** | CRUD spese | **Unico** punto autorizzato a scrivere su `Expenses`. Ogni Add/Update/Delete aggiorna, **nella stessa transazione DB**, anche il bucket `MonthlySummary` corrispondente (vedi §8) |
| **`IAnalyticsService`** | Dati per i grafici | **Ogni metodo legge esclusivamente `MonthlySummaries`** (mai `SUM`/`GROUP BY` su `Expenses` a runtime), eccetto `GetDailySpendingForMonthAsync` (eccezione motivata: granularità giornaliera non pre-aggregata, ma limitata a un mese e su indice) |
| **`ISearchService`** | Ricerca multi-criterio (testo, date, categoria, importo) | Compone dinamicamente solo le clausole `Where` effettivamente valorizzate; distinto da `IExpenseService` per Single Responsibility (scrittura vs lettura arbitrariamente complessa) |
| **`ICategoryService`** | CRUD categorie | `DeleteAsync` verifica applicativamente l'assenza di spese collegate, per un errore leggibile invece dell'eccezione SQLite del vincolo FK |
| **`IBudgetService`** | Budget mensili per categoria | `SetBudgetAsync` fa **upsert**; `GetBudgetsForMonthAsync` usa un LEFT JOIN verso `MonthlySummaries` (un budget può esistere senza spese ancora registrate) |
| **`IDataPortabilityService`** | Export/import JSON (backup completo) e CSV (solo spese) | JSON: upsert per Id, `SchemaVersion` per retrocompatibilità del formato file. CSV: crea categorie mancanti al volo, spese sempre nuove |

### DTO — contratti verso l'esterno del layer

Tutti i DTO sono **`record` immutabili** (mai modificabili dalla Presentation Layer per errore).

| DTO | Scopo |
|---|---|
| `CategoryDto`, `ExpenseDto`, `MonthlySummaryDto`, `BudgetDto` | proiezioni "arricchite" (con dati di categoria denormalizzati) per binding diretto in UI |
| `CategoryRadarPointDto` | confronto mese corrente vs media storica per categoria (radar chart) |
| `DailySpendingDto` | totale per singolo giorno (heatmap) |
| `CreateExpenseRequest` / `UpdateExpenseRequest` | payload di **input**, volutamente distinti da `ExpenseDto` (che è output arricchito): la UI non può "rispedire indietro" un DTO letto con campi che non dovrebbe poter impostare (es. `Id`) |
| `SearchExpensesQuery` | tutti i criteri di ricerca/ordinamento/paginazione, ogni filtro opzionale (`null` = non applicare) |
| `ExportedCategoryDto`/`ExportedExpenseDto`/`ExportedBudgetDto`/`ExportBundleDto` | **contratto di formato file** stabile per l'export/import JSON, deliberatamente separato dai DTO di lettura (che possono evolvere liberamente) |
| `ImportSummaryDto` | esito di un import: quanti record creati/aggiornati, eventuali warning non bloccanti |

`Mapping/MappingExtensions.cs` centralizza tutte le conversioni entità→DTO, evitando che la logica
di mapping si disperda/duplichi tra i vari Services.

### Il pattern transazionale di `ExpenseService` (il cuore della coerenza dati)

Ogni scrittura (`AddExpenseAsync`, `UpdateExpenseAsync`, `DeleteExpenseAsync`) segue lo stesso
schema:

```
1. context.EnsurePragmasAsync()          ← PRIMA di aprire la transazione (vincolo SQLite)
2. BeginTransactionAsync()
3. Modifica la riga in Expenses
4. Aggiorna (crea/incrementa/decrementa/sposta) il bucket MonthlySummary corrispondente
5. SaveChangesAsync()
6. CommitAsync()  — o RollbackAsync() in caso di eccezione
```

`UpdateExpenseAsync` distingue due casi: se la spesa modificata resta nello **stesso bucket**
(stesso anno/mese/categoria), applica solo il **delta** di importo (`ApplyAmountDelta`); se
**migra tra bucket** (cambio mese o categoria), decrementa il bucket di origine e
incrementa/crea quello di destinazione. Questo garantisce che non possa mai esistere uno stato in
cui una spesa è scritta ma l'aggregato mensile no (o viceversa) — l'invariante che permette ai
grafici di fidarsi ciecamente di `MonthlySummaries` senza mai verificarne la coerenza a runtime.

### `SearchService` — filtri componibili

`BuildFilteredQuery` applica le clausole `Where` in ordine di costo crescente: prima i filtri
indicizzati (`Date`, `CategoryId`, range `Date`+`CategoryId`), poi quelli non indicizzati
(`Amount`, `Text` via `LIKE '%...%'`). Nota di design esplicita nel codice: se la ricerca testuale
diventasse il caso d'uso dominante, l'estensione naturale è una tabella virtuale **SQLite FTS5**,
senza cambiare la firma pubblica di `ISearchService`.

### `DataPortabilityService` — export/import

- **JSON**: serializza l'intero stato applicativo (categorie, spese, budget — **non**
  `MonthlySummaries`, che sono dati derivati). L'import fa upsert per `Id` in una **singola
  transazione tutto-o-niente**, poi **ricalcola da zero tutte le `MonthlySummaries`**
  (`RecomputeAllMonthlySummariesAsync`) invece di replicare la logica incrementale usata dalle
  scritture "normali": operazione O(n), accettabile perché l'import è raro.
- **CSV**: formato `Data,Titolo,Descrizione,Importo,Categoria`. Le categorie citate per nome
  vengono create automaticamente (colore/icona segnaposto) se non esistono. Righe malformate
  vengono scartate con un warning descrittivo, senza abortire l'intero import.
- `CsvUtils` è un parser/writer CSV scritto ad hoc (conforme RFC 4180: quoting, escape delle
  virgolette raddoppiate, campi con virgole/a-capo), invece di una dipendenza NuGet come
  CsvHelper: il bisogno reale è ridotto a una sola tabella con 5 colonne.

---

## 7. Presentation Layer (UI) — MVVM, pagine, grafici

Progetto: `ExpenseApp.UI` (`OutputType=Exe`, `SingleProject=true`).

### ViewModel

Tutti ereditano da `ViewModelBase` (`ObservableObject` di CommunityToolkit.Mvvm), che centralizza:
- `IsBusy` / `IsNotBusy` (stato di caricamento + guardia contro doppie invocazioni concorrenti);
- `Title`;
- `ErrorMessage` (messaggi user-friendly, tipicamente presi da `Result.Failure(...)`);
- `RunOnMainThreadAsync`: aggiorna lo stato sul thread UI tramite `MainThread.InvokeOnMainThreadAsync`
  quando un'`Application` MAUI è realmente attiva, altrimenti esegue direttamente (fallback per gli
  host di test headless, senza dover mockare un dispatcher).

| ViewModel | Pagina | Responsabilità |
|---|---|---|
| `MainViewModel` | `MainPage` | Lista spese paginata (scroll infinito, `PageSize=50`), filtri (testo, categoria, anno, mese), pull-to-refresh, comandi di navigazione/modifica/eliminazione |
| `AddExpenseViewModel` | `AddExpensePage` | Form unico creazione/modifica spesa; la modalità è determinata dalla presenza di un `ExpenseId` valido, letto via `IQueryAttributable.ApplyQueryAttributes` (non `[QueryProperty]`, che non supporta `Guid` — vedi `GUIDA.md` §9) |
| `AnalyticsViewModel` | `AnalyticsPage` | Grafico a colonne impilate (andamento annuale per categoria) + grafico a torta (ripartizione mensile), alimentati **esclusivamente** da `IAnalyticsService` |

Altri tipi di supporto in `ViewModels/` **non ancora collegati a nessuna Views** (vedi
`CriticitaENext.md` per l'analisi di questo gap): `BudgetProgressItem` (Bullet Graph budget),
`HeatmapDayItem` (cella calendario), `TreemapDrawable` (treemap "squarified" via `IDrawable`,
implementazione dell'algoritmo di Bruls/Huizing/van Wijk).

### Navigazione (`AppShell`)

`MainPage` è l'unica `ShellContent` di primo livello. `AddExpensePage` e `AnalyticsPage` sono
raggiunte via `Shell.GoToAsync` (route registrate esplicitamente in `AppShell.xaml.cs`), non come
tab. Ogni comando di navigazione ha un proprio `try/catch`: i comandi generati da
CommunityToolkit.Mvvm sono invocati "fire-and-forget" dal binding, e un'eccezione non osservata
su Android termina l'intero processo (vedi `GUIDA.md` §9).

### Ciclo di vita delle registrazioni DI (`MauiProgram.RegisterPresentation`)

- `MainPage`/`MainViewModel`, `AnalyticsPage`/`AnalyticsViewModel` → **Singleton** (uniche
  destinazioni raggiungibili dalla navigazione principale, un solo stato "vivo" per sessione).
- `AddExpensePage`/`AddExpenseViewModel` → **Transient** (lo stesso form serve sia "Nuova spesa"
  che "Modifica spesa": ogni navigazione deve ottenere uno stato pulito).

### Converter XAML

| Converter | Uso |
|---|---|
| `HexColorToColorConverter` | `ColorHex` di una categoria → `Microsoft.Maui.Graphics.Color` (fallback grigio se non parsabile) |
| `InverseBoolConverter` | inversione booleana (es. disabilitare "Salva" mentre `IsBusy`) |
| `StringToBoolConverter` | visibilità di banner di errore (`true` se la stringa non è vuota/whitespace) |

### Grafici (LiveCharts2)

`AnalyticsViewModel` trasforma i `MonthlySummaryDto` piatti (una riga per mese/categoria) in serie
pronte per il rendering:
- **`YearlySeries`**: una `StackedColumnSeries<double>` per categoria, 12 valori (mesi mancanti =
  0) — grafico a colonne impilate dell'andamento annuale.
- **`MonthlyBreakdownSeries`**: una `PieSeries<double>` per categoria — ripartizione del mese
  selezionato.

Colori delle serie derivati direttamente da `Category.ColorHex` (`SKColor.TryParse`, fallback
grigio).

---

## 8. Il modello dati e la strategia di pre-aggregazione

Questo è **il concetto architetturale più importante** dell'app, ripetuto e motivato in molti
punti del codice: **i grafici e i totali non eseguono mai `SUM`/`GROUP BY` su `Expenses` a
runtime**. Leggono esclusivamente `MonthlySummaries`, una tabella di pre-aggregazione mantenuta
sincronizzata **nella stessa transazione DB** di ogni scrittura su `Expenses`.

```
┌───────────────┐   ogni Add/Update/Delete    ┌────────────────────┐
│   Expenses    │ ──────────────────────────► │  MonthlySummaries  │
│ (30.000+ righe)│   aggiorna ATOMICAMENTE     │ (Year,Month,CatId) │
│               │   nella stessa transazione  │  ≈ poche centinaia │
└───────────────┘                              │  di righe anche a  │
        ▲                                       │  10+ anni di uso  │
        │ letta SOLO da:                        └────────────────────┘
        │ - liste paginate (Skip/Take)                    ▲
        │ - ricerca filtrata                               │ letta SOLO da:
        │ - heatmap giornaliera (eccezione motivata)        │ IAnalyticsService,
        └───────────────────────────────────────────────────┘ IBudgetService
```

Cardinalità di `MonthlySummaries`: `anni × 12 mesi × N categorie` — con 10 anni e 20 categorie,
≈2.400 righe **indipendentemente** da quante decine di migliaia di spese esistano. È esattamente
ciò che i test di `Scalability/ScalabilityTests.cs` dimostrano empiricamente (tempo di risposta
di `AnalyticsService` pressoché costante a 1.000, 10.000 e 30.000 spese).

Le liste (non i grafici) restano invece O(n) rispetto allo storico, ma **paginate**: ogni pagina
materializza sempre e solo `PageSize` righe (default 50), grazie a `Skip`/`Take` applicato lato
database **prima** del `Join` con `Categories`, mai l'intero storico in memoria.

**Limite noto e documentato**: SQLite implementa `OFFSET` scansionando e scartando le righe
precedenti — il costo di `Skip(n)` cresce linearmente con `n`, non è O(1). Per lo scroll infinito
(avanzamento sequenziale) l'impatto è limitato; per un ipotetico "salta a pagina 500" sarebbe
significativo (vedi `QueryPerformanceTests.GetExpensesPagedAsync_DeepPage_IdentifiesOffsetScalabilityCost`
e `CriticitaENext.md`).

---

## 9. Composition root: come tutto si aggancia (MauiProgram)

`MauiProgram.CreateMauiApp()` è l'**unico punto** in cui tutti i 4 layer vengono assemblati via
IoC container (nessun layer sottostante conosce `MauiProgram` o i layer superiori). In ordine:

1. `UseMauiApp<App>()`, `UseSkiaSharp()` **e** `UseLiveCharts()` (entrambi richiesti da LiveCharts2
   — l'omissione del secondo produce un errore runtime generico e fuorviante, vedi `GUIDA.md` §9).
2. `builder.Services.AddExpenseAppInfrastructure()` — registra `ISecurityService`,
   `ISqliteConnectionFactory`, `IAppDbContextFactory`; inizializza `SqlCipherInitializer`.
3. `builder.Services.AddExpenseAppApplication()` — registra i 6 Services applicativi (tutti
   **Singleton**, essendo stateless: creano un `AppDbContext` short-lived per ogni operazione).
4. `RegisterPresentation(builder.Services)` — Shell, Views, ViewModel (vedi §7 per i lifetime).
5. `InitializeDatabase(app.Services)` — **bloccante e sincrono** (`.GetAwaiter().GetResult()`,
   sicuro qui perché invocato prima che esista un ciclo di messaggi UI): inizializza la connessione
   cifrata, crea lo schema (`EnsureCreated`), applica la migrazione manuale idempotente per
   `Budgets` (per gli utenti con un'installazione precedente all'introduzione dell'entità), semina
   6 categorie di default se il DB è vuoto.

---

## 10. Funzionalità offerte all'utente, schermata per schermata

### MainPage ("Le mie spese")
- Lista spese con **scroll infinito** (soglia di ricarica: 5 elementi dalla fine).
- **Pull-to-refresh**.
- Filtro combinabile: testo libero (titolo/descrizione, applicato solo al tap su "Filtra", non ad
  ogni carattere), categoria, anno, mese (il filtro mese è **indipendente dall'anno**: permette
  ricerche come "tutte le spese di agosto, di ogni anno").
- Totale delle sole spese **attualmente caricate in memoria** (non il totale storico complessivo,
  che richiederebbe `IAnalyticsService`).
- Tap su una riga → modifica; swipe/comando dedicato → eliminazione.

### AddExpensePage ("Nuova spesa" / "Modifica spesa")
- Un unico form per creazione e modifica.
- Campi: importo, titolo, descrizione (opzionale), data (DatePicker), categoria (Picker).
- Validazione applicativa/di dominio con messaggio di errore inline (niente navigazione se fallisce).

### AnalyticsPage ("Analisi spese")
- Selettore anno con frecce ◀▶, grafico a colonne impilate (una serie per categoria, 12 mesi).
- Totale annuale.
- Selettore mese con frecce ◀▶, grafico a torta con la ripartizione per categoria del mese.
- Totale mensile.

### Funzionalità implementate lato Application/Domain ma **prive di UI** (vedi `CriticitaENext.md`)
- Gestione categorie (creazione/modifica/eliminazione: `ICategoryService` è completo, ma non
  esiste alcuna pagina per accedervi — l'utente è limitato alle 6 categorie seminate di default).
- Budget mensili per categoria e relativo Bullet Graph (`IBudgetService`, `BudgetProgressItem`).
- Radar chart "mese corrente vs media storica" (`IAnalyticsService.GetRadarComparisonAsync`,
  `CategoryRadarPointDto`).
- Heatmap del calendario (`IAnalyticsService.GetDailySpendingForMonthAsync`, `HeatmapDayItem`).
- Treemap proporzionale delle categorie (`TreemapDrawable`, algoritmo "squarified" già implementato).
- Export/import JSON (backup completo) e CSV (`IDataPortabilityService`).
- Ricerca avanzata per range di importo (`ISearchService`/`SearchExpensesQuery` supporta
  `MinAmount`/`MaxAmount`, non esposti nella UI di filtro di `MainPage`).

---

## 11. Sicurezza

- **Cifratura a riposo**: database SQLite cifrato con SQLCipher (AES-256) tramite SQLite3 Multiple
  Ciphers. Verificato con test end-to-end che leggono i byte grezzi del file su disco
  (`SqlCipherEncryptionTests`, vedi §12).
- **Gestione della chiave**: passphrase a 256 bit, generata con un CSPRNG
  (`RandomNumberGenerator.Fill`), mai in chiaro su disco o nel codice sorgente; persistita in
  `SecureStorage` (Keychain iOS / Keystore Android).
- **Protezione contro perdita silenziosa dei dati**: un guasto di lettura da `SecureStorage` in
  presenza di un database già esistente su disco **non** genera automaticamente una nuova chiave
  (che renderebbe lo storico illeggibile); viene invece propagata un'eccezione dedicata
  (`SecureStorageUnavailableException`) che il chiamante deve gestire esplicitamente.
- **Vincoli SQL**: `foreign_keys = ON` sempre attivo; `DeleteBehavior.Restrict` su tutte le FK
  verso `Categories` (non si può eliminare una categoria con spese/budget/summary collegati senza
  un'azione esplicita), enforced sia a livello applicativo (messaggi leggibili) sia a livello di
  schema (rete di sicurezza).
- **Superficie di rete**: allo stato attuale l'app **non effettua alcuna chiamata di rete** (nessun
  client HTTP nel codice esaminato); il permesso Android `INTERNET` dichiarato nel manifest sembra
  un residuo del template di progetto (vedi `CriticitaENext.md`).

---

## 12. Strategia di test

4 progetti di test, organizzati per livello architetturale e tipo di garanzia (dettagli comandi in
`GUIDA.md` §4):

| Progetto | Cosa dimostra |
|---|---|
| `ExpenseApp.Domain.Tests` | Ogni regola di validazione delle entità (limiti, trimming, normalizzazione), inclusi i casi limite (es. titolo esattamente a 120 caratteri) |
| `ExpenseApp.Application.Tests/Services` | Comportamento dei Services contro un vero motore SQLite (non mock): transazionalità, coerenza `Expenses`↔`MonthlySummaries`, casi di errore applicativo |
| `ExpenseApp.Application.Tests/Security` | Cifratura realmente applicata al file fisico (assenza dell'header SQLite in chiaro), rifiuto di apertura con chiave errata/assente, e il fix di recovery della passphrase (nessuna sovrascrittura silenziosa) |
| `ExpenseApp.Application.Tests/Performance` | Tempi di risposta assoluti a 30.000 spese/10 anni, con soglie "CI-safe" più larghe del target di prodotto (50ms su dispositivo reale) |
| `ExpenseApp.Application.Tests/Scalability` | **Forma della curva** (costante vs lineare) al crescere del volume (1k/10k/30k): prova diretta che `AnalyticsService` è O(1) rispetto al numero di spese |
| `ExpenseApp.UI.Tests` | ViewModel (`MainViewModel`, `AddExpenseViewModel`, `AnalyticsViewModel`) con un DB SQLite temporaneo, senza dipendere da un vero host MAUI grazie all'astrazione `IAppDbContextFactory` |

`SqliteTestDatabase` (in `TestSupport/`) è l'implementazione chiave che rende tutto questo
possibile: fornisce un `IAppDbContextFactory` basato su un file SQLite temporaneo isolato, invece
del percorso reale gestito da `SqliteConnectionFactory` (che dipende da
`Microsoft.Maui.Storage.FileSystem`/`SecureStorage`, non disponibili in un host di test headless).
Questo è precisamente il motivo per cui i Services dipendono dall'**astrazione**
`IAppDbContextFactory` e non da un'implementazione concreta.

---

## 13. Glossario dei file principali

| File | Ruolo in una frase |
|---|---|
| `ExpenseApp.Domain/Entities/*.cs` | Le 4 entità di dominio con le loro regole di business |
| `ExpenseApp.Infrastructure/Data/AppDbContext.cs` | Schema EF Core, indici, PRAGMA, conversioni `decimal→double` |
| `ExpenseApp.Infrastructure/Data/SqlCipherInitializer.cs` | Registrazione del provider SQLite cifrato + costruzione dell'URI con schema `cipher=sqlcipher` |
| `ExpenseApp.Infrastructure/Security/SecurityService.cs` | Generazione/recupero sicuro della chiave AES-256, con protezione anti-perdita-dati |
| `ExpenseApp.Application/Services/ExpenseService.cs` | Pattern transazionale Expenses↔MonthlySummary (il cuore della coerenza dati) |
| `ExpenseApp.Application/Services/AnalyticsService.cs` | Tutte le query "solo MonthlySummaries" per i grafici |
| `ExpenseApp.Application/Services/DataPortabilityService.cs` | Export/import JSON e CSV |
| `ExpenseApp.UI/MauiProgram.cs` | Composition root: DI, inizializzazione DB, seed categorie |
| `ExpenseApp.UI/ViewModels/MainViewModel.cs` | Lista paginata + filtri + scroll infinito |
| `ExpenseApp.UI/ViewModels/AnalyticsViewModel.cs` | Costruzione delle serie LiveCharts2 dai DTO |
| `ExpenseApp.UI/ViewModels/TreemapDrawable.cs` | Algoritmo di layout "squarified" per il treemap (non ancora usato da alcuna View) |
| `ExpenseApp.Application.Tests/TestSupport/SqliteTestDatabase.cs` | Infrastruttura di test che rende possibile testare i Services senza MAUI reale |
