using System.Globalization;
using System.Text;
using System.Text.Json;
using ExpenseApp.Application.Common;
using ExpenseApp.Application.DTOs;
using ExpenseApp.Application.Interfaces;
using ExpenseApp.Domain.Entities;
using ExpenseApp.Domain.Exceptions;
using ExpenseApp.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace ExpenseApp.Application.Services;

/// <inheritdoc cref="IDataPortabilityService" />
public sealed class DataPortabilityService : IDataPortabilityService
{
    // Incrementare SOLO se il formato del bundle JSON cambia in modo non retrocompatibile
    // (es. rimozione di un campo esistente). Aggiungere un campo opzionale non richiede
    // un bump, essendo System.Text.Json tollerante ai campi mancanti in ingresso.
    private const int CurrentSchemaVersion = 1;

    private static readonly string[] CsvHeader = { "Data", "Titolo", "Descrizione", "Importo", "Categoria" };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly IAppDbContextFactory _dbContextFactory;

    public DataPortabilityService(IAppDbContextFactory dbContextFactory)
    {
        _dbContextFactory = dbContextFactory;
    }

    public async Task<string> ExportToJsonAsync(CancellationToken cancellationToken = default)
    {
        await using var context = _dbContextFactory.CreateDbContext();

        var categories = await context.Categories
            .AsNoTracking()
            .OrderBy(c => c.Name)
            .Select(c => new ExportedCategoryDto(c.Id, c.Name, c.ColorHex, c.IconName))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var expenses = await context.Expenses
            .AsNoTracking()
            .OrderBy(e => e.Date)
            .Select(e => new ExportedExpenseDto(
                e.Id, e.Amount, e.Title, e.Description, e.Date, e.CategoryId, e.CreatedAtUtc, e.UpdatedAtUtc))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var budgets = await context.Budgets
            .AsNoTracking()
            .OrderBy(b => b.Year).ThenBy(b => b.Month)
            .Select(b => new ExportedBudgetDto(b.Id, b.CategoryId, b.Year, b.Month, b.LimitAmount))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var bundle = new ExportBundleDto(CurrentSchemaVersion, DateTime.UtcNow, categories, expenses, budgets);

        return JsonSerializer.Serialize(bundle, JsonOptions);
    }

    public async Task<string> ExportExpensesToCsvAsync(CancellationToken cancellationToken = default)
    {
        await using var context = _dbContextFactory.CreateDbContext();

        var expenses = await context.Expenses
            .AsNoTracking()
            .OrderBy(e => e.Date)
            .Join(context.Categories.AsNoTracking(), e => e.CategoryId, c => c.Id, (e, c) => new { e, c.Name })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var sb = new StringBuilder();
        sb.AppendLine(string.Join(',', CsvHeader));

        foreach (var row in expenses)
        {
            sb.AppendLine(string.Join(',',
                CsvUtils.FormatDateInvariant(row.e.Date),
                CsvUtils.EscapeField(row.e.Title),
                CsvUtils.EscapeField(row.e.Description),
                CsvUtils.FormatDecimalInvariant(row.e.Amount),
                CsvUtils.EscapeField(row.Name)));
        }

        return sb.ToString();
    }

    public async Task<Result<ImportSummaryDto>> ImportFromJsonAsync(
        string jsonContent,
        CancellationToken cancellationToken = default)
    {
        ExportBundleDto? bundle;
        try
        {
            bundle = JsonSerializer.Deserialize<ExportBundleDto>(jsonContent, JsonOptions);
        }
        catch (JsonException ex)
        {
            return Result.Failure<ImportSummaryDto>($"File JSON non valido: {ex.Message}");
        }

        if (bundle is null)
        {
            return Result.Failure<ImportSummaryDto>("Il file JSON è vuoto o non valido.");
        }

        var warnings = new List<string>();
        int categoriesCreated = 0;
        int expensesCreated = 0;
        int budgetsCreated = 0;

        await using var context = _dbContextFactory.CreateDbContext();

        // Import = SOSTITUZIONE per Expenses/Budgets, MAI per le Categorie: cancella tutte
        // le spese e i budget esistenti e li reinserisce da zero dal file, ma non tocca MAI le
        // Categorie già presenti (crea solo quelle mancanti, vedi sotto). Prima di questo fix
        // si faceva upsert per Id su TUTTO, Categorie comprese (vedi git history): un file
        // esportato da un'altra installazione, o ri-generato dopo modifiche manuali, ha Id
        // diversi da quelli già presenti nel DB corrente, quindi l'upsert si limitava ad
        // AGGIUNGERE quei record accanto a quelli esistenti invece di sostituirli — da qui la
        // duplicazione osservata ad ogni reimport. Un fix successivo cancellava e ricreava
        // ANCHE le Categorie: risolveva la duplicazione ma introduceva un bug distinto (colori
        // personalizzati persi, categorie non referenziate nel file sparite). Le Categorie sono
        // quindi ora ESPLICITAMENTE fuori dal wipe. L'intera operazione resta tutto-o-niente
        // nella stessa transazione: se l'import fallisce a metà, il database torna esattamente
        // come prima della cancellazione grazie al rollback (nessun rischio di restare con
        // spese vuote per colpa di un file corrotto).
        await context.EnsurePragmasAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            await ClearExpensesAsync(context, cancellationToken).ConfigureAwait(false);
            await context.Budgets.ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);

            // Le Categorie NON vengono MAI cancellate né aggiornate dall'import: creiamo
            // SOLO quelle mancanti localmente (necessarie per la FK di Expenses/Budgets
            // importati), lasciando invariate nome/colore/icona di quelle già esistenti.
            // Prima di questo fix l'import cancellava e ricreava TUTTE le categorie da zero:
            // per l'import JSON questo di per sé non alterava i colori (il bundle porta con
            // sé ColorHex/IconName reali), ma faceva sparire eventuali categorie create DOPO
            // l'export (non presenti nel file) e, soprattutto, era la stessa identica logica
            // condivisa con l'import CSV (vedi ImportExpensesFromCsvAsync) che invece
            // ricreava le categorie con un colore segnaposto grigio fisso: comportamento non
            // voluto in nessuno dei due casi.
            var existingCategoryIds = await context.Categories
                .Select(c => c.Id)
                .ToHashSetAsync(cancellationToken)
                .ConfigureAwait(false);

            foreach (var dto in bundle.Categories)
            {
                if (existingCategoryIds.Contains(dto.Id))
                {
                    continue;
                }

                try
                {
                    context.Categories.Add(Category.Reconstruct(dto.Id, dto.Name, dto.ColorHex, dto.IconName));
                    categoriesCreated++;
                    existingCategoryIds.Add(dto.Id);
                }
                catch (DomainException ex)
                {
                    warnings.Add($"Categoria \"{dto.Name}\" scartata: {ex.Message}");
                }
            }

            // Le spese/i budget referenziano CategoryId: le categorie vanno salvate PRIMA,
            // altrimenti il vincolo FK (DeleteBehavior.Restrict) rifiuterebbe l'inserimento
            // di spese/budget che puntano a una categoria ancora non presente nel DB.
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            foreach (var dto in bundle.Budgets)
            {
                try
                {
                    context.Budgets.Add(Budget.Reconstruct(dto.Id, dto.CategoryId, dto.Year, dto.Month, dto.LimitAmount));
                    budgetsCreated++;
                }
                catch (DomainException ex)
                {
                    warnings.Add($"Budget {dto.Year}/{dto.Month} scartato: {ex.Message}");
                }
            }

            foreach (var dto in bundle.Expenses)
            {
                try
                {
                    context.Expenses.Add(Expense.Reconstruct(
                        dto.Id, dto.Amount, dto.Title, dto.Description, dto.Date, dto.CategoryId,
                        dto.CreatedAtUtc, dto.UpdatedAtUtc));
                    expensesCreated++;
                }
                catch (DomainException ex)
                {
                    warnings.Add($"Spesa \"{dto.Title}\" scartata: {ex.Message}");
                }
            }

            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            await RecomputeAllMonthlySummariesAsync(context, cancellationToken).ConfigureAwait(false);
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is DbUpdateException or DomainException)
        {
            // Rollback implicito: la transazione non viene mai committata e viene
            // annullata dal Dispose di "await using var transaction" al ritorno da questo
            // metodo. Un vincolo unique violato (es. due categorie con lo stesso nome nel
            // file importato) è l'unico caso realistico che arriva qui invece che nei
            // cataloghi try/catch per-record sopra.
            return Result.Failure<ImportSummaryDto>($"Import annullato: {ex.Message}");
        }

        return Result.Success(new ImportSummaryDto(
            categoriesCreated, 0,
            expensesCreated, 0,
            budgetsCreated, 0,
            warnings));
    }

    public async Task<Result<ImportSummaryDto>> ImportExpensesFromCsvAsync(
        string csvContent,
        CancellationToken cancellationToken = default)
    {
        var rows = CsvUtils.ParseRows(csvContent);
        if (rows.Count == 0)
        {
            return Result.Failure<ImportSummaryDto>("Il file CSV è vuoto.");
        }

        var warnings = new List<string>();
        var expensesCreated = 0;
        var categoriesCreated = 0;

        await using var context = _dbContextFactory.CreateDbContext();
        await context.EnsurePragmasAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            // SOLO le spese vengono sostituite (svuotate e reinserite dal file): le Categorie
            // non vengono MAI cancellate. Il dizionario sotto parte precaricato dalle categorie
            // già presenti nel DB (per nome, case-insensitive), così una riga CSV che cita una
            // categoria già esistente riusa quella reale (con il suo colore/icona veri) invece
            // di ricrearne una nuova col colore segnaposto grigio sotto — quel colore grigio
            // resta riservato SOLO alle categorie genuinamente nuove, mai viste prima.
            await ClearExpensesAsync(context, cancellationToken).ConfigureAwait(false);

            var categoryByName = await context.Categories
                .ToDictionaryAsync(c => c.Name, c => c, StringComparer.OrdinalIgnoreCase, cancellationToken)
                .ConfigureAwait(false);

            // Riga 0 = intestazione (Data,Titolo,Descrizione,Importo,Categoria): se il file
            // non ne ha una il primo record verrebbe scartato come "riga malformata" dal
            // parsing sottostante, quindi non serve un controllo esplicito sull'header.
            for (var i = 1; i < rows.Count; i++)
            {
                var row = rows[i];
                var rowNumber = i + 1; // 1-based, coerente con quanto l'utente vede in Excel.

                if (row.Count < 5)
                {
                    warnings.Add($"Riga {rowNumber}: numero di colonne insufficiente, scartata.");
                    continue;
                }

                if (!DateTime.TryParse(row[0], CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) &&
                    !DateTime.TryParse(row[0], CultureInfo.CurrentCulture, DateTimeStyles.None, out date))
                {
                    warnings.Add($"Riga {rowNumber}: data \"{row[0]}\" non valida, scartata.");
                    continue;
                }

                if (!decimal.TryParse(row[3], NumberStyles.Number, CultureInfo.InvariantCulture, out var amount))
                {
                    warnings.Add($"Riga {rowNumber}: importo \"{row[3]}\" non valido, scartata.");
                    continue;
                }

                var categoryName = row[4].Trim();
                if (!categoryByName.TryGetValue(categoryName, out var category))
                {
                    try
                    {
                        // Colore/icona segnaposto: l'utente può poi rifinirli dalla gestione
                        // categorie. Meglio creare automaticamente che scartare l'intera riga.
                        category = Category.Create(categoryName, "#9E9E9E", "tag");
                        context.Categories.Add(category);
                        categoryByName[categoryName] = category;
                        categoriesCreated++;
                    }
                    catch (DomainException ex)
                    {
                        warnings.Add($"Riga {rowNumber}: categoria \"{categoryName}\" non valida ({ex.Message}), riga scartata.");
                        continue;
                    }
                }

                try
                {
                    var expense = Expense.Create(
                        amount,
                        row[1],
                        string.IsNullOrWhiteSpace(row[2]) ? null : row[2],
                        date,
                        category.Id);
                    context.Expenses.Add(expense);
                    expensesCreated++;
                }
                catch (DomainException ex)
                {
                    warnings.Add($"Riga {rowNumber}: {ex.Message}, scartata.");
                }
            }

            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            await RecomputeAllMonthlySummariesAsync(context, cancellationToken).ConfigureAwait(false);
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException ex)
        {
            return Result.Failure<ImportSummaryDto>($"Import annullato: {ex.Message}");
        }

        return Result.Success(new ImportSummaryDto(
            categoriesCreated, 0,
            expensesCreated, 0,
            0, 0,
            warnings));
    }

    /// <summary>
    /// Cancella SOLO Expenses e MonthlySummaries (le uniche tabelle toccate da un import,
    /// in entrambi i formati JSON e CSV) prima di reinserire da zero il contenuto del file.
    /// Le Categorie NON vengono MAI cancellate qui (vedi commento nei due metodi Import*):
    /// nessun problema di ordine FK, perché cancellare le tabelle FIGLIE (Expenses,
    /// MonthlySummaries) non richiede mai di toccare la tabella PADRE (Categories) a cui fanno
    /// riferimento.
    ///
    /// Usa ExecuteDeleteAsync (bulk DELETE tradotto direttamente in SQL, senza passare dal
    /// change tracker né caricare le righe in memoria) per restare efficiente anche su
    /// dataset di grandi dimensioni. Ogni riga cancellata da Expenses fa comunque scattare,
    /// una per una, il trigger SQLite "AFTER DELETE" che tiene sincronizzata la tabella
    /// virtuale FTS5 Expenses_Fts (vedi ExpensesFtsSchemaInitializer): nessuna pulizia
    /// aggiuntiva della ricerca testuale è necessaria qui, SQLite se ne occupa da sé.
    /// </summary>
    private static async Task ClearExpensesAsync(AppDbContext context, CancellationToken cancellationToken)
    {
        await context.Expenses.ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        await context.MonthlySummaries.ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Ricostruisce da zero TUTTE le MonthlySummaries a partire dalla tabella Expenses,
    /// così restano sempre coerenti indipendentemente da quante spese sono state
    /// create/aggiornate durante l'import (evita di dover replicare, riga per riga, la
    /// logica incrementale già usata da ExpenseService per le scritture "normali"
    /// dall'interfaccia). Operazione O(n) sul totale delle spese: accettabile perché
    /// l'import è un'operazione rara e non un percorso critico per la latenza percepita.
    /// DEVE essere invocata DOPO aver salvato (SaveChangesAsync) le modifiche a Expenses,
    /// perché legge lo stato delle spese direttamente dal database.
    /// </summary>
    private static async Task RecomputeAllMonthlySummariesAsync(AppDbContext context, CancellationToken cancellationToken)
    {
        var existingSummaries = await context.MonthlySummaries.ToListAsync(cancellationToken).ConfigureAwait(false);
        context.MonthlySummaries.RemoveRange(existingSummaries);

        var buckets = await context.Expenses
            .AsNoTracking()
            .GroupBy(e => new { e.Date.Year, e.Date.Month, e.CategoryId })
            .Select(g => new { g.Key.Year, g.Key.Month, g.Key.CategoryId, Total = g.Sum(e => e.Amount), Count = g.Count() })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        foreach (var bucket in buckets)
        {
            context.MonthlySummaries.Add(
                MonthlySummary.Reconstruct(bucket.Year, bucket.Month, bucket.CategoryId, bucket.Total, bucket.Count));
        }
    }
}
