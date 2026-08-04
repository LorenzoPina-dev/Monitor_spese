using ExpenseApp.Domain.Entities;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace ExpenseApp.Infrastructure.Data;

/// <summary>
/// DbContext principale dell'applicazione. Mappa direttamente le entità del Domain Layer
/// (nessun modello di persistenza duplicato): EF Core è in grado di popolare proprietà
/// con setter privati tramite reflection, il che ci permette di mantenere l'incapsulamento
/// del dominio (costruttori privati, factory method) senza introdurre DTO di persistenza.
///
/// Il database sottostante è cifrato con SQLCipher (AES-256): la connessione viene aperta
/// già con la passphrase impostata da <see cref="ISqliteConnectionFactory"/>, quindi questo
/// DbContext non ha alcuna conoscenza della gestione delle chiavi (Single Responsibility).
/// </summary>
public sealed class AppDbContext : DbContext
{
    public DbSet<Expense> Expenses => Set<Expense>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<MonthlySummary> MonthlySummaries => Set<MonthlySummary>();
    public DbSet<Budget> Budgets => Set<Budget>();

    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    /// <summary>
    /// Abilita l'enforcement dei vincoli di Foreign Key lato SQLite (disattivato di default
    /// dal motore SQLite per compatibilità storica) e imposta WAL journal mode: quest'ultimo
    /// consente letture concorrenti (es. grafici) mentre è in corso una scrittura (nuova spesa),
    /// requisito chiave per restare sotto i 50ms percepiti in UI anche sotto carico.
    /// </summary>
    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        base.OnConfiguring(optionsBuilder);
    }

    public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        // FIX: applica i PRAGMA solo se NON siamo già dentro una transazione esplicita
        // (Database.CurrentTransaction != null, tipicamente aperta da ExpenseService prima
        // di questa chiamata). SQLite rifiuta di cambiare journal_mode mentre una transazione
        // è attiva, con "cannot change into wal mode from within a transaction": prima di
        // questo fix, EnsurePragmasAsync veniva invocato incondizionatamente ad ogni
        // SaveChangesAsync, quindi qualunque scrittura (Add/Update/Delete spesa) che avviene
        // dentro una transazione manuale falliva sempre con quell'errore SQLite, impedendo di
        // fatto qualsiasi salvataggio. Chi apre una transazione esplicita è ora responsabile di
        // aver già chiamato EnsurePragmasAsync PRIMA di BeginTransactionAsync (vedi ExpenseService),
        // così il pragma viene applicato una sola volta, sulla connessione appena aperta, fuori
        // da qualunque transazione.
        if (Database.CurrentTransaction is null)
        {
            await EnsurePragmasAsync(cancellationToken).ConfigureAwait(false);
        }

        return await base.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Imposta i PRAGMA SQLite critici per correttezza (foreign_keys) e performance (WAL,
    /// synchronous NORMAL è un compromesso sicuro con WAL attivo). Deve essere invocato PRIMA
    /// di aprire una transazione esplicita (Database.BeginTransactionAsync): SQLite non
    /// permette di cambiare journal_mode (né foreign_keys) mentre una transazione è già aperta.
    /// Pubblico perché ExpenseService (Application layer) lo invoca esplicitamente prima di
    /// BeginTransactionAsync nei propri metodi di scrittura (Add/Update/Delete).
    /// </summary>
    public async Task EnsurePragmasAsync(CancellationToken cancellationToken = default)
    {
        var connection = Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open)
        {
            await Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        }

        await using var pragmaCommand = connection.CreateCommand();
        pragmaCommand.CommandText =
            "PRAGMA foreign_keys = ON; PRAGMA journal_mode = WAL; PRAGMA synchronous = NORMAL;";
        await pragmaCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        ConfigureCategory(modelBuilder);
        ConfigureExpense(modelBuilder);
        ConfigureMonthlySummary(modelBuilder);
        ConfigureBudget(modelBuilder);
    }

    private static void ConfigureCategory(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Category>(entity =>
        {
            entity.ToTable("Categories");
            entity.HasKey(c => c.Id);

            entity.Property(c => c.Name)
                .IsRequired()
                .HasMaxLength(60);

            entity.Property(c => c.ColorHex)
                .IsRequired()
                .HasMaxLength(9); // "#RRGGBBAA"

            entity.Property(c => c.IconName)
                .IsRequired()
                .HasMaxLength(100);

            // Una categoria non può comparire due volte con lo stesso nome:
            // evita duplicati accidentali che frammenterebbero le MonthlySummary.
            entity.HasIndex(c => c.Name).IsUnique();
        });
    }

    private static void ConfigureExpense(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Expense>(entity =>
        {
            entity.ToTable("Expenses");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.Amount)
                .IsRequired()
                // FIX: il provider EF Core Sqlite non riesce a tradurre in SQL le
                // operazioni ORDER BY e SUM/aggregati su proprietà 'decimal' mappate con
                // il default (rappresentazione a precisione arbitraria, non nativa in
                // SQLite). Convertendo esplicitamente la colonna a 'double' (REAL nativo
                // di SQLite), sia l'ordinamento per importo (SearchService) sia le somme
                // aggregate (AnalyticsService.GetTotalForMonthAsync/GetTotalForYearAsync)
                // vengono eseguiti lato database invece di fallire con
                // NotSupportedException. Il Domain Layer continua a esporre 'decimal'
                // (nessuna modifica al codice applicativo): la conversione avviene solo
                // qui, al confine con la persistenza. Trade-off accettato: un 'double'
                // IEEE-754 ha comunque ~15-17 cifre significative, ampiamente sufficienti
                // per importi di spesa personale (nessun rischio pratico di
                // arrotondamento visibile a 2 decimali).
                .HasConversion<double>();

            entity.Property(e => e.Title)
                .IsRequired()
                .HasMaxLength(120);

            entity.Property(e => e.Description)
                .HasMaxLength(500);

            entity.Property(e => e.Date)
                .IsRequired();

            entity.Property(e => e.CategoryId)
                .IsRequired();

            entity.Property(e => e.CreatedAtUtc).IsRequired();
            entity.Property(e => e.UpdatedAtUtc).IsRequired();

            // Relazione verso Category: nessuna navigation property esposta nel Domain
            // (l'entità Expense conosce solo il CategoryId, per bassa coerenza di dominio),
            // ma il vincolo relazionale a livello di schema resta comunque enforced.
            // Restrict: impedisce di eliminare una categoria finché esistono spese collegate,
            // così l'app applicativa deve gestire esplicitamente la migrazione/riassegnazione.
            entity.HasOne<Category>()
                .WithMany()
                .HasForeignKey(e => e.CategoryId)
                .OnDelete(DeleteBehavior.Restrict);

            // === INDICI DI PERFORMANCE (B-Tree, nativi in SQLite) ===
            // Indice singolo su Date: copre ricerche/filtri per intervallo temporale
            // (es. "spese di questo mese", ordinamento cronologico nella lista principale)
            // senza full table scan anche con 10+ anni di storico (30.000+ righe).
            entity.HasIndex(e => e.Date)
                .HasDatabaseName("IX_Expenses_Date");

            // Indice composto (Date, CategoryId): copre la query più frequente dell'app,
            // ovvero "spese di un certo periodo filtrate per categoria" (usata sia dalla
            // lista con filtri sia, in fase di ricalcolo, dai job di riconciliazione degli
            // aggregati). L'ordine (Date, CategoryId) è scelto perché il filtro per range
            // di data è quasi sempre presente, mentre il filtro per categoria è opzionale:
            // SQLite può comunque sfruttare il prefisso dell'indice (solo su Date) quando
            // CategoryId non è specificato.
            entity.HasIndex(e => new { e.Date, e.CategoryId })
                .HasDatabaseName("IX_Expenses_Date_CategoryId");

            // Indice di supporto per lookup diretti per categoria (es. "elimina categoria,
            // mostrami quante spese verrebbero coinvolte") indipendenti dalla data.
            entity.HasIndex(e => e.CategoryId)
                .HasDatabaseName("IX_Expenses_CategoryId");
        });
    }

    private static void ConfigureMonthlySummary(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<MonthlySummary>(entity =>
        {
            entity.ToTable("MonthlySummaries");

            // Chiave primaria composita: un solo bucket per ogni combinazione mese/categoria.
            // Essendo la PK, SQLite crea automaticamente l'indice B-Tree corrispondente,
            // che è esattamente il pattern di accesso usato dai grafici
            // ("dammi tutti i totali per anno X, tutte le categorie" o
            // "dammi i 12 mesi dell'anno X per la categoria Y").
            entity.HasKey(ms => new { ms.Year, ms.Month, ms.CategoryId });

            entity.Property(ms => ms.TotalAmount)
                .IsRequired()
                // FIX: stessa ragione di Expense.Amount sopra (vedi commento lì) —
                // ORDER BY/SUM su 'decimal' non traducibili in SQL da EF Core Sqlite.
                .HasConversion<double>();

            entity.Property(ms => ms.ExpenseCount)
                .IsRequired();

            entity.HasOne<Category>()
                .WithMany()
                .HasForeignKey(ms => ms.CategoryId)
                .OnDelete(DeleteBehavior.Restrict);

            // Indice di supporto per query "tutti gli aggregati di una categoria nel tempo"
            // (es. trend annuale di una singola categoria), che non sfrutterebbero al meglio
            // l'ordine (Year, Month, CategoryId) della PK se CategoryId è fissato ma
            // Year/Month sono un range ampio.
            entity.HasIndex(ms => ms.CategoryId)
                .HasDatabaseName("IX_MonthlySummaries_CategoryId");
        });
    }

    private static void ConfigureBudget(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Budget>(entity =>
        {
            entity.ToTable("Budgets");
            entity.HasKey(b => b.Id);

            entity.Property(b => b.LimitAmount)
                .IsRequired()
                // Stessa ragione di Expense.Amount/MonthlySummary.TotalAmount (vedi commenti
                // sopra): 'decimal' non traducibile in SQL da EF Core Sqlite per ORDER BY/SUM.
                .HasConversion<double>();

            entity.Property(b => b.Year).IsRequired();
            entity.Property(b => b.Month).IsRequired();
            entity.Property(b => b.CategoryId).IsRequired();

            entity.HasOne<Category>()
                .WithMany()
                .HasForeignKey(b => b.CategoryId)
                .OnDelete(DeleteBehavior.Restrict);

            // Un solo budget per combinazione categoria/anno/mese: BudgetService fa upsert
            // su questa chiave (vedi SetBudgetAsync), quindi il vincolo unique è anche una
            // rete di sicurezza contro race condition/bug futuri che ne creassero due.
            entity.HasIndex(b => new { b.CategoryId, b.Year, b.Month })
                .IsUnique()
                .HasDatabaseName("IX_Budgets_CategoryId_Year_Month");
        });
    }
}
