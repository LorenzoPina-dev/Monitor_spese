using ExpenseApp.Domain.Exceptions;

namespace ExpenseApp.Domain.Entities;

/// <summary>
/// Rappresenta una singola spesa registrata dall'utente.
/// Entità aggregate-root del dominio: ogni modifica passa da metodi espliciti
/// che garantiscono la validità dello stato (niente setter pubblici).
/// </summary>
public sealed class Expense
{
    // Limite di business: non ha senso registrare importi irrealisticamente alti,
    // funge anche da guardia contro errori di digitazione (es. troppi zeri).
    private const decimal MaxAmount = 1_000_000_000m;

    public Guid Id { get; private set; }
    public decimal Amount { get; private set; }
    public string Title { get; private set; } = string.Empty;
    public string? Description { get; private set; }
    public DateTime Date { get; private set; }
    public Guid CategoryId { get; private set; }

    /// <summary>
    /// Data di creazione del record, utile per audit e per eventuale ordinamento
    /// secondario in caso di più spese nello stesso timestamp.
    /// </summary>
    public DateTime CreatedAtUtc { get; private set; }

    /// <summary>
    /// Data ultima modifica, aggiornata automaticamente da ogni metodo di update.
    /// </summary>
    public DateTime UpdatedAtUtc { get; private set; }

    private Expense(
        Guid id,
        decimal amount,
        string title,
        string? description,
        DateTime date,
        Guid categoryId,
        DateTime createdAtUtc,
        DateTime updatedAtUtc)
    {
        Id = id;
        Amount = amount;
        Title = title;
        Description = description;
        Date = date;
        CategoryId = categoryId;
        CreatedAtUtc = createdAtUtc;
        UpdatedAtUtc = updatedAtUtc;
    }

    /// <summary>
    /// Costruttore privato senza parametri richiesto da EF Core per la materializzazione
    /// delle entità dal database. Non deve mai essere usato dal codice applicativo.
    /// </summary>
    private Expense()
    {
    }

    /// <summary>
    /// Factory method per la creazione di una nuova spesa.
    /// </summary>
    /// <exception cref="DomainException">Se uno dei parametri non rispetta le regole di business.</exception>
    public static Expense Create(
        decimal amount,
        string title,
        string? description,
        DateTime date,
        Guid categoryId)
    {
        ValidateAmount(amount);
        ValidateTitle(title);
        ValidateCategoryId(categoryId);

        var normalizedDate = NormalizeDate(date);
        var now = DateTime.UtcNow;

        return new Expense(
            Guid.NewGuid(),
            amount,
            title.Trim(),
            NormalizeDescription(description),
            normalizedDate,
            categoryId,
            createdAtUtc: now,
            updatedAtUtc: now);
    }

    /// <summary>
    /// Factory method di ricostruzione da persistenza (usato dal mapping Application/Infrastructure
    /// quando è necessario ripristinare un'entità con dati già esistenti, es. import o migrazioni).
    /// </summary>
    public static Expense Reconstruct(
        Guid id,
        decimal amount,
        string title,
        string? description,
        DateTime date,
        Guid categoryId,
        DateTime createdAtUtc,
        DateTime updatedAtUtc)
    {
        if (id == Guid.Empty)
        {
            throw new DomainException("L'Id della spesa non può essere Guid.Empty.");
        }

        ValidateAmount(amount);
        ValidateTitle(title);
        ValidateCategoryId(categoryId);

        return new Expense(
            id,
            amount,
            title,
            description,
            date,
            categoryId,
            createdAtUtc,
            updatedAtUtc);
    }

    /// <summary>
    /// Aggiorna l'importo della spesa. Il chiamante (ExpenseService) è responsabile
    /// di propagare la differenza (delta) alla MonthlySummary corrispondente, in transazione.
    /// </summary>
    public void UpdateAmount(decimal newAmount)
    {
        ValidateAmount(newAmount);
        Amount = newAmount;
        Touch();
    }

    public void UpdateTitle(string newTitle)
    {
        ValidateTitle(newTitle);
        Title = newTitle.Trim();
        Touch();
    }

    public void UpdateDescription(string? newDescription)
    {
        Description = NormalizeDescription(newDescription);
        Touch();
    }

    /// <summary>
    /// Sposta la spesa a una nuova data. Se la data cambia mese/anno, il chiamante
    /// deve spostare il valore anche tra le MonthlySummary di origine e destinazione.
    /// </summary>
    public void UpdateDate(DateTime newDate)
    {
        Date = NormalizeDate(newDate);
        Touch();
    }

    /// <summary>
    /// Riassegna la spesa a un'altra categoria. Il chiamante deve decrementare
    /// la MonthlySummary della categoria precedente e incrementare quella nuova.
    /// </summary>
    public void ReassignCategory(Guid newCategoryId)
    {
        ValidateCategoryId(newCategoryId);
        CategoryId = newCategoryId;
        Touch();
    }

    /// <summary>
    /// Applica in un colpo solo tutte le modifiche di una edit form,
    /// evitando multipli aggiornamenti di UpdatedAtUtc.
    /// </summary>
    public void ApplyChanges(
        decimal amount,
        string title,
        string? description,
        DateTime date,
        Guid categoryId)
    {
        ValidateAmount(amount);
        ValidateTitle(title);
        ValidateCategoryId(categoryId);

        Amount = amount;
        Title = title.Trim();
        Description = NormalizeDescription(description);
        Date = NormalizeDate(date);
        CategoryId = categoryId;
        Touch();
    }

    private void Touch() => UpdatedAtUtc = DateTime.UtcNow;

    private static void ValidateAmount(decimal amount)
    {
        if (amount <= 0)
        {
            throw new DomainException("L'importo della spesa deve essere maggiore di zero.");
        }

        if (amount > MaxAmount)
        {
            throw new DomainException($"L'importo della spesa non può superare {MaxAmount:N0}.");
        }
    }

    private static void ValidateTitle(string title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            throw new DomainException("Il titolo della spesa non può essere vuoto.");
        }

        if (title.Trim().Length > 120)
        {
            throw new DomainException("Il titolo della spesa non può superare i 120 caratteri.");
        }
    }

    private static void ValidateCategoryId(Guid categoryId)
    {
        if (categoryId == Guid.Empty)
        {
            throw new DomainException("La spesa deve essere associata a una categoria valida.");
        }
    }

    private static string? NormalizeDescription(string? description)
    {
        if (string.IsNullOrWhiteSpace(description))
        {
            return null;
        }

        var trimmed = description.Trim();
        if (trimmed.Length > 500)
        {
            throw new DomainException("La descrizione della spesa non può superare i 500 caratteri.");
        }

        return trimmed;
    }

    /// <summary>
    /// Tronca l'orario alla precisione del giorno per garantire coerenza negli aggregati
    /// mensili e nelle ricerche per intervallo di data (evita mismatch dovuti a componente Time).
    /// Se in futuro servirà l'orario esatto della spesa, sostituire con una normalizzazione
    /// meno aggressiva e aggiungere un campo separato "TransactionTime".
    /// </summary>
    private static DateTime NormalizeDate(DateTime date) => date.Date;
}
