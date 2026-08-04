# Criticità e Sviluppi Futuri — ExpenseApp

Questo documento raccoglie, in modo onesto e ragionato, **tutto ciò che manca o non
funziona ancora come dovrebbe** in ExpenseApp, ordinato per gravità/impatto, con una
proposta concreta di intervento per ciascun punto. È il complemento di `README.md`
(cosa fa l'app) e `GUIDA.md` (come si usa/builda/rilascia).

> **Nota di metodo**: alcune criticità di performance/scalabilità (deep pagination,
> ricerca full-text) sono già state identificate, misurate con test dedicati e
> **deliberatamente posticipate** dal team con una motivazione esplicita in
> `TESTING.md` §2.1–§2.2. Questo documento le richiama in breve (§5) senza
> duplicarne l'analisi completa, e si concentra soprattutto su **gap non ancora
> documentati altrove**: funzionalità a metà, assenza di processi, rischi di
> sicurezza/UX, debito tecnico strutturale.

---

## Indice

1. [🔴 Critico — Funzionalità applicative complete ma prive di qualunque UI](#1--critico--funzionalità-applicative-complete-ma-prive-di-qualunque-ui)
2. [🔴 Critico — Nessuna gestione delle categorie](#2--critico--nessuna-gestione-delle-categorie)
3. [🔴 Critico — Nessun sistema di migrazioni dello schema](#3--critico--nessun-sistema-di-migrazioni-dello-schema)
4. [🟠 Alto — Assenza totale di processi (CI/CD, qualità, rilascio)](#4--alto--assenza-totale-di-processi-cicd-qualità-rilascio)
5. [🟠 Alto — Debito tecnico di performance già noto (richiamo da TESTING.md)](#5--alto--debito-tecnico-di-performance-già-noto-richiamo-da-testingmd)
6. [🟠 Alto — UX: nessuna conferma distruttiva, nessuno stato vuoto, nessuna gestione errori globale](#6--alto--ux-nessuna-conferma-distruttiva-nessuno-stato-vuoto-nessuna-gestione-errori-globale)
7. [🟠 Alto — Sicurezza applicativa incompleta oltre la cifratura a riposo](#7--alto--sicurezza-applicativa-incompleta-oltre-la-cifratura-a-riposo)
8. [🟡 Medio — Rilascio: asset segnaposto, manifest incompleti, permessi non giustificati](#8--medio--rilascio-asset-segnaposto-manifest-incompleti-permessi-non-giustificati)
9. [🟡 Medio — Internazionalizzazione e localizzazione assenti](#9--medio--internazionalizzazione-e-localizzazione-assenti)
10. [🟡 Medio — Gestione dati: nessun backup/cloud sync, nessuna gestione multi-dispositivo](#10--medio--gestione-dati-nessun-backupcloud-sync-nessuna-gestione-multi-dispositivo)
11. [🟡 Medio — Modello dati limitato rispetto a un'app di budgeting matura](#11--medio--modello-dati-limitato-rispetto-a-unapp-di-budgeting-matura)
12. [🟢 Basso — Rifiniture di codice e coerenza interna](#12--basso--rifiniture-di-codice-e-coerenza-interna)
13. [🟢 Basso — Accessibilità e osservabilità](#13--basso--accessibilità-e-osservabilità)
14. [Roadmap proposta, in ordine di esecuzione consigliato](#roadmap-proposta-in-ordine-di-esecuzione-consigliato)

---

## 1. 🔴 Critico — Funzionalità applicative complete ma prive di qualunque UI

Analizzando il codice end-to-end emerge che l'**Application Layer implementa
funzionalità sostanzialmente più ricche di quelle raggiungibili dall'utente**. Il
backend esiste, è testato, ma non è collegato a **nessuna** `View`:

| Funzionalità | Cosa esiste già (Application/UI di supporto) | Cosa manca |
|---|---|---|
| **Budget mensili per categoria** | `IBudgetService` completo (get/set/delete, upsert), `BudgetDto` con `ProgressRatio`, `BudgetProgressItem` (ViewModel di presentazione già con colori semaforici verde/giallo/rosso pronto per binding) | Nessuna pagina, nessun comando, nessun binding in `AnalyticsPage.xaml`. L'utente **non può impostare un budget** in nessun punto dell'app |
| **Radar chart "mese vs media storica"** | `IAnalyticsService.GetRadarComparisonAsync`, `CategoryRadarPointDto` | `AnalyticsViewModel` non chiama mai questo metodo; nessuna serie radar in `AnalyticsPage.xaml` |
| **Heatmap del calendario** | `IAnalyticsService.GetDailySpendingForMonthAsync`, `HeatmapDayItem` (già con `CellColor`/`TextColor` calcolati) | Nessuna griglia calendario in nessuna `View` |
| **Treemap proporzionale delle categorie** | `TreemapDrawable`: implementazione **completa e non banale** dell'algoritmo "squarified" (Bruls/Huizing/van Wijk), con calcolo di leggibilità del testo (contrasto WCAG semplificato) | Nessun `GraphicsView` in nessuna `View` lo referenzia. È codice morto, mai eseguito in produzione, mai visto da un utente |
| **Export/Import dati (JSON backup completo, CSV spese)** | `IDataPortabilityService` completo: export JSON con `SchemaVersion`, export CSV RFC 4180, import con upsert e recupero da righe malformate | Nessun pulsante "Esporta"/"Importa" in nessuna pagina. Un utente che disinstalla l'app **perde tutto lo storico** senza alcuna via di backup manuale |
| **Filtro per intervallo di importo** | `SearchExpensesQuery.MinAmount`/`MaxAmount`, già gestiti da `SearchService` | Nessun controllo (`Entry`/`Slider`) in `MainPage.xaml`: il filtro esiste nel backend ma è irraggiungibile dall'utente |
| **Ordinamento per importo/titolo** | `ExpenseSortField.Amount`/`Title`, già gestiti da `SearchService` | `MainViewModel` non espone alcuna opzione di ordinamento: la lista è sempre e solo per data decrescente |

**Perché è critico**: non è un semplice elenco di "funzionalità future", è **lavoro già
scritto, in parte già testato indirettamente tramite i Services, che non genera alcun
valore per l'utente finale** finché non viene collegato. Rappresenta inoltre un rischio
di manutenzione silenzioso: `TreemapDrawable` e `HeatmapDayItem`, non essendo mai
eseguiti a runtime da un test o da un utente reale, potrebbero contenere bug latenti
mai osservati (nessun test di rendering esiste per questi componenti).

**Raccomandazione**: prima di aggiungere nuove funzionalità, **completare il collegamento
UI di quanto già esiste**. Ordine di priorità suggerito in base al rapporto
valore/sforzo:
1. Export/Import dati (rischio concreto di perdita dati per l'utente, sforzo UI minimo:
   due pulsanti + un `FilePicker`/condivisione file).
2. Budget con Bullet Graph (`BudgetProgressItem` è già pronto per il binding, serve solo
   una sezione in `AnalyticsPage` + una piccola form di impostazione).
3. Filtro per importo in `MainPage` (un paio di `Entry` numeriche + wiring nel
   `SearchExpensesQuery` già costruito da `MainViewModel.BuildSearchQuery`).
4. Heatmap e Radar chart (più lavoro di layout XAML, valore incrementale minore rispetto
   ai primi tre).
5. Treemap (in sovrapposizione funzionale con il grafico a torta già esistente; valutare
   se tenerlo come vista alternativa opzionale o rimuoverlo se ridondante).

---

## 2. 🔴 Critico — Nessuna gestione delle categorie

`ICategoryService` è **completo e testato** (`CreateAsync`, `UpdateAsync`, `DeleteAsync`
con protezione da cancellazione se esistono spese collegate), ma **non esiste alcuna
pagina che lo utilizzi** per creare, modificare o eliminare una categoria.

L'utente è quindi permanentemente vincolato alle **6 categorie seminate al primo avvio**
(Alimentari, Trasporti, Casa, Svago, Salute, Altro — vedi
`MauiProgram.SeedDefaultCategoriesIfEmpty`). Per un'app il cui intero scopo è il
monitoraggio spese personalizzato su 10+ anni, l'impossibilità di adattare le categorie
alle proprie esigenze (es. aggiungere "Abbonamenti", "Animali domestici", rinominare
"Svago" in "Tempo libero", cambiarne il colore) è una lacuna funzionale grave, aggravata
dal fatto che **l'unico modo indiretto per creare una categoria è tramite l'import CSV**
(`DataPortabilityService.ImportExpensesFromCsvAsync` le crea automaticamente per nome se
mancanti) — un percorso non scopribile e non pensato per questo scopo.

**Raccomandazione**: introdurre una `CategoriesPage`/`CategoriesViewModel` (lista +
form create/edit + conferma di eliminazione), raggiungibile da un nuovo voce di
navigazione in `AppShell`. Sforzo contenuto: il pattern è già lo stesso di
`AddExpensePage`/`AddExpenseViewModel` (form singolo, `ICategoryService` già pronto).

---

## 3. 🔴 Critico — Nessun sistema di migrazioni dello schema

Lo schema del database viene creato con `context.Database.EnsureCreated()` al primo
avvio (`MauiProgram.InitializeDatabase`), **non con le Migrations di EF Core**. Questo
approccio ha già causato un incidente reale e documentato: gli utenti che avevano
installato l'app prima dell'introduzione dell'entità `Budget` si ritrovavano con
`no such table: Budgets` al primo utilizzo del Bullet Graph, perché `EnsureCreated()`
**non fa nulla se il file del database esiste già**, indipendentemente da quanto lo
schema del modello sia cambiato nel frattempo.

Il fix attuale (`MauiProgram.EnsureBudgetsTableExists`, con `CREATE TABLE IF NOT EXISTS`
e `CREATE UNIQUE INDEX IF NOT EXISTS` scritti a mano in SQL raw) **funziona ma non
scala**: ogni futura modifica allo schema (nuova colonna, nuovo indice, nuova tabella)
richiederà lo stesso pattern manuale, duplicato e soggetto a errori umani (dimenticare
un `IF NOT EXISTS`, un `ALTER TABLE` per una colonna aggiunta a una tabella esistente
non è nemmeno gestibile con questo approccio in modo altrettanto semplice).

**Impatto pratico**: qualunque evoluzione del modello dati (es. aggiungere
sottocategorie, tag, allegati — vedi §11) rischia di **rompere silenziosamente le
installazioni esistenti** se lo sviluppatore dimentica di replicare il pattern
`EnsureXyzTableExists`.

**Raccomandazione**: migrare a **EF Core Migrations** (`dotnet ef migrations add`,
`context.Database.MigrateAsync()` al posto di `EnsureCreated()`). Passi concreti:
1. Generare una prima migrazione "baseline" che rispecchi lo schema attuale.
2. Sostituire `EnsureCreated()`/`EnsureBudgetsTableExists()` con `MigrateAsync()` in
   `MauiProgram.InitializeDatabase`.
3. Verificare che le Migrations EF Core funzionino correttamente con un database
   **cifrato SQLCipher** (il provider SQLite3 Multiple Ciphers dovrebbe essere
   trasparente a EF Core Migrations, ma va validato con un test dedicato prima del
   rollout, data la sensibilità del percorso di avvio).
4. Aggiungere un test di integrazione che verifichi l'upgrade da uno schema "vecchio"
   (fixture con lo schema pre-`Budget`) allo schema corrente, per prevenire regressioni
   dello stesso tipo di quella già occorsa.

---

## 4. 🟠 Alto — Assenza totale di processi (CI/CD, qualità, rilascio)

- **Nessuna pipeline CI/CD**: nessuna cartella `.github/workflows`, nessun
  `azure-pipelines.yml`. Build, test e (soprattutto) rilascio sono **interamente
  manuali** (vedi `GUIDA.md` §7 per una proposta di pipeline di partenza). Questo
  significa che non esiste alcuna rete di sicurezza automatica contro regressioni prima
  che il codice raggiunga un branch principale.
- **Nessun branch protection / code review enforcement** verificabile dal codice (fuori
  scope di analisi diretta del filesystem, ma coerente con l'assenza di CI).
- **Nessuna soglia di code coverage** imposta né misurata sistematicamente (coverlet è
  configurato ma non collegato a un gate).
- **Nessun changelog/versioning semantico**: `ApplicationDisplayVersion`/
  `ApplicationVersion` sono impostati staticamente a `1.0`/`1` senza un processo di
  incremento documentato.
- **Nessun processo di gestione dei segreti** (firma Android/iOS/Windows, eventuali
  chiavi API future) documentato o predisposto (es. GitHub Secrets, Azure Key Vault).

**Raccomandazione**: implementare la pipeline di riferimento già proposta in
`GUIDA.md` §7 come primo passo minimo, poi aggiungere: gate di coverage, build
automatica dei pacchetti firmati per ogni piattaforma su tag Git, un `CHANGELOG.md`
mantenuto ad ogni release.

---

## 5. 🟠 Alto — Debito tecnico di performance già noto (richiamo da TESTING.md)

Due criticità di performance sono già state identificate, misurate con test dedicati, e
**consapevolmente posticipate** dal team con motivazione esplicita. Le richiamiamo qui
per completezza della vista d'insieme; per l'analisi completa vedi `TESTING.md` §2.1 e
§2.2.

- **Deep pagination con `Skip`/`Take`**: il costo di `OFFSET` in SQLite cresce
  linearmente con la profondità della pagina. Non è un problema oggi (lo scroll infinito
  avanza sempre sequenzialmente), ma **bloccherebbe** una futura funzionalità "salta a
  una data specifica" o uno scrollbar con salto diretto. Soluzione proposta in
  `TESTING.md`: keyset/cursor-based pagination, con cambio di firma pubblica di
  `IExpenseService`/`ISearchService`.
- **Ricerca testuale (`LIKE '%...%'`) degrada a full table scan**: accettabile ai
  volumi attuali (30.000 righe), ma bloccante se la ricerca testuale diventasse un caso
  d'uso ad alta frequenza o il volume crescesse molto oltre i benchmark misurati.
  Soluzione proposta: tabella virtuale SQLite FTS5, sincronizzata via trigger.

**Raccomandazione**: nessuna azione immediata necessaria (come già concluso dal team),
ma **entrambi i punti vanno rivalutati** se/quando si implementano le funzionalità di §1
(in particolare un'eventuale vista Heatmap/Calendario potrebbe introdurre proprio quel
pattern di "salto a una data" che renderebbe rilevante il primo punto).

---

## 6. 🟠 Alto — UX: nessuna conferma distruttiva, nessuno stato vuoto, nessuna gestione errori globale

- **Eliminazione spesa senza conferma**: `MainViewModel.DeleteExpenseAsync` chiama
  direttamente `_expenseService.DeleteExpenseAsync` non appena il comando è invocato
  dalla `View` (tipicamente uno swipe-to-delete o un bottone), **senza alcun dialog di
  conferma** ("Sei sicuro di voler eliminare questa spesa?"). Su un'app che gestisce
  10 anni di storico, un'eliminazione accidentale (es. uno swipe involontario su
  `CollectionView`) è irreversibile e senza rete di sicurezza (nessun cestino/undo).
- **Nessuno stato vuoto (`empty state`)**: `MainPage.xaml` non gestisce esplicitamente
  il caso "nessuna spesa registrata" (es. dopo l'installazione, prima di inserire la
  prima spesa, o dopo un filtro che non produce risultati): l'utente vede semplicemente
  una `CollectionView` vuota, senza alcun messaggio guida ("Nessuna spesa trovata.
  Aggiungine una!" / "Nessun risultato per questo filtro").
- **Nessuna gestione errori globale/crash reporting**: `builder.Logging.AddDebug()` è
  attivo solo in `#if DEBUG`. In Release non esiste alcun sink di logging strutturato
  (es. Application Insights, Sentry, AppCenter Crashes) né un handler globale per
  eccezioni non gestite (`AppDomain.UnhandledException`,
  `TaskScheduler.UnobservedTaskException`): un crash in produzione non lascia **alcuna
  traccia diagnosticabile** oltre a quanto l'OS stesso registra.
- **Parsing dell'importo sensibile alla cultura del dispositivo**: `AddExpensePage.xaml`
  usa `<Entry Text="{Binding Amount}" Keyboard="Numeric" .../>` con `Amount` di tipo
  `decimal`. Il binding MAUI di default usa `CultureInfo.CurrentCulture` per il parsing:
  su un dispositivo con impostazioni regionali che usano la virgola come separatore
  decimale, digitare "12.50" invece di "12,50" (o viceversa) può silenziosamente
  fallire il binding o produrre un valore inatteso, senza alcun messaggio di errore
  visibile prima del tentativo di salvataggio.

**Raccomandazione**:
1. Aggiungere un `DisplayAlert` di conferma prima di `DeleteExpenseCommand`.
2. Aggiungere un template di stato vuoto in `MainPage.xaml`
   (`CollectionView.EmptyView`).
3. Introdurre un handler globale di eccezioni non gestite in `MauiProgram`/`App.xaml.cs`
   e valutare l'integrazione di un servizio di crash reporting.
4. Validare esplicitamente il formato dell'importo lato ViewModel (es. un
   `Entry` di tipo testo con parsing esplicito e messaggio di errore, invece di
   affidarsi al binding automatico) o quantomeno testare il comportamento su culture
   diverse dall'italiano.

---

## 7. 🟠 Alto — Sicurezza applicativa incompleta oltre la cifratura a riposo

La cifratura del database (SQLCipher/AES-256) è solida e ben testata (vedi `README.md`
§11), ma la sicurezza **applicativa** attorno ad essa ha gap concreti:

- **Nessuna barriera d'accesso all'app**: una volta sbloccato il dispositivo, l'app si
  apre direttamente sui dati finanziari dell'utente, senza alcun PIN/biometria
  aggiuntivi (`Microsoft.Maui.Authentication`/`Plugin.Fingerprint` o equivalenti non
  sono referenziati in nessun `.csproj`). Per un'app di finanza personale, un secondo
  fattore di protezione locale (Face ID/Touch ID/PIN app-specifico) è una funzionalità
  attesa e ragionevolmente semplice da aggiungere.
- **`RegenerateDatabasePassphraseAsync` è "orfano" e potenzialmente pericoloso**: il
  metodo esiste in `ISecurityService`/`SecurityService`, con un commento esplicito che
  ne descrive l'uso corretto ("da usare SOLO in combinazione con una re-cifratura del
  DB esistente, PRAGMA rekey"), ma **nessun punto del codice applicativo o della UI lo
  invoca**, né esiste alcuna implementazione del `PRAGMA rekey` che dovrebbe
  accompagnarlo. Se in futuro qualcuno lo richiamasse isolatamente (es. per un'ipotetica
  funzionalità "rigenera chiave" mal implementata), il database esistente diventerebbe
  **permanentemente illeggibile**, esattamente il rischio che il fix di `TESTING.md`
  §2.3 aveva eliminato per il percorso di lettura normale.
- **Nessun meccanismo di recovery/backup della passphrase per l'utente**: se
  `SecureStorage` viene invalidato (cambio dispositivo, reset del Keystore/Keychain,
  scenari già descritti in `TESTING.md` §2.3), l'app ora fallisce in modo esplicito e
  diagnosticabile invece di corrompere silenziosamente i dati — **ma non offre alcuna
  via di recupero**: l'utente perde comunque l'accesso permanente allo storico, solo con
  un messaggio di errore invece che silenziosamente. Non esiste un export "in chiaro"
  di emergenza, né una passphrase derivata da qualcosa che l'utente possa
  ricordare/reinserire (es. un PIN utente usato per derivare/proteggere ulteriormente la
  chiave).
- **Permesso Android `INTERNET` non giustificato**: l'app non effettua alcuna chiamata
  di rete nel codice esaminato, ma dichiara `<uses-permission android:name=
  "android.permission.INTERNET" />`. Un permesso dichiarato ma inutilizzato è un
  dettaglio minore per la sicurezza in sé, ma è comunque un red flag in una eventuale
  revisione di sicurezza/privacy (perché un'app "senza rete" richiede accesso a
  Internet?) e va o rimosso o documentato con l'uso futuro previsto.

**Raccomandazione**:
1. Valutare l'aggiunta di un lock biometrico/PIN opzionale all'apertura dell'app.
2. Se `RegenerateDatabasePassphraseAsync` non viene completato con una vera
   implementazione di re-cifratura (`PRAGMA rekey`) a breve termine, **rimuoverlo o
   marcarlo esplicitamente come non pronto all'uso** (es. `[Obsolete]` con messaggio)
   per prevenire un uso accidentale distruttivo.
3. Progettare consapevolmente una strategia di recovery (anche solo "esporta un backup
   JSON periodico non cifrato in una cartella scelta dall'utente, protetta a livello di
   OS" come mitigazione minima, una volta implementato §1 punto 1).
4. Rimuovere il permesso `INTERNET` se non è pianificato un uso a breve termine, o
   documentarne lo scopo futuro (es. sync cloud, vedi §10).

---

## 8. 🟡 Medio — Rilascio: asset segnaposto, manifest incompleti, permessi non giustificati

Già raccolti in dettaglio nella checklist pre-rilascio di `GUIDA.md` §10; qui il
riepilogo dei motivi:

- Icona e splash screen sono ancora gli **SVG segnaposto del template `dotnet-maui`**
  (colore `#512BD4`, il viola di default), non asset di brand.
- `MauiProgram.ConfigureFonts` referenzia `OpenSans-Regular.ttf`/`OpenSans-Semibold.ttf`
  come font applicativi, ma **i file fisici non sono presenti** in
  `Resources/Fonts/` nell'albero del progetto analizzato: se non aggiunti prima della
  build finale, la registrazione fallirà o l'app userà un font di fallback silenzioso.
- `Platforms/Windows/Package.appxmanifest` contiene ancora `$placeholder$.png`,
  `PhoneProductId`/`PhonePublisherId` a zero, e un `Publisher="CN=ExpenseApp"` che non è
  un vero certificato di firma: **non pubblicabile così com'è** su Microsoft Store o
  come MSIX aziendale firmato.
- Nessun file di **privacy policy** o dichiarazione di raccolta dati, obbligatoria per
  la pubblicazione su Google Play/App Store anche per un'app che non invia dati altrove
  (entrambi gli store richiedono comunque una policy dichiarata, anche se "non
  raccogliamo alcun dato").

**Raccomandazione**: eseguire la checklist di `GUIDA.md` §10 come gate obbligatorio
prima di qualunque pubblicazione pubblica; redigere una privacy policy minima (anche
un singolo file Markdown pubblicato su una pagina web, come richiesto dagli store).

---

## 9. 🟡 Medio — Internazionalizzazione e localizzazione assenti

- Tutte le stringhe UI (`AddExpensePage.xaml`, `MainPage.xaml`, `AnalyticsPage.xaml`,
  messaggi di errore restituiti dai Services) sono **hardcoded in italiano**, sia nel
  markup XAML sia nei messaggi `DomainException`/`Result.Failure` lato backend. Non
  esiste alcun file `.resx`/sistema di risorse localizzabili.
- `MainViewModel.PopulateFilterYearMonthOptions` usa esplicitamente
  `CultureInfo.GetCultureInfo("it-IT")` per i nomi dei mesi, indipendentemente dalla
  lingua/regione del dispositivo dell'utente.
- I formati valuta (`{0:C}` in vari binding XAML, es. `AddExpensePage`, celle di
  `MainPage`) usano la cultura corrente del dispositivo per il simbolo di valuta: su un
  dispositivo configurato con una cultura non italiana, l'app mostrerebbe comunque testi
  fissi in italiano ma un simbolo di valuta "straniero", un'esperienza incoerente.

**Raccomandazione**: se il pubblico target è esclusivamente italiano, documentare questa
scelta esplicitamente (es. nel `README.md`, già fatto qui) ed è accettabile lasciare lo
stato attuale. Se invece si prevede un pubblico internazionale, introdurre un sistema di
risorse `.resx` con `IStringLocalizer` (pattern standard .NET MAUI) prima che il numero
di stringhe hardcoded cresca ulteriormente (il refactoring diventa più costoso più tardi
si effettua).

---

## 10. 🟡 Medio — Gestione dati: nessun backup/cloud sync, nessuna gestione multi-dispositivo

- L'app è **strettamente single-device, single-user, offline-only**: non esiste alcuna
  sincronizzazione tra dispositivi, nessun backup automatico su cloud (iCloud Drive,
  Google Drive, OneDrive), nessun concetto di account.
- Come già evidenziato in §1 e §7, l'unica via di backup manuale (export JSON) esiste
  nel backend ma **non è raggiungibile dall'utente**: oggi, disinstallare l'app o
  perdere il dispositivo significa **perdita totale e permanente dello storico spese**.
- Se in futuro si introducesse una sincronizzazione multi-dispositivo, andrebbe
  progettata con attenzione una strategia di **risoluzione conflitti** (oggi assente per
  definizione, dato che esiste un solo database locale): `UpdatedAtUtc` su `Expense`
  esiste già e potrebbe fungere da base per un "last write wins", ma non è sufficiente
  da solo per una sincronizzazione robusta (mancano vector clock/tombstone per le
  eliminazioni, changefeed, ecc.).

**Raccomandazione**: priorità immediata sull'export/import manuale (§1, punto 1) come
mitigazione minima del rischio di perdita dati. Una vera sincronizzazione cloud è un
progetto sostanzialmente più ampio (richiede anche una revisione del modello di
sicurezza: la chiave SQLCipher oggi vive solo in SecureStorage locale) da pianificare
solo dopo aver validato che sia effettivamente un requisito di prodotto.

---

## 11. 🟡 Medio — Modello dati limitato rispetto a un'app di budgeting matura

Funzionalità comuni in app di monitoraggio spese comparabili, assenti sia nel Domain sia
nell'Application Layer (non solo in UI — qui manca anche la logica di base):

- **Nessuna spesa ricorrente/abbonamento** (es. "Netflix, 12,99€ ogni mese"): l'utente
  deve reinserire manualmente ogni mese ogni spesa fissa.
- **Nessuna gestione delle entrate**: il modello copre solo `Expense` (uscite); non
  esiste un concetto di reddito/entrata, quindi l'app non può calcolare un vero bilancio
  (entrate - uscite), solo il totale delle uscite.
- **Categorie piatte, nessuna sottocategoria**: già annotato esplicitamente nel codice
  stesso (commento su `TreemapDrawable`: *"il Domain di questa app non ha
  sottocategorie... non è quindi una gerarchia macro/sotto-categoria nidificata"*).
- **Nessuna suddivisione di una spesa tra più categorie** (split transaction, es. uno
  scontrino supermercato con voci sia "Alimentari" sia "Casa").
- **Nessun allegato**: non è possibile fotografare/allegare uno scontrino a una spesa.
- **Nessuna gestione multi-valuta**: `Amount` è un singolo `decimal`, senza alcun campo
  valuta; il simbolo mostrato dipende unicamente dalla cultura del dispositivo (vedi
  anche §9). Un utente che spende in valute diverse (es. viaggi) non ha modo di
  registrarlo correttamente.
- **Nessuna notifica/promemoria**: né un promemoria "non hai ancora registrato spese
  oggi", né un alert "hai superato il budget della categoria X" (nonostante il dato per
  calcolarlo — `BudgetDto.ProgressRatio` — esista già).

**Raccomandazione**: nessuna di queste è urgente rispetto ai punti 🔴/🟠 sopra. Vanno
trattate come backlog di prodotto, da priorizzare in base a feedback utenti reali una
volta che le funzionalità già scritte (§1) saranno effettivamente utilizzabili. Le
notifiche di sforamento budget sono probabilmente il miglior rapporto valore/sforzo,
dato che il dato è già calcolato lato backend.

---

## 12. 🟢 Basso — Rifiniture di codice e coerenza interna

- **Duplicazione delle versioni dei pacchetti NuGet** tra i vari `.csproj` (es.
  `Microsoft.Maui.Controls` versione `10.0.90` ripetuta in 5 file diversi,
  `Microsoft.EntityFrameworkCore.Sqlite.Core` versione `10.0.10` ripetuta in 4). Il
  progetto ha già un `Directory.Build.props` condiviso, oggi quasi vuoto (contiene solo
  un commento storico): è il punto naturale per centralizzare le versioni con **Central
  Package Management** (`Directory.Packages.props` + `ManagePackageVersionsCentrally`),
  eliminando il rischio — già concretizzato in passato, vedi i riferimenti a versioni
  errate nei commenti di `ExpenseApp.UI.csproj` — di disallineamenti tra progetti.
- **`SQLitePCLRaw.lib.e_sqlite3` versione `3.53.3`** è referenziato in tre `.csproj`
  (`ExpenseApp.UI`, `ExpenseApp.Application.Tests`, `ExpenseApp.UI.Tests`) nonostante un
  commento in `ExpenseApp.Infrastructure.csproj` affermi esplicitamente che quella
  numerazione "non è nemmeno una versione reale della famiglia SQLitePCLRaw" (che segue
  lo schema `2.1.x`). Il pacchetto resta referenziato — verificare se è davvero
  necessario o se è un residuo da rimuovere.
  - **Nomenclatura ambigua "Application"**: il progetto Application Layer si chiama
  letteralmente `ExpenseApp.Application`, in collisione di namespace con
  `Microsoft.Maui.Controls.Application`. Il problema è già stato risolto con
  qualificazioni esplicite in 2 punti (`App.xaml.cs`, `ViewModelBase.cs`), ma resta un
  **rischio ricorrente** per qualunque nuovo file scritto in futuro nel namespace
  `ExpenseApp.UI` che usi `Application.Current`/`Application.xxx` senza qualificazione:
  ogni occorrenza futura richiederà lo stesso accorgimento manuale, con lo stesso errore
  `CS0118` come primo sintomo. Un alias `global using` o una rinominazione del progetto
  (es. `ExpenseApp.Services`/`ExpenseApp.UseCases`) eliminerebbe il problema alla radice.
- **`AnalyticsViewModel.LoadYearAsync`/`LoadMonthBreakdownAsync`** non vengono mai
  invocati in coppia in modo reattivo al cambio di `SelectedYear`/`SelectedMonth`
  impostato da codice esterno (solo i comandi `Previous*`/`Next*` lo fanno): se in
  futuro si aggiungesse un Picker diretto per anno/mese (invece delle sole frecce
  ◀▶), andrebbe agganciato esplicitamente un `partial void OnSelectedYearChanged`.
- **`RecalculateVisibleTotal`** in `MainViewModel` calcola la somma delle sole spese
  attualmente caricate in memoria (una o più pagine), non il totale storico reale. Il
  nome della proprietà bindata (`TotalSpeseVisibili`) è corretto e onesto, ma se in
  futuro venisse mostrato in UI senza un'etichetta chiara ("totale delle spese
  visualizzate", non "totale spese"), rischia di confondere l'utente pensando sia un
  totale complessivo.

**Raccomandazione**: nessuna di queste rifiniture è bloccante; vanno affrontate
opportunisticamente (es. durante un refactoring più ampio, o quando si tocca comunque
uno dei file coinvolti) piuttosto che come lavoro dedicato a sé stante.

---

## 13. 🟢 Basso — Accessibilità e osservabilità

- Nessun uso di `SemanticProperties`/`AutomationProperties` in alcun file `.xaml`
  esaminato: screen reader (VoiceOver/TalkBack) non avrebbero etichette semantiche
  esplicite sui controlli custom (es. le celle della lista spese, i pulsanti icona-only
  come "◀"/"▶" in `AnalyticsPage`).
- Nessun supporto esplicito al **dark mode**/temi (nessun `AppThemeBinding` osservato
  nei file XAML analizzati): l'app erediterà il tema di sistema in modo probabilmente
  incompleto/incoerente per i colori custom (es. gli indicatori categoria, i colori
  semaforici di `BudgetProgressItem`, già scelti con valori fissi non theme-aware).
- Nessun test di accessibilità automatizzato né manuale documentato.
- Nessun test end-to-end/UI automation (Appium o equivalente) — già esplicitamente
  documentato come gap consapevole in `TESTING.md` §1 ("Cosa manca deliberatamente").

**Raccomandazione**: bassa priorità rispetto al resto del documento, ma da tenere
presente se l'app punta a una pubblicazione pubblica su store (alcuni requisiti di
accessibilità sono normativi in alcune giurisdizioni, es. l'European Accessibility Act
per app rivolte al mercato UE a partire dal 2025).

---

## Roadmap proposta, in ordine di esecuzione consigliato

Sintesi operativa di tutto il documento, pensata come sequenza di iterazioni:

1. **Sblocca il rischio di perdita dati**: collega `IDataPortabilityService` a due
   semplici pulsanti Esporta/Importa (§1, punto 1).
2. **Sblocca la personalizzazione di base**: aggiungi `CategoriesPage` (§2).
3. **Rendi lo schema evolvibile in sicurezza**: migra a EF Core Migrations (§3), prima
   di aggiungere qualunque nuovo campo/tabella.
4. **Metti in piedi una rete di sicurezza minima**: pipeline CI (build + test) da
   `GUIDA.md` §7 (§4).
5. **Chiudi i buchi UX più rischiosi**: conferma eliminazione, stato vuoto, handler
   errori globale (§6).
6. **Collega il resto del backend già scritto**: budget/Bullet Graph, poi radar chart,
   poi heatmap, poi valuta la reale utilità del treemap (§1, punti 2-5).
7. **Rivedi la sicurezza applicativa**: lock biometrico opzionale, decisione esplicita
   su `RegenerateDatabasePassphraseAsync`, permesso `INTERNET` (§7).
8. **Prepara il rilascio pubblico**: asset di brand, manifest completi, privacy policy
   (§8).
9. **Backlog di prodotto**: spese ricorrenti, notifiche di sforamento budget,
   internazionalizzazione se necessaria, multi-valuta, sync cloud — da priorizzare in
   base a feedback utenti reali una volta che i punti 1-8 sono completati (§9, §10, §11).
