using ExpenseApp.Application.Common;
using ExpenseApp.Application.DTOs;

namespace ExpenseApp.Application.Interfaces;

/// <summary>
/// Servizio applicativo per l'esportazione e l'importazione dei dati dell'utente.
/// Due formati, due scopi distinti:
/// - JSON: backup/ripristino COMPLETO e fedele (categorie, spese, budget, con i loro Id
///   originali), pensato per essere reimportato nella stessa app.
/// - CSV: solo le spese, in un formato leggibile/apribile in Excel o Fogli Google, pensato
///   per l'esportazione verso altri strumenti (le categorie sono riferite per nome, non
///   per Id, e l'import CSV le crea automaticamente se non esistono già).
/// </summary>
public interface IDataPortabilityService
{
    /// <summary>Serializza l'intero database applicativo (categorie, spese, budget) in JSON.</summary>
    Task<string> ExportToJsonAsync(CancellationToken cancellationToken = default);

    /// <summary>Serializza tutte le spese (con nome categoria risolto) in CSV.</summary>
    Task<string> ExportExpensesToCsvAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Importa un backup JSON precedentemente prodotto da <see cref="ExportToJsonAsync"/>.
    /// SOSTITUZIONE COMPLETA, non merge: cancella prima TUTTI i dati esistenti (categorie,
    /// spese, budget) e poi inserisce da zero il contenuto del file, in un'unica transazione
    /// (se l'import fallisce, il database resta invariato). Le MonthlySummaries vengono
    /// ricalcolate da zero al termine, così restano sempre coerenti con le spese risultanti
    /// dall'import.
    /// </summary>
    Task<Result<ImportSummaryDto>> ImportFromJsonAsync(string jsonContent, CancellationToken cancellationToken = default);

    /// <summary>
    /// Importa spese da un CSV con intestazione "Data,Titolo,Descrizione,Importo,Categoria"
    /// (stesso formato prodotto da <see cref="ExportExpensesToCsvAsync"/>). SOSTITUZIONE
    /// COMPLETA come <see cref="ImportFromJsonAsync"/>: cancella prima TUTTI i dati esistenti
    /// (categorie, spese, budget), poi importa da un DB vuoto. Le categorie citate per nome
    /// vengono create automaticamente.
    /// </summary>
    Task<Result<ImportSummaryDto>> ImportExpensesFromCsvAsync(string csvContent, CancellationToken cancellationToken = default);
}
