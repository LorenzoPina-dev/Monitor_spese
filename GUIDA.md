# GUIDA — Avvio, Test, Build e Deploy di ExpenseApp

> Questa guida è operativa: contiene solo comandi, prerequisiti, percorsi e procedure.
> Per capire **come è fatta** l'app (architettura, contratti, servizi) vedi `README.md`.
> Per **criticità e sviluppi futuri** vedi `CriticitaENext.md`.

## Indice

1. [Prerequisiti](#1-prerequisiti)
2. [Ottenere il codice e aprire la solution](#2-ottenere-il-codice-e-aprire-la-solution)
3. [Avviare l'app in debug](#3-avviare-lapp-in-debug)
4. [Eseguire i test](#4-eseguire-i-test)
5. [Build in Release](#5-build-in-release)
6. [Deploy per piattaforma](#6-deploy-per-piattaforma)
7. [Pipeline CI/CD (stato attuale e come impostarla)](#7-pipeline-cicd-stato-attuale-e-come-impostarla)
8. [Gestione del database e della cifratura in fase di sviluppo](#8-gestione-del-database-e-della-cifratura-in-fase-di-sviluppo)
9. [Troubleshooting — problemi noti e già risolti](#9-troubleshooting--problemi-noti-e-già-risolti)
10. [Checklist pre-rilascio](#10-checklist-pre-rilascio)

---

## 1. Prerequisiti

| Componente | Versione richiesta | Note |
|---|---|---|
| .NET SDK | **10.0.302** (o successivo nella stessa major) | Verificare con `dotnet --version` |
| Workload MAUI | **10.0.20** o compatibile con l'SDK installato | `dotnet workload install maui` |
| Visual Studio 2022 | 17.9+ (consigliato per XAML designer / emulatori) | In alternativa: solo CLI `dotnet` + editor a piacere |
| Git | qualsiasi versione recente | |

Solo per build/debug della piattaforma Windows:
- Windows 10/11 con **Windows App SDK** disponibile (arriva con il workload MAUI per `net10.0-windows`).

Solo per build/debug Android:
- Android SDK + un emulatore o dispositivo con **API 24 (Android 7.0) o superiore** (`SupportedOSPlatformVersion` in `ExpenseApp.UI.csproj`).

Solo per build/debug iOS/MacCatalyst:
- **macOS con Xcode** installato (build iOS/MacCatalyst non è possibile da Windows/Linux); oppure Visual Studio con Pair to Mac configurato.
- `SupportedOSPlatformVersion` minimo: iOS/MacCatalyst **15.0**.

Installazione/allineamento dei workload:

```bash
dotnet workload update
dotnet workload install maui
dotnet workload list
```

> **Nota storica**: `Directory.Build.props` conteneva in precedenza un workaround che disattivava
> `CheckEolWorkloads` per poter compilare i TFM `net8.0-*` con un SDK 10.x più recente. Dopo la
> migrazione dell'intera solution a `net10.0-*` (coerente con SDK 10.0.302 e workload MAUI 10.0.20),
> il workaround non è più necessario ed è stato rimosso. Se si osservano errori `NETSDK1202`,
> verificare che SDK installato e TFM dei progetti appartengano alla stessa major version.

---

## 2. Ottenere il codice e aprire la solution

```bash
cd D:\github\Monitor_spese\ExpenseApp
dotnet restore ExpenseApp.sln
```

La solution (`ExpenseApp.sln`) contiene 7 progetti + una cartella "Solution Items":

| Progetto | Tipo | TFM |
|---|---|---|
| `ExpenseApp.Domain` | class library pura | `net10.0` |
| `ExpenseApp.Domain.Tests` | test xUnit | `net10.0` |
| `ExpenseApp.Infrastructure` | class library MAUI | `net10.0-android;ios;maccatalyst[;windows]` |
| `ExpenseApp.Application` | class library MAUI | come sopra |
| `ExpenseApp.Application.Tests` | test xUnit | `net10.0-windows10.0.19041.0` |
| `ExpenseApp.UI` | app MAUI (Exe) | `net10.0-android;ios;maccatalyst[;windows]` |
| `ExpenseApp.UI.Tests` | test xUnit | `net10.0-windows10.0.19041.0` |

Il target Windows (`net10.0-windows10.0.19041.0`) viene aggiunto alla lista `TargetFrameworks`
**solo se si compila su un host Windows** (condizione `$([MSBuild]::IsOSPlatform('windows'))` nei
vari `.csproj`): su macOS/Linux i progetti multi-target compilano solo per Android/iOS/MacCatalyst.

Aprire in Visual Studio: doppio click su `ExpenseApp.sln`, oppure da CLI:

```bash
start ExpenseApp.sln
```

---

## 3. Avviare l'app in debug

### Da Visual Studio (consigliato)
1. Impostare `ExpenseApp.UI` come progetto di avvio.
2. Scegliere il target di debug dal menu a tendina accanto al pulsante ▶ (es. "Windows Machine",
   un emulatore Android, o un simulatore iOS se su Mac).
3. Premere F5.

### Da CLI (Windows)

```bash
cd ExpenseApp.UI
dotnet build -t:Run -f net10.0-windows10.0.19041.0
```

### Da CLI (Android, con emulatore/dispositivo già avviato)

```bash
cd ExpenseApp.UI
dotnet build -t:Run -f net10.0-android
```

### Cosa succede al primo avvio

`MauiProgram.CreateMauiApp()` esegue, in ordine, la composition root descritta in dettaglio in
`README.md`:

1. Registra il provider nativo SQLite3 Multiple Ciphers (`SqlCipherInitializer.EnsureInitialized`).
2. Registra i servizi di Infrastructure, Application e Presentation nel container DI.
3. **Blocca sincrono** (`InitializeDatabase`) finché non ha:
   - recuperato/generato la passphrase SQLCipher da `SecureStorage` (Keychain/Keystore),
   - creato il file fisico del DB cifrato se non esiste (`EnsureCreated`),
   - applicato una migrazione manuale idempotente per la tabella `Budgets` (vedi §9),
   - seminato 6 categorie di default se il database è vuoto (Alimentari, Trasporti, Casa, Svago,
     Salute, Altro).

Il file del database si trova in `FileSystem.Current.AppDataDirectory` (sandbox dell'app, diverso
per ogni piattaforma), con nome `expenseapp.db3`. Non è ispezionabile con un normale visualizzatore
SQLite: è cifrato con SQLCipher (AES-256) — vedi §8.

---

## 4. Eseguire i test

La solution ha **4 categorie di test**, di complessità/velocità crescente:

| Progetto | Cosa copre | Velocità | Dipendenze |
|---|---|---|---|
| `ExpenseApp.Domain.Tests` | Regole di validazione delle entità (`Expense`, `Category`, `Budget`, `MonthlySummary`) | istantanea | nessuna (no DB, no I/O) |
| `ExpenseApp.Application.Tests/Services` | Logica applicativa (Services) contro un vero DB SQLite temporaneo | rapida | SQLite in-memory/file temp |
| `ExpenseApp.Application.Tests/Security` | Cifratura SQLCipher reale + recovery della passphrase | rapida | SQLite in-memory/file temp |
| `ExpenseApp.Application.Tests/Performance` e `/Scalability` | Tempi di risposta su dataset di 1.000–30.000 spese | più lenta (semina dati) | SQLite file temp |
| `ExpenseApp.UI.Tests` | ViewModel (MainViewModel, AddExpenseViewModel, AnalyticsViewModel) | rapida | SQLite file temp, host MAUI headless |

### Eseguire tutti i test

```bash
cd D:\github\Monitor_spese\ExpenseApp
dotnet test ExpenseApp.sln
```

> **Importante**: `ExpenseApp.Application.Tests` e `ExpenseApp.UI.Tests` targettizzano
> `net10.0-windows10.0.19041.0`: **richiedono un host Windows** con il workload MAUI per Windows
> installato. Su macOS/Linux, `dotnet test` su questi due progetti non troverà un TFM compatibile
> e va eseguito solo `ExpenseApp.Domain.Tests` (l'unico realmente cross-platform):
>
> ```bash
> dotnet test ExpenseApp.Domain.Tests/ExpenseApp.Domain.Tests.csproj
> ```

### Eseguire un singolo progetto di test

```bash
dotnet test ExpenseApp.Application.Tests/ExpenseApp.Application.Tests.csproj
```

### Eseguire una sola categoria (per cartella/trait)

```bash
# Solo i test di sicurezza/cifratura
dotnet test ExpenseApp.Application.Tests --filter "FullyQualifiedName~Security"

# Solo i test di performance (più lenti, seminano dataset da 30.000 righe)
dotnet test ExpenseApp.Application.Tests --filter "FullyQualifiedName~Performance"

# Solo i test di scalabilità (i più lenti: 3 dataset da 1k/10k/30k righe per Theory)
dotnet test ExpenseApp.Application.Tests --filter "FullyQualifiedName~Scalability"
```

### Con coverage (coverlet è già referenziato in tutti i progetti di test)

```bash
dotnet test ExpenseApp.sln --collect:"XPlat Code Coverage"
```

I risultati (`coverage.cobertura.xml`) vengono generati in
`**/TestResults/<guid>/coverage.cobertura.xml`. Per un report HTML leggibile:

```bash
dotnet tool install -g dotnet-reportgenerator-globaltool
reportgenerator -reports:"**/TestResults/**/coverage.cobertura.xml" -targetdir:"coveragereport" -reporttypes:Html
```

### Note sui test lenti

I test in `Performance/` e `Scalability/` **seminano realmente** migliaia/decine di migliaia di
righe in un DB SQLite temporaneo prima di ogni misurazione (vedi `TestDataGenerator.SeedAsync` e
`LargeDatasetFixture`). Su una macchina di sviluppo tipica l'intera suite di test richiede
qualche decina di secondi in più rispetto ai soli test funzionali. Le soglie di tempo asserite
sono deliberatamente più permissive (`CiSafeThresholdMs = 300ms`) di quelle di prodotto (50ms
richiesti su dispositivo reale), per assorbire l'overhead di una macchina CI/dev generica: se
falliscono ripetutamente, è un segnale reale di regressione delle performance, non solo rumore
di ambiente.

### Perché alcuni `.csproj` di test disattivano il bootstrap del Windows App SDK

`ExpenseApp.Application.Tests` e `ExpenseApp.UI.Tests` impostano:

```xml
<WindowsAppSdkBootstrapInitialize>false</WindowsAppSdkBootstrapInitialize>
<WindowsAppSdkDeploymentManagerInitialize>false</WindowsAppSdkDeploymentManagerInitialize>
```

Senza queste due proprietà, il test host (un eseguibile senza identità di pacchetto MSIX) va in
`COMException 0x80040154 (REGDB_E_CLASSNOTREG)` al primo tipo `Microsoft.Maui.Controls` toccato,
perché il Windows App SDK tenta di auto-inizializzare un bootstrapper pensato per app pacchettizzate.
Se in futuro si aggiungono nuovi progetti di test che referenziano `Microsoft.Maui.Controls`,
replicare le stesse due proprietà.

---

## 5. Build in Release

### Libreria/Domain (nessuna piattaforma specifica)

```bash
dotnet build ExpenseApp.Domain/ExpenseApp.Domain.csproj -c Release
```

### App completa, per singola piattaforma

```bash
# Windows
dotnet build ExpenseApp.UI/ExpenseApp.UI.csproj -c Release -f net10.0-windows10.0.19041.0

# Android
dotnet build ExpenseApp.UI/ExpenseApp.UI.csproj -c Release -f net10.0-android

# iOS (richiede macOS/Xcode o Mac remoto)
dotnet build ExpenseApp.UI/ExpenseApp.UI.csproj -c Release -f net10.0-ios

# MacCatalyst
dotnet build ExpenseApp.UI/ExpenseApp.UI.csproj -c Release -f net10.0-maccatalyst
```

### Intera solution

```bash
dotnet build ExpenseApp.sln -c Release
```

---

## 6. Deploy per piattaforma

> **Stato attuale**: `ApplicationId` è `com.expenseapp.tracker`, `ApplicationDisplayVersion` è
> `1.0`, `ApplicationVersion` è `1` (vedi `ExpenseApp.UI.csproj`). Le icone/splash screen sono
> **segnaposto** (`Resources/AppIcon/appicon.svg`, colore `#512BD4`, il viola di default del
> template `dotnet-maui`): **da sostituire con gli asset di brand reali prima di qualunque
> pubblicazione pubblica**. Non esiste ancora firma/certificati di produzione configurati
> (vedi `CriticitaENext.md` per l'elenco completo dei gap di rilascio).

### 6.1 Android — generare un APK/AAB firmato

```bash
cd ExpenseApp.UI

# APK per side-load / test diretto
dotnet publish -f net10.0-android -c Release \
  -p:AndroidPackageFormat=apk \
  -p:AndroidKeyStore=true \
  -p:AndroidSigningKeyStore=<percorso-keystore>.jks \
  -p:AndroidSigningKeyAlias=<alias> \
  -p:AndroidSigningKeyPass=<password-chiave> \
  -p:AndroidSigningStorePass=<password-keystore>

# AAB per pubblicazione su Google Play
dotnet publish -f net10.0-android -c Release \
  -p:AndroidPackageFormat=aab \
  -p:AndroidKeyStore=true \
  -p:AndroidSigningKeyStore=<percorso-keystore>.jks \
  -p:AndroidSigningKeyAlias=<alias> \
  -p:AndroidSigningKeyPass=<password-chiave> \
  -p:AndroidSigningStorePass=<password-keystore>
```

Se non si dispone ancora di un keystore di firma:

```bash
keytool -genkeypair -v -keystore expenseapp.jks -alias expenseapp \
  -keyalg RSA -keysize 2048 -validity 10000
```

L'output pubblicato si trova in `ExpenseApp.UI/bin/Release/net10.0-android/publish/`.

**Permessi dichiarati** (`Platforms/Android/AndroidManifest.xml`): solo `INTERNET`. Da notare che
l'app **non usa attualmente alcuna funzionalità di rete** (nessun servizio HTTP nel codice
esaminato): il permesso è probabilmente un residuo del template di progetto e andrebbe rimosso se
non si prevede alcuna sincronizzazione cloud (vedi `CriticitaENext.md`).

### 6.2 iOS — generare un archivio IPA

Richiede un Mac (o Mac in remoto) con Xcode, un Apple Developer Account, un certificato di
distribuzione e un provisioning profile validi.

```bash
dotnet publish -f net10.0-ios -c Release \
  -p:ArchiveOnBuild=true \
  -p:CodesignKey="<nome certificato distribuzione>" \
  -p:CodesignProvision="<nome provisioning profile>"
```

L'archivio `.ipa` viene generato in `ExpenseApp.UI/bin/Release/net10.0-ios/publish/`, pronto per
l'upload su App Store Connect (via Xcode Organizer o `xcrun altool`/Transporter).

### 6.3 MacCatalyst

```bash
dotnet publish -f net10.0-maccatalyst -c Release \
  -p:CreatePackage=true \
  -p:EnableCodeSigning=true \
  -p:CodesignKey="<nome certificato>"
```

### 6.4 Windows — pacchetto MSIX

```bash
dotnet publish -f net10.0-windows10.0.19041.0 -c Release \
  -p:WindowsPackageType=MSIX \
  -p:GenerateAppInstallerFile=true
```

Il file `Package.appxmanifest` (`Platforms/Windows/`) contiene ancora valori segnaposto
(`$placeholder$.png`, `PhoneProductId` a zero, `Publisher="CN=ExpenseApp"` non un vero certificato
di firma code-signing): **da completare prima di una distribuzione reale** (Microsoft Store o
side-load aziendale via MSIX).

> Nota architetturale: `WindowsAppSdkBootstrapInitialize` e
> `WindowsAppSdkDeploymentManagerInitialize` sono disattivati in `ExpenseApp.UI.csproj` **solo per
> il TFM Windows**, perché l'app viene distribuita pacchettizzata via MSIX (ha quindi già identità
> di pacchetto a runtime) e non dipende dal bootstrapper del Windows App SDK. Non toccare questi
> flag per build non pacchettizzate (side-load `.exe` "nudo"): senza identità di pacchetto,
> `Microsoft.Maui.Storage.SecureStorage` potrebbe non funzionare correttamente su Windows.

---

## 7. Pipeline CI/CD (stato attuale e come impostarla)

**Stato attuale: non esiste alcuna pipeline CI/CD configurata nel repository** (nessuna cartella
`.github/workflows`, nessun `azure-pipelines.yml`, nessun `Jenkinsfile`). Tutte le operazioni di
build/test/deploy descritte sopra sono, ad oggi, **esclusivamente manuali**. Questo è uno dei gap
più rilevanti elencati in `CriticitaENext.md`.

Di seguito una pipeline GitHub Actions di riferimento, pensata per essere copiata in
`.github/workflows/ci.yml` come punto di partenza (richiede un runner `windows-latest`, perché
`ExpenseApp.Application.Tests`/`ExpenseApp.UI.Tests` targettizzano `net10.0-windows`):

```yaml
name: CI

on:
  push:
    branches: [ main ]
  pull_request:
    branches: [ main ]

jobs:
  build-and-test:
    runs-on: windows-latest
    steps:
      - uses: actions/checkout@v4

      - name: Setup .NET
        uses: actions/setup-dotnet@v4
        with:
          dotnet-version: '10.0.x'

      - name: Install MAUI workload
        run: dotnet workload install maui

      - name: Restore
        run: dotnet restore ExpenseApp/ExpenseApp.sln

      - name: Build (Release)
        run: dotnet build ExpenseApp/ExpenseApp.sln -c Release --no-restore

      - name: Test
        run: dotnet test ExpenseApp/ExpenseApp.sln -c Release --no-build --collect:"XPlat Code Coverage"

      - name: Upload coverage
        uses: actions/upload-artifact@v4
        with:
          name: coverage
          path: '**/TestResults/**/coverage.cobertura.xml'
```

Estensioni naturali da aggiungere quando la pipeline verrà introdotta (vedi anche
`CriticitaENext.md`):
- Job separati per il publish Android/iOS/Windows, con secrets per keystore/certificati.
- Gate di qualità (fallire la build se la coverage scende sotto una soglia).
- Esecuzione condizionale dei test di `Scalability/` solo su push a `main` (sono i più lenti).
- Cache di `~/.nuget/packages` per velocizzare `restore`.

---

## 8. Gestione del database e della cifratura in fase di sviluppo

- Il database di produzione/debug (`expenseapp.db3`) è cifrato con **SQLCipher (AES-256)** tramite
  il provider **SQLite3 Multiple Ciphers** (`SQLitePCLRaw.bundle_e_sqlite3mc`).
- La chiave (passphrase a 256 bit, generata con un CSPRNG) è salvata in
  `Microsoft.Maui.Storage.SecureStorage` (Keychain su iOS, Keystore/EncryptedSharedPreferences su
  Android), **mai in chiaro su disco o nel codice**.
- **Non esiste, ad oggi, un modo supportato per ispezionare il database con un normale tool
  SQLite** (es. DB Browser for SQLite) senza conoscere la passphrase generata a runtime e senza
  selezionare esplicitamente lo schema di cifratura `cipher=sqlcipher&legacy=4` nell'URI di
  connessione (vedi `SqlCipherConnectionStringHelper` in
  `ExpenseApp.Infrastructure/Data/SqlCipherInitializer.cs`).
- Per debug locale è possibile:
  1. Aggiungere temporaneamente un breakpoint/log in `SecurityService.GetOrCreateDatabasePassphraseAsync`
     per leggere la passphrase generata.
  2. Aprire il file con un client compatibile SQLite3 Multiple Ciphers (non il DB Browser standard,
     che non supporta questo provider), specificando lo schema SQLCipher e la passphrase.
- **Non esistono migrazioni EF Core versionate**: lo schema viene creato con
  `context.Database.EnsureCreated()` al primo avvio. Una migrazione "manuale" idempotente
  (`EnsureBudgetsTableExists` in `MauiProgram.cs`) è stata aggiunta a mano per gli utenti che
  avevano già installato l'app prima dell'introduzione dell'entità `Budget`. **Qualunque nuova
  modifica allo schema futura richiederà lo stesso pattern manuale finché non si introduce un vero
  sistema di migrazioni** (vedi `CriticitaENext.md`).
- Per ripartire da un database pulito in fase di sviluppo, è sufficiente disinstallare l'app dal
  dispositivo/emulatore (rimuove sia il file fisico sia le voci in SecureStorage) oppure, su
  Windows, eliminare manualmente il file in
  `%LOCALAPPDATA%\Packages\<PackageId>\LocalState\expenseapp.db3` (percorso esatto dipendente dal
  packaging MSIX).

---

## 9. Troubleshooting — problemi noti e già risolti

Questa sezione documenta problemi reali incontrati durante lo sviluppo e il relativo fix, così
come annotato nei commenti del codice sorgente. Utile se si osservano di nuovo gli stessi sintomi
dopo un refactoring o un aggiornamento di pacchetti.

| Sintomo | Causa | Fix applicato (dove) |
|---|---|---|
| `cannot change into wal mode from within a transaction` su qualunque salvataggio | I `PRAGMA` (incl. `journal_mode=WAL`) venivano applicati incondizionatamente da `AppDbContext.SaveChangesAsync`, anche dentro una transazione esplicita già aperta | `EnsurePragmasAsync` va invocato **prima** di `BeginTransactionAsync` (vedi `ExpenseService`); `SaveChangesAsync` applica i pragma solo se `Database.CurrentTransaction is null` |
| `the native SQLite library 'e_sqlite3' doesn't support encryption` | `Microsoft.EntityFrameworkCore.Sqlite` (variante completa) porta con sé il bundle nativo "in chiaro" `SQLitePCLRaw.bundle_e_sqlite3`, in conflitto con `bundle_e_sqlite3mc` | Tutti i progetti usano `Microsoft.EntityFrameworkCore.Sqlite.Core` (non porta bundle nativi); il provider corretto viene registrato una sola volta da `SqlCipherInitializer.EnsureInitialized()` |
| `Invalid cast from 'System.String' to 'System.Guid'` navigando verso il form spesa | `[QueryProperty(nameof(ExpenseId), "Id")]` si affida a `Convert.ChangeType`, che non supporta `Guid`/`Guid?` | `AddExpenseViewModel` implementa `IQueryAttributable` con parsing esplicito (`Guid.TryParse`) |
| Il Picker categorie resta vuoto alla prima apertura di "Nuova spesa" | La navigazione avveniva senza alcun query parameter "Id": `OnExpenseIdChanged`/`ApplyQueryAttributes` non scattava mai | `MainViewModel.NavigateToAddExpenseAsync` passa esplicitamente `Id=Guid.Empty` |
| `CS0118: 'Application' è uno spazio dei nomi ma viene usato come tipo` | Il progetto Application Layer si chiama letteralmente `ExpenseApp.Application`, in collisione con `Microsoft.Maui.Controls.Application` | Qualificazione esplicita `Microsoft.Maui.Controls.Application` (in `App.xaml.cs`) o `Microsoft.Maui.Controls.Application.Current` (in `ViewModelBase.RunOnMainThreadAsync`) |
| "Impossibile aprire i grafici: Exception has been thrown by the target of an invocation." | Mancava la registrazione `UseLiveCharts()` in `MauiProgram`, oltre a `UseSkiaSharp()` | Aggiunta esplicita di `.UseLiveCharts()` nella catena di `MauiApp.CreateBuilder()` |
| `NU1605` (downgrade) o `CS0234` su `Microsoft.Maui.Storage`/`Microsoft.Maui.Controls` in progetti libreria | Da .NET 8 in poi `<UseMaui>true</UseMaui>` da solo non aggiunge più il riferimento a `Microsoft.Maui.Controls` in una class library | `PackageReference` esplicito a `Microsoft.Maui.Controls` versione **10.0.90** (non 10.0.20) in `Infrastructure`, `Application` e `UI` |
| `COMException 0x80040154 (REGDB_E_CLASSNOTREG)` nei test che toccano tipi MAUI su Windows | Il Windows App SDK auto-inizializza un bootstrapper/deployment manager pensato per app pacchettizzate; il test host non ha identità di pacchetto | `WindowsAppSdkBootstrapInitialize=false` e `WindowsAppSdkDeploymentManagerInitialize=false` in `ExpenseApp.UI.csproj` (per il solo TFM Windows) e in entrambi i `.csproj` di test Windows |
| `ObjectDisposedException` intermittente su `SQLitePCL.sqlite3` durante l'esecuzione parallela dei test | `SqliteConnection.ClearAllPools()` è globale al processo: chiudeva anche le connessioni di test in esecuzione concorrente in altre classi | `SqliteTestDatabase` possiede una propria `SqliteConnection` esplicita e usa `SqliteConnection.ClearPool(_connection)` (scoped), non `ClearAllPools()` |
| Perdita silenziosa e permanente dei dati storici in scenari di guasto di SecureStorage | Un'eccezione da `SecureStorage.GetAsync` veniva sempre interpretata come "nessuna chiave", generando una nuova passphrase che sovrascriveva quella con cui il DB esistente era cifrato | `SecurityService.TryGetPassphraseAsync` distingue "primo avvio genuino" (nessun file DB su disco) da "guasto reale" (file DB esistente): nel secondo caso propaga `SecureStorageUnavailableException` invece di generare una nuova chiave silenziosamente |
| Utenti con l'app installata prima dell'introduzione di `Budget` ricevono `no such table: Budgets` | `context.Database.EnsureCreated()` non fa nulla se il file DB esiste già, anche se lo schema è cambiato (nessuna gestione di migrazioni) | `MauiProgram.EnsureBudgetsTableExists` esegue `CREATE TABLE IF NOT EXISTS`/`CREATE UNIQUE INDEX IF NOT EXISTS` espliciti e idempotenti ad ogni avvio |
| App-crash totale su Android (`Android.Runtime.JavaProxyThrowable`) per eccezioni innocue nei comandi di navigazione | `IAsyncRelayCommand` generati da CommunityToolkit.Mvvm sono invocati "fire-and-forget" dal binding; un'eccezione non osservata risale come eccezione Java non gestita | Ogni comando di navigazione (`NavigateToAddExpenseAsync`, `NavigateToAnalyticsAsync`, `EditExpenseAsync`, `SaveAsync`, `CancelAsync`) ha ora un proprio `try/catch` che imposta `ErrorMessage` invece di propagare |
| `Duplicate file names: appicon` in build dei progetti di test | `ExpenseApp.UI.Tests` referenzia `ExpenseApp.UI` (SingleProject) e ne eredita gli item `MauiIcon`/`MauiImage`/ecc. oltre ai propri (inesistenti) | Target MSBuild `ClearInheritedMauiResourceItems` in `ExpenseApp.UI.Tests.csproj`, eseguito subito prima del Resizetizer |

---

## 10. Checklist pre-rilascio

Da eseguire prima di qualunque pubblicazione su store (checklist minima; vedi
`CriticitaENext.md` per la lista completa e ragionata dei gap):

- [ ] Sostituire icona/splash screen segnaposto (`Resources/AppIcon`, `Resources/Splash`) con gli
      asset di brand definitivi.
- [ ] Aggiungere i file font reali in `Resources/Fonts` (attualmente referenziati in
      `MauiProgram.ConfigureFonts` ma non presenti fisicamente nel progetto).
- [ ] Completare `Package.appxmanifest` (Windows) con publisher/certificato di firma reali.
- [ ] Valutare la rimozione del permesso Android `INTERNET` se non si introduce alcuna
      funzionalità di rete, oppure documentarne l'uso futuro previsto.
- [ ] Incrementare `ApplicationDisplayVersion`/`ApplicationVersion` secondo lo schema di
      versionamento scelto.
- [ ] Eseguire l'intera suite di test (`dotnet test ExpenseApp.sln`) su un host Windows pulito.
- [ ] Verificare manualmente, su almeno un dispositivo fisico per piattaforma target, il flusso
      completo: primo avvio → creazione spesa → modifica → eliminazione → grafici → (se
      implementata) import/export dati.
- [ ] Impostare una pipeline CI/CD (vedi §7) prima di affidarsi a rilasci manuali ripetuti.
