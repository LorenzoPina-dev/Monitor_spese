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
    /// Upsert per Id: le entità con un Id già presente nel database vengono aggiornate,
    /// le altre create ex-novo. Le MonthlySummaries vengono ricalcolate da zero al termine,
    /// così restano sempre coerenti con le spese risultanti dall'import.
    /// </summary>
    Task<Result<ImportSummaryDto>> ImportFromJsonAsync(string jsonContent, CancellationToken cancellationToken = default);

    /// <summary>
    /// Importa spese da un CSV con intestazione "Data,Titolo,Descrizione,Importo,Categoria"
    /// (stesso formato prodotto da <see cref="ExportExpensesToCsvAsync"/>). Le categorie
    /// citate per nome vengono create automaticamente se non esistono ancora. Le spese
    /// vengono sempre create come nuove (il CSV non trasporta un Id).
    /// </summary>
    Task<Result<ImportSummaryDto>> ImportExpensesFromCsvAsync(string csvContent, CancellationToken cancellationToken = default);
}
