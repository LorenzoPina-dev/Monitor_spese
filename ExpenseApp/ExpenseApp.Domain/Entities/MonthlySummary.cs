using ExpenseApp.Domain.Exceptions;

namespace ExpenseApp.Domain.Entities;

/// <summary>
/// Rappresenta il totale speso in una determinata categoria, in un determinato mese/anno.
/// Questa è una tabella di PRE-AGGREGAZIONE: viene mantenuta sincronizzata ad ogni scrittura
/// sulla tabella Expenses (stessa transazione DB), in modo che i grafici possano leggere
/// SOLO questa tabella, senza mai eseguire SUM/GROUP BY su 30.000+ righe a runtime.
///
/// Chiave naturale/composita: (Year, Month, CategoryId) — un solo record per ogni
/// combinazione mese/categoria. Configurata come chiave primaria composita in AppDbContext.
/// </summary>
public sealed class MonthlySummary
{
    public int Year { get; private set; }
    public int Month { get; private set; }
    public Guid CategoryId { get; private set; }
    public decimal TotalAmount { get; private set; }

    /// <summary>
    /// Numero di spese aggregate in questo bucket. Utile per invarianti (non può scendere
    /// sotto zero) e per diagnosi/debug, senza dover interrogare la tabella Expenses.
    /// </summary>
    public int ExpenseCount { get; private set; }

    private MonthlySummary(int year, int month, Guid categoryId, decimal totalAmount, int expenseCount)
    {
        Year = year;
        Month = month;
        CategoryId = categoryId;
        TotalAmount = totalAmount;
        ExpenseCount = expenseCount;
    }

    /// <summary>
    /// Costruttore privato senza parametri richiesto da EF Core per la materializzazione
    /// delle entità dal database. Non deve mai essere usato dal codice applicativo.
    /// </summary>
    private MonthlySummary()
    {
    }

    /// <summary>
    /// Crea un nuovo bucket di aggregazione mensile, tipicamente al primo inserimento
    /// di una spesa per una data combinazione (anno, mese, categoria).
    /// </summary>
    public static MonthlySummary CreateEmpty(int year, int month, Guid categoryId)
    {
        ValidateYear(year);
        ValidateMonth(month);
        ValidateCategoryId(categoryId);

        return new MonthlySummary(year, month, categoryId, totalAmount: 0m, expenseCount: 0);
    }

    /// <summary>
    /// Factory di ricostruzione da persistenza.
    /// </summary>
    public static MonthlySummary Reconstruct(int year, int month, Guid categoryId, decimal totalAmount, int expenseCount)
    {
        ValidateYear(year);
        ValidateMonth(month);
        ValidateCategoryId(categoryId);

        if (totalAmount < 0)
        {
            throw new DomainException("Il totale aggregato non può essere negativo.");
        }

        if (expenseCount < 0)
        {
            throw new DomainException("Il conteggio delle spese non può essere negativo.");
        }

        return new MonthlySummary(year, month, categoryId, totalAmount, expenseCount);
    }

    /// <summary>
    /// Incrementa il totale in seguito all'inserimento di una nuova spesa
    /// nel mese/categoria rappresentati da questo aggregato.
    /// Chiamato da ExpenseService all'interno della stessa transazione DB
    /// che inserisce la riga in Expenses.
    /// </summary>
    public void ApplyExpenseAdded(decimal amount)
    {
        if (amount <= 0)
        {
            throw new DomainException("L'importo da aggiungere all'aggregato deve essere positivo.");
        }

        TotalAmount += amount;
        ExpenseCount += 1;
    }

    /// <summary>
    /// Decrementa il totale in seguito alla rimozione (o riassegnazione) di una spesa
    /// da questo mese/categoria. Chiamato nella stessa transazione DB della DELETE/UPDATE.
    /// </summary>
    public void ApplyExpenseRemoved(decimal amount)
    {
        if (amount <= 0)
        {
            throw new DomainException("L'importo da rimuovere dall'aggregato deve essere positivo.");
        }

        if (ExpenseCount <= 0)
        {
            throw new DomainException(
                "Impossibile rimuovere una spesa da un aggregato che non contiene spese.");
        }

        // Clamp difensivo: evita che errori di arrotondamento in virgola mobile
        // portino il totale leggermente sotto zero.
        TotalAmount = TotalAmount - amount < 0 ? 0m : TotalAmount - amount;
        ExpenseCount -= 1;
    }

    /// <summary>
    /// Applica la differenza netta di importo quando una spesa esistente viene modificata
    /// ma resta nello stesso mese/categoria (evita una remove+add separata).
    /// </summary>
    public void ApplyAmountDelta(decimal delta)
    {
        var newTotal = TotalAmount + delta;
        if (newTotal < 0)
        {
            throw new DomainException("L'operazione produrrebbe un totale aggregato negativo.");
        }

        TotalAmount = newTotal;
    }

    private static void ValidateYear(int year)
    {
        if (year < 1900 || year > 3000)
        {
            throw new DomainException("Anno non valido per l'aggregato mensile.");
        }
    }

    private static void ValidateMonth(int month)
    {
        if (month is < 1 or > 12)
        {
            throw new DomainException("Il mese deve essere compreso tra 1 e 12.");
        }
    }

    private static void ValidateCategoryId(Guid categoryId)
    {
        if (categoryId == Guid.Empty)
        {
            throw new DomainException("L'aggregato mensile deve essere associato a una categoria valida.");
        }
    }
}
