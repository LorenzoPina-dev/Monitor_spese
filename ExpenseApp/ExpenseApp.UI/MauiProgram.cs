using ExpenseApp.Application.DependencyInjection;
using ExpenseApp.Domain.Entities;
using ExpenseApp.Infrastructure.Data;
using ExpenseApp.Infrastructure.DependencyInjection;
using ExpenseApp.Infrastructure.Security;
using ExpenseApp.UI.ViewModels;
using ExpenseApp.UI.Views;
using LiveChartsCore.SkiaSharpView.Maui;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SkiaSharp.Views.Maui.Controls.Hosting;

namespace ExpenseApp.UI;

/// <summary>
/// Composition root dell'applicazione: unico punto in cui tutti e 4 i layer della Clean
/// Architecture vengono "assemblati" tramite IoC container. Nessun layer sottostante
/// (Domain/Infrastructure/Application) conosce MauiProgram o gli altri layer superiori:
/// la dipendenza è sempre a senso unico, dal basso verso l'alto
/// (Domain ← Infrastructure ← Application ← UI), qui composta esplicitamente.
/// </summary>
public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();

        builder
            .UseMauiApp<App>()
            // Registra il gestore SkiaSharp, requisito di LiveCharts2 per il rendering di
            // CartesianChart/PieChart in XAML (vedi ExpenseApp.UI.csproj per la versione
            // del pacchetto). Il metodo storico UseLiveCharts() non esiste in questa API:
            // la registrazione ufficiale è UseSkiaSharp() (senza argomenti) da
            // SkiaSharp.Views.Maui.Controls.Hosting; l'overload con un bool apparteneva solo
            // al namespace legacy .Controls.Compatibility, ormai deprecato.
            .UseSkiaSharp()
            // FIX: il commento sopra era ERRATO — UseLiveCharts() esiste eccome (namespace
            // LiveChartsCore.SkiaSharpView.Maui) e la documentazione ufficiale di LiveCharts2
            // per MAUI richiede di registrare ENTRAMBI gli handler: UseSkiaSharp() (il canvas
            // SkiaSharp di base) E UseLiveCharts() (mapper di default, tema, motore di misura
            // dei grafici). Senza quest'ultimo, il costruttore di CartesianChart/PieChart
            // fallisce a runtime non appena la pagina viene istanziata: l'eccezione risale
            // incapsulata come TargetInvocationException dal parser XAML fino a
            // MainViewModel.NavigateToAnalyticsAsync, comparendo come "Impossibile aprire i
            // grafici: Exception has been thrown by the target of an invocation." — un
            // messaggio generico che nasconde la vera causa (mancata registrazione).
            .UseLiveCharts()
            // NOTA: OpenSans-*.ttf sono i font di default del template dotnet-maui.
            // Aggiungere i relativi file in Resources/Fonts prima della build finale
            // (non fanno parte della logica architetturale di questo esercizio).
            .ConfigureFonts(fonts =>
            {
                fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
                fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
            });

#if DEBUG
        builder.Logging.AddDebug();
#endif

        // === FASE 2: Infrastructure Layer ===
        // Registra ISecurityService, ISqliteConnectionFactory, IAppDbContextFactory.
        // Inizializza anche, in modo idempotente, il provider SQLCipher presso SQLitePCLRaw
        // (SqlCipherInitializer.EnsureInitialized), PRIMA di qualsiasi apertura di connessione.
        builder.Services.AddExpenseAppInfrastructure();

        // === FASE 3: Application Layer ===
        // Registra IExpenseService, IAnalyticsService, ISearchService, ICategoryService.
        builder.Services.AddExpenseAppApplication();

        // === FASE 4: Presentation Layer ===
        RegisterPresentation(builder.Services);

        var app = builder.Build();

        // Inizializzazione sincrona e bloccante della connessione cifrata al DB: deve
        // completarsi PRIMA che l'app mostri la prima pagina, altrimenti il primo
        // IExpenseService.GetExpensesPagedAsync fallirebbe con InvalidOperationException
        // (vedi commento XML su AppDbContextFactory.CreateDbContext). Recupera/genera la
        // passphrase da SecureStorage (operazione I/O nativa, tipicamente < 100ms) e crea
        // il file fisico del database se è il primo avvio dell'app.
        InitializeDatabase(app.Services);

        return app;
    }

    /// <summary>
    /// Registra Shell, Views e ViewModel. Le pagine "di dettaglio/form" (AddExpensePage)
    /// sono Transient: ogni navigazione crea un'istanza pulita, fondamentale perché lo
    /// stesso form serve sia per "Nuova spesa" che per "Modifica spesa" (vedi
    /// AddExpenseViewModel.OnExpenseIdChanged). MainPage e AnalyticsPage sono invece
    /// Singleton: un solo stato "vivo" per l'intera sessione dell'app, coerente con il
    /// fatto di essere le uniche due destinazioni raggiungibili dalla navigazione principale.
    /// </summary>
    private static void RegisterPresentation(IServiceCollection services)
    {
        services.AddSingleton<AppShell>();

        services.AddSingleton<MainPage>();
        services.AddSingleton<MainViewModel>();

        services.AddSingleton<AnalyticsPage>();
        services.AddSingleton<AnalyticsViewModel>();

        services.AddTransient<AddExpensePage>();
        services.AddTransient<AddExpenseViewModel>();
    }

    private static void InitializeDatabase(IServiceProvider services)
    {
        var dbContextFactory = services.GetRequiredService<IAppDbContextFactory>();

        // .GetAwaiter().GetResult() è accettabile qui SOLO perché CreateMauiApp() è
        // invocato dal codice di bootstrap nativo di ciascuna piattaforma (MainActivity,
        // AppDelegate, ecc.) prima che qualunque Page/ViewModel possa essere costruito:
        // non esiste ancora un ciclo di messaggi UI da bloccare, quindi nessun rischio
        // di deadlock da sincronizzazione sul thread UI (diversamente da un ".Result"
        // invocato da un Command all'interno di una pagina già visibile).
        try
        {
            dbContextFactory.InitializeAsync().GetAwaiter().GetResult();
        }
        catch (SecureStorageUnavailableException ex)
        {
            // FIX applicato a seguito di TESTING.md §2.3: SecurityService non genera più
            // automaticamente una nuova passphrase quando SecureStorage risulta illeggibile
            // E un file di database già esistente è presente su disco (avrebbe reso lo
            // storico dell'utente permanentemente illeggibile in modo silenzioso). Qui ci
            // limitiamo a fermare esplicitamente l'avvio con un errore diagnosticabile:
            // una UI di errore dedicata (con opzione di nuovo tentativo, o un reset
            // esplicito e consapevole confermato dall'utente) è il passo naturale
            // successivo, volutamente fuori dallo scope di questo bootstrap.
            throw new InvalidOperationException(
                "Impossibile avviare l'app: la chiave di cifratura del database non è " +
                "accessibile e un database esistente è stato trovato su disco. " +
                "Vedi ISecurityService.GetOrCreateDatabasePassphraseAsync e TESTING.md §2.3.", ex);
        }

        using var context = dbContextFactory.CreateDbContext();

        // EnsureCreated applica lo schema definito in AppDbContext.OnModelCreating
        // (tabelle, indici, PK composita) al primo avvio. In un'app di produzione con
        // schema destinato a evolvere nel tempo, questa chiamata verrebbe sostituita da
        // context.Database.Migrate() con migrazioni EF Core versionate; per lo scope di
        // questo esercizio, dove lo schema è definito una tantum, EnsureCreated resta la
        // scelta più semplice e diretta.
        context.Database.EnsureCreated();

        // FIX: EnsureCreated() non fa NULLA se il file del database esiste già (non
        // controlla se lo schema è "aggiornato" rispetto al modello corrente: nessuna
        // gestione delle migrazioni in questo progetto, vedi commento sopra). Chi aveva
        // già installato l'app PRIMA dell'introduzione dell'entità Budget si ritroverebbe
        // quindi senza la tabella "Budgets", con un'eccezione SQLite ("no such table")
        // al primo utilizzo del Bullet Graph budget. La chiamata seguente è idempotente
        // (IF NOT EXISTS) e ricrea lo schema esatto già definito in
        // AppDbContext.ConfigureBudget, sia per i DB nuovi (dove sarà un no-op, la tabella
        // esiste già grazie a EnsureCreated) sia per quelli preesistenti.
        EnsureBudgetsTableExists(context);

        // Crea la tabella virtuale FTS5 (tokenizer trigram) + trigger di sincronizzazione usati
        // da SearchService per il filtro testuale su Titolo/Descrizione, ed esegue il backfill
        // dello storico gia' presente al primo avvio dopo l'aggiornamento a questa versione
        // (vedi ExpensesFtsSchemaInitializer). Stessa motivazione di EnsureBudgetsTableExists
        // sopra: EnsureCreated() da solo non tocca lo schema di un DB gia' esistente.
        //
        // NON DEVE MAI far crashare l'avvio dell'app: a differenza delle altre chiamate qui
        // sopra (schema "core", indispensabile per qualunque funzionalita'), FTS5/il tokenizer
        // trigram dipendono dalla libreria SQLite NATIVA della piattaforma corrente (vedi
        // commento XML su ExpensesFtsSchemaInitializer) e potrebbero non essere disponibili
        // su tutte le combinazioni piattaforma/versione. Se questa chiamata fallisce, la
        // ricerca testuale restera' rotta (SearchService.BuildTextFilteredQuery fallira' a sua
        // volta al primo utilizzo, ma quell'errore e' gia' intercettato dai try/catch dei
        // ViewModel, mostrando un banner invece di un crash) — un degrado accettabile, MOLTO
        // meglio di un'app che non si apre piu' per nessuno finche' il problema non e' risolto.
        try
        {
            ExpensesFtsSchemaInitializer.EnsureCreatedAsync(context).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(
                $"[ExpenseApp] Impossibile inizializzare l'indice di ricerca FTS5 (tokenizer trigram): {ex}. " +
                "La ricerca testuale potrebbe non funzionare, il resto dell'app resta operativo.");
        }

        SeedDefaultCategoriesIfEmpty(context);
    }

    private static void EnsureBudgetsTableExists(AppDbContext context)
    {
        context.Database.ExecuteSqlRaw(
            """
            CREATE TABLE IF NOT EXISTS "Budgets" (
                "Id" TEXT NOT NULL CONSTRAINT "PK_Budgets" PRIMARY KEY,
                "CategoryId" TEXT NOT NULL,
                "Year" INTEGER NOT NULL,
                "Month" INTEGER NOT NULL,
                "LimitAmount" REAL NOT NULL,
                CONSTRAINT "FK_Budgets_Categories_CategoryId" FOREIGN KEY ("CategoryId") REFERENCES "Categories" ("Id") ON DELETE RESTRICT
            );
            """);

        context.Database.ExecuteSqlRaw(
            """
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_Budgets_CategoryId_Year_Month"
                ON "Budgets" ("CategoryId", "Year", "Month");
            """);
    }

    /// <summary>
    /// Popola un set minimo di categorie di uso comune al primissimo avvio, così l'utente
    /// non si trova un Picker vuoto in AddExpensePage. Idempotente: non inserisce nulla
    /// se esiste già almeno una categoria (avvii successivi, o dati importati).
    /// </summary>
    private static void SeedDefaultCategoriesIfEmpty(AppDbContext context)
    {
        if (context.Categories.Any())
        {
            return;
        }

        context.Categories.AddRange(
            Category.Create("Alimentari", "#4CAF50", "cart"),
            Category.Create("Trasporti", "#2196F3", "car"),
            Category.Create("Casa", "#FF9800", "home"),
            Category.Create("Svago", "#9C27B0", "movie"),
            Category.Create("Salute", "#F44336", "heart"),
            Category.Create("Altro", "#607D8B", "dots"));

        context.SaveChanges();
    }
}
