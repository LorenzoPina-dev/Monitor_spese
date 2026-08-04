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
        int categoriesCreated = 0, categoriesUpdated = 0;
        int expensesCreated = 0, expensesUpdated = 0;
        int budgetsCreated = 0, budgetsUpdated = 0;

        await using var context = _dbContextFactory.CreateDbContext();

        // Import multi-tabella: deve essere tutto-o-niente (un file parzialmente importato,
        // con MonthlySummaries ricalcolate su spese solo in parte inserite, lascerebbe i
        // grafici in uno stato incoerente). Stessa ragione/pattern di ExpenseService.
        await context.EnsurePragmasAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            foreach (var dto in bundle.Categories)
            {
                var existing = await context.Categories
                    .FirstOrDefaultAsync(c => c.Id == dto.Id, cancellationToken)
                    .ConfigureAwait(false);

                try
                {
                    if (existing is null)
                    {
                        context.Categories.Add(Category.Reconstruct(dto.Id, dto.Name, dto.ColorHex, dto.IconName));
                        categoriesCreated++;
                    }
                    else
                    {
                        existing.Rename(dto.Name);
                        existing.ChangeColor(dto.ColorHex);
                        existing.ChangeIcon(dto.IconName);
                        categoriesUpdated++;
                    }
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
                var existing = await context.Budgets
                    .FirstOrDefaultAsync(b => b.Id == dto.Id, cancellationToken)
                    .ConfigureAwait(false);

                try
                {
                    if (existing is null)
                    {
                        context.Budgets.Add(Budget.Reconstruct(dto.Id, dto.CategoryId, dto.Year, dto.Month, dto.LimitAmount));
                        budgetsCreated++;
                    }
                    else
                    {
                        existing.UpdateLimit(dto.LimitAmount);
                        budgetsUpdated++;
                    }
                }
                catch (DomainException ex)
                {
                    warnings.Add($"Budget {dto.Year}/{dto.Month} scartato: {ex.Message}");
                }
            }

            foreach (var dto in bundle.Expenses)
            {
                var existing = await context.Expenses
                    .FirstOrDefaultAsync(e => e.Id == dto.Id, cancellationToken)
                    .ConfigureAwait(false);

                try
                {
                    if (existing is null)
                    {
                        context.Expenses.Add(Expense.Reconstruct(
                            dto.Id, dto.Amount, dto.Title, dto.Description, dto.Date, dto.CategoryId,
                            dto.CreatedAtUtc, dto.UpdatedAtUtc));
                        expensesCreated++;
                    }
                    else
                    {
                        existing.ApplyChanges(dto.Amount, dto.Title, dto.Description, dto.Date, dto.CategoryId);
                        expensesUpdated++;
                    }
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
            // metodo. Un vincolo unique violato (es. due categorie con lo stesso nome, una
            // già esistente e una nel file importato) è l'unico caso realistico che arriva
            // qui invece che nei cataloghi try/catch per-record sopra.
            return Result.Failure<ImportSummaryDto>($"Import annullato: {ex.Message}");
        }

        return Result.Success(new ImportSummaryDto(
            categoriesCreated, categoriesUpdated,
            expensesCreated, expensesUpdated,
            budgetsCreated, budgetsUpdated,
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
            var categories = await context.Categories.ToListAsync(cancellationToken).ConfigureAwait(false);
            var categoryByName = categories.ToDictionary(c => c.Name, c => c, StringComparer.OrdinalIgnoreCase);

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
