namespace ExpenseApp.Infrastructure.Security;

/// <summary>
/// Sollevata quando <see cref="ISecurityService"/> non riesce a recuperare la passphrase
/// di cifratura da SecureStorage E un file di database già esistente è stato trovato su
/// disco. FIX applicato a seguito di TESTING.md §2.3: in questa situazione generare
/// automaticamente una nuova chiave renderebbe lo storico esistente permanentemente
/// illeggibile (SQLCipher non potrebbe più decifrare le pagine scritte con la chiave
/// precedente), quindi l'operazione viene interrotta in modo esplicito invece di
/// procedere silenziosamente con una nuova passphrase.
///
/// Il chiamante (tipicamente MauiProgram, in fase di bootstrap) è responsabile di
/// intercettare questa eccezione e presentare all'utente un percorso di recupero
/// esplicito (nuovo tentativo, oppure un reset consapevole e confermato), invece di
/// perdere l'accesso ai dati senza alcun avviso.
/// </summary>
public sealed class SecureStorageUnavailableException : Exception
{
    public SecureStorageUnavailableException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
