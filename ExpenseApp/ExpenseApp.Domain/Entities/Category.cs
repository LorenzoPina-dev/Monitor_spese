using System.Text.RegularExpressions;
using ExpenseApp.Domain.Exceptions;

namespace ExpenseApp.Domain.Entities;

/// <summary>
/// Rappresenta una categoria di spesa (es. "Alimentari", "Trasporti").
/// Entità pura del Domain Layer: nessuna dipendenza da EF Core, MAUI o altri framework.
/// L'incapsulamento è garantito tramite costruttore privato + metodo factory statico,
/// così ogni istanza è sempre valida (invariante di dominio) fin dalla creazione.
/// </summary>
public sealed class Category
{
    // Regex per validare un colore esadecimale nel formato #RRGGBB o #AARRGGBB.
    private static readonly Regex HexColorPattern =
        new(@"^#([0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$", RegexOptions.Compiled);

    public Guid Id { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public string ColorHex { get; private set; } = string.Empty;
    public string IconName { get; private set; } = string.Empty;

    /// <summary>
    /// Costruttore privato parametrico: invocabile solo dal metodo factory Create,
    /// per garantire che ogni Category creata rispetti sempre gli invarianti di business.
    /// </summary>
    private Category(Guid id, string name, string colorHex, string iconName)
    {
        Id = id;
        Name = name;
        ColorHex = colorHex;
        IconName = iconName;
    }

    /// <summary>
    /// Costruttore privato senza parametri richiesto da EF Core per la materializzazione
    /// delle entità dal database (via reflection). Non deve mai essere usato dal codice applicativo.
    /// </summary>
    private Category()
    {
    }

    /// <summary>
    /// Factory method per la creazione di una nuova categoria valida.
    /// Centralizza tutte le regole di validazione in un unico punto.
    /// </summary>
    /// <exception cref="DomainException">Se uno dei parametri non rispetta le regole di business.</exception>
    public static Category Create(string name, string colorHex, string iconName)
    {
        ValidateName(name);
        ValidateColorHex(colorHex);
        ValidateIconName(iconName);

        return new Category(Guid.NewGuid(), name.Trim(), colorHex.Trim(), iconName.Trim());
    }

    /// <summary>
    /// Factory method di ricostruzione, utilizzato dal layer di Infrastructure/Application
    /// quando è necessario rimaterializzare una Category con un Id già esistente
    /// (es. import dati, test, o mapping esplicito da DTO in scenari controllati).
    /// </summary>
    public static Category Reconstruct(Guid id, string name, string colorHex, string iconName)
    {
        if (id == Guid.Empty)
        {
            throw new DomainException("L'Id della categoria non può essere Guid.Empty.");
        }

        ValidateName(name);
        ValidateColorHex(colorHex);
        ValidateIconName(iconName);

        return new Category(id, name, colorHex, iconName);
    }

    /// <summary>
    /// Rinomina la categoria, validando il nuovo nome.
    /// </summary>
    public void Rename(string newName)
    {
        ValidateName(newName);
        Name = newName.Trim();
    }

    /// <summary>
    /// Aggiorna il colore associato alla categoria (usato in grafici e UI).
    /// </summary>
    public void ChangeColor(string newColorHex)
    {
        ValidateColorHex(newColorHex);
        ColorHex = newColorHex.Trim();
    }

    /// <summary>
    /// Aggiorna l'icona associata alla categoria.
    /// </summary>
    public void ChangeIcon(string newIconName)
    {
        ValidateIconName(newIconName);
        IconName = newIconName.Trim();
    }

    private static void ValidateName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new DomainException("Il nome della categoria non può essere vuoto.");
        }

        if (name.Trim().Length > 60)
        {
            throw new DomainException("Il nome della categoria non può superare i 60 caratteri.");
        }
    }

    private static void ValidateColorHex(string colorHex)
    {
        if (string.IsNullOrWhiteSpace(colorHex) || !HexColorPattern.IsMatch(colorHex.Trim()))
        {
            throw new DomainException(
                "Il colore della categoria deve essere un valore esadecimale valido (es. #FF5733).");
        }
    }

    private static void ValidateIconName(string iconName)
    {
        if (string.IsNullOrWhiteSpace(iconName))
        {
            throw new DomainException("Il nome dell'icona non può essere vuoto.");
        }
    }
}
