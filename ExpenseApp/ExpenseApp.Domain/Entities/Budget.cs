using ExpenseApp.Domain.Exceptions;

namespace ExpenseApp.Domain.Entities;

/// <summary>
/// Rappresenta il limite di spesa che l'utente si è dato per una determinata categoria,
/// in un determinato mese/anno. Usato dal Bullet Graph (barra di avanzamento budget) in
/// AnalyticsPage: confrontando questo valore con MonthlySummary.TotalAmount della stessa
/// combinazione (Year, Month, CategoryId) si ottiene la percentuale di avanzamento.
///
/// A differenza di MonthlySummary (tabella di pre-aggregazione derivata, mai scritta
/// direttamente dall'utente), Budget è un dato che l'utente imposta esplicitamente:
/// ha quindi un proprio Id e un ciclo di vita CRUD indipendente (vedi IBudgetService).
/// </summary>
public sealed class Budget
{
    public Guid Id { get; private set; }
    public Guid CategoryId { get; private set; }
    public int Year { get; private set; }
    public int Month { get; private set; }
    public decimal LimitAmount { get; private set; }

    private Budget(Guid id, Guid categoryId, int year, int month, decimal limitAmount)
    {
        Id = id;
        CategoryId = categoryId;
        Year = year;
        Month = month;
        LimitAmount = limitAmount;
    }

    /// <summary>
    /// Costruttore privato senza parametri richiesto da EF Core per la materializzazione
    /// delle entità dal database. Non deve mai essere usato dal codice applicativo.
    /// </summary>
    private Budget()
    {
    }

    public static Budget Create(Guid categoryId, int year, int month, decimal limitAmount)
    {
        ValidateCategoryId(categoryId);
        ValidateYear(year);
        ValidateMonth(month);
        ValidateLimitAmount(limitAmount);

        return new Budget(Guid.NewGuid(), categoryId, year, month, limitAmount);
    }

    /// <summary>
    /// Factory di ricostruzione da persistenza (o import dati, vedi IDataPortabilityService).
    /// </summary>
    public static Budget Reconstruct(Guid id, Guid categoryId, int year, int month, decimal limitAmount)
    {
        if (id == Guid.Empty)
        {
            throw new DomainException("L'Id del budget non può essere Guid.Empty.");
        }

        ValidateCategoryId(categoryId);
        ValidateYear(year);
        ValidateMonth(month);
        ValidateLimitAmount(limitAmount);

        return new Budget(id, categoryId, year, month, limitAmount);
    }

    /// <summary>
    /// Aggiorna il limite di spesa impostato per questo mese/categoria (es. l'utente rivede
    /// il proprio budget mensile). Year/Month/CategoryId sono immutabili dopo la creazione:
    /// per "spostare" un budget su un altro mese/categoria se ne crea uno nuovo.
    /// </summary>
    public void UpdateLimit(decimal newLimitAmount)
    {
        ValidateLimitAmount(newLimitAmount);
        LimitAmount = newLimitAmount;
    }

    private static void ValidateCategoryId(Guid categoryId)
    {
        if (categoryId == Guid.Empty)
        {
            throw new DomainException("Il budget deve essere associato a una categoria valida.");
        }
    }

    private static void ValidateYear(int year)
    {
        if (year is < 1900 or > 3000)
        {
            throw new DomainException("Anno non valido per il budget.");
        }
    }

    private static void ValidateMonth(int month)
    {
        if (month is < 1 or > 12)
        {
            throw new DomainException("Il mese deve essere compreso tra 1 e 12.");
        }
    }

    private static void ValidateLimitAmount(decimal limitAmount)
    {
        if (limitAmount <= 0)
        {
            throw new DomainException("Il limite di budget deve essere maggiore di zero.");
        }
    }
}
