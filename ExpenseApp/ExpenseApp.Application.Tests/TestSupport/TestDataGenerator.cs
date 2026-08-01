using ExpenseApp.Domain.Entities;
using ExpenseApp.Infrastructure.Data;

namespace ExpenseApp.Application.Tests.TestSupport;

/// <summary>
/// Genera dataset realistici per i test di performance/scalabilità: N spese distribuite
/// su un intervallo di anni, ripartite su un set fisso di categorie, con le relative
/// MonthlySummary pre-calcolate e inserite in blocco.
///
/// Usa INSERT diretti via EF Core (AddRange + SaveChanges a blocchi, con ChangeTracker.Clear()
/// periodico) invece di passare da IExpenseService.AddExpenseAsync: seminare 30.000+ righe
/// tramite 30.000 transazioni singole richiederebbe minuti, mentre qui l'obiettivo è
/// misurare la VELOCITÀ DI LETTURA dei Services, non la velocità di scrittura una spesa
/// alla volta (quella è coperta, su scala ridotta, dai test funzionali di ExpenseService).
/// </summary>
public static class TestDataGenerator
{
    public static List<Category> BuildCategories(int count = 8)
    {
        var palette = new[] { "#4CAF50", "#2196F3", "#FF9800", "#9C27B0", "#F44336", "#607D8B", "#00BCD4", "#8BC34A" };
        var categories = new List<Category>(count);

        for (var i = 0; i < count; i++)
        {
            categories.Add(Category.Create($"Categoria {i + 1}", palette[i % palette.Length], "tag"));
        }

        return categories;
    }

    /// <summary>
    /// Semina <paramref name="totalExpenses"/> spese distribuite uniformemente tra oggi e
    /// <paramref name="yearsBack"/> anni fa, più le MonthlySummary corrispondenti,
    /// esattamente come farebbe l'app dopo anni di utilizzo reale.
    /// </summary>
    public static async Task SeedAsync(
        IAppDbContextFactory factory,
        IReadOnlyList<Category> categories,
        int totalExpenses,
        int yearsBack,
        int seed = 42)
    {
        var random = new Random(seed);
        var today = DateTime.Today;
        var startDate = today.AddYears(-yearsBack);
        var totalDays = Math.Max(1, (today - startDate).Days);

        await using (var setupContext = factory.CreateDbContext())
        {
            setupContext.Categories.AddRange(categories);
            await setupContext.SaveChangesAsync();
        }

        var summaries = new Dictionary<(int Year, int Month, Guid CategoryId), MonthlySummary>();
        const int batchSize = 2000;

        await using var context = factory.CreateDbContext();
        var buffer = new List<Expense>(batchSize);

        for (var i = 0; i < totalExpenses; i++)
        {
            var date = startDate.AddDays(random.Next(0, totalDays + 1));
            var category = categories[random.Next(categories.Count)];
            var amount = Math.Round((decimal)(random.NextDouble() * 490 + 10), 2);

            var expense = Expense.Create(amount, $"Spesa di test #{i}", null, date, category.Id);
            buffer.Add(expense);

            var key = (date.Year, date.Month, category.Id);
            if (!summaries.TryGetValue(key, out var summary))
            {
                summary = MonthlySummary.CreateEmpty(date.Year, date.Month, category.Id);
                summaries[key] = summary;
            }

            summary.ApplyExpenseAdded(amount);

            if (buffer.Count >= batchSize)
            {
                context.Expenses.AddRange(buffer);
                await context.SaveChangesAsync();
                buffer.Clear();
                context.ChangeTracker.Clear();
            }
        }

        if (buffer.Count > 0)
        {
            context.Expenses.AddRange(buffer);
            await context.SaveChangesAsync();
            context.ChangeTracker.Clear();
        }

        context.MonthlySummaries.AddRange(summaries.Values);
        await context.SaveChangesAsync();
    }
}
