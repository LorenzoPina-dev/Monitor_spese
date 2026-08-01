using System.Security.Cryptography;
using ExpenseApp.Infrastructure.Data;
using Microsoft.Maui.Storage;

namespace ExpenseApp.Infrastructure.Security;

/// <summary>
/// Astrazione minima sopra <see cref="Microsoft.Maui.Storage.SecureStorage"/>. Esiste
/// esclusivamente per rendere <see cref="SecurityService"/> testabile con
/// un'implementazione finta in un host XUnit headless: SecureStorage.Default richiede
/// un'app MAUI realmente in esecuzione su dispositivo/emulatore e non è invocabile da
/// un progetto di test .NET puro. In produzione viene sempre registrata
/// <see cref="MauiSecureStorageAdapter"/> tramite DI (vedi ServiceCollectionExtensions).
/// </summary>
public interface ISecureStorageAdapter
{
    Task<string?> GetAsync(string key);
    Task SetAsync(string key, string value);
    bool Remove(string key);
}

/// <inheritdoc />
public sealed class MauiSecureStorageAdapter : ISecureStorageAdapter
{
    public Task<string?> GetAsync(string key) => SecureStorage.Default.GetAsync(key);
    public Task SetAsync(string key, string value) => SecureStorage.Default.SetAsync(key, value);
    public bool Remove(string key) => SecureStorage.Default.Remove(key);
}

/// <summary>
/// Astrazione del servizio di sicurezza responsabile della gestione della chiave
/// di cifratura del database SQLCipher. Definita qui (Infrastructure) e non in
/// Application perché la generazione/gestione della chiave è un dettaglio
/// implementativo strettamente legato all'hardware/OS (Keychain iOS, Keystore Android),
/// non una regola di business.
/// </summary>
public interface ISecurityService
{
    /// <summary>
    /// Restituisce la passphrase usata per cifrare il database SQLCipher.
    /// Se non esiste ancora (primo avvio dell'app), ne genera una nuova
    /// crittograficamente sicura a 256 bit e la persiste in SecureStorage.
    /// </summary>
    /// <exception cref="SecureStorageUnavailableException">
    /// Sollevata se SecureStorage non è leggibile E un file di database già esistente
    /// è stato trovato su disco: vedi il commento XML sulla classe per i dettagli.
    /// </exception>
    Task<string> GetOrCreateDatabasePassphraseAsync();

    /// <summary>
    /// Rigenera la passphrase del database. Da usare SOLO in combinazione con una
    /// re-cifratura del DB esistente (PRAGMA rekey), altrimenti il DB attuale
    /// diventa illeggibile. Esposto per scenari avanzati (reset applicativo, rotazione chiavi).
    /// A differenza di <see cref="GetOrCreateDatabasePassphraseAsync"/>, qui la
    /// sovrascrittura è sempre intenzionale ed esplicitamente richiesta dal chiamante:
    /// non è quindi soggetta alla stessa protezione "file già esistente".
    /// </summary>
    Task<string> RegenerateDatabasePassphraseAsync();

    /// <summary>
    /// Elimina la passphrase da SecureStorage. Usato in fase di logout/reset totale
    /// dell'applicazione, quando anche il file del database viene eliminato.
    /// </summary>
    void ClearDatabasePassphrase();
}

/// <summary>
/// Implementazione basata su <see cref="ISecureStorageAdapter"/> (che, in produzione, si
/// appoggia su iOS al Keychain e su Android al Keystore/EncryptedSharedPreferences): la
/// chiave AES-256 non risiede mai in chiaro su disco né nel codice sorgente.
/// </summary>
public sealed class SecurityService : ISecurityService
{
    // Chiave logica sotto cui la passphrase viene salvata in SecureStorage.
    // Internal (anziché private) per permettere ai test in ExpenseApp.Application.Tests
    // di seminare/verificare direttamente lo stesso storage key (vedi InternalsVisibleTo
    // nel .csproj di questo progetto).
    internal const string PassphraseStorageKey = "expenseapp_sqlcipher_passphrase_v1";

    // 256 bit = 32 byte, dimensione raccomandata per le chiavi SQLCipher (AES-256).
    private const int KeySizeInBytes = 32;

    // Un semaforo asincrono evita race condition se GetOrCreateDatabasePassphraseAsync
    // viene invocato in parallelo da più componenti durante l'avvio dell'app
    // (es. AppDbContext factory + un health-check di boot in un altro servizio).
    private static readonly SemaphoreSlim InitializationLock = new(1, 1);

    private readonly ISecureStorageAdapter _secureStorage;
    private readonly Func<bool> _databaseFileAlreadyExists;

    public SecurityService(ISecureStorageAdapter secureStorage)
        : this(secureStorage, () => File.Exists(DatabasePathProvider.GetDatabaseFilePath()))
    {
    }

    /// <summary>
    /// Costruttore "di test": consente di iniettare un controllo "esiste già un file di
    /// database su disco?" senza dipendere da Microsoft.Maui.Storage.FileSystem, non
    /// disponibile in un host XUnit headless. Non usare fuori dai test: in produzione la
    /// registrazione DI (ServiceCollectionExtensions.AddExpenseAppInfrastructure) usa
    /// sempre il costruttore pubblico sopra, con il controllo su file reale.
    /// </summary>
    internal SecurityService(ISecureStorageAdapter secureStorage, Func<bool> databaseFileAlreadyExists)
    {
        _secureStorage = secureStorage;
        _databaseFileAlreadyExists = databaseFileAlreadyExists;
    }

    public async Task<string> GetOrCreateDatabasePassphraseAsync()
    {
        // Fast path senza lock: se la chiave esiste già, evitiamo la sincronizzazione.
        var existing = await TryGetPassphraseAsync().ConfigureAwait(false);
        if (!string.IsNullOrEmpty(existing))
        {
            return existing;
        }

        await InitializationLock.WaitAsync().ConfigureAwait(false);
        try
        {
            // Doppio controllo: un'altra chiamata concorrente potrebbe aver già
            // creato la chiave mentre attendevamo il lock.
            existing = await TryGetPassphraseAsync().ConfigureAwait(false);
            if (!string.IsNullOrEmpty(existing))
            {
                return existing;
            }

            var newPassphrase = GenerateSecurePassphrase();
            await _secureStorage.SetAsync(PassphraseStorageKey, newPassphrase).ConfigureAwait(false);
            return newPassphrase;
        }
        finally
        {
            InitializationLock.Release();
        }
    }

    public async Task<string> RegenerateDatabasePassphraseAsync()
    {
        await InitializationLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var newPassphrase = GenerateSecurePassphrase();
            await _secureStorage.SetAsync(PassphraseStorageKey, newPassphrase).ConfigureAwait(false);
            return newPassphrase;
        }
        finally
        {
            InitializationLock.Release();
        }
    }

    public void ClearDatabasePassphrase() => _secureStorage.Remove(PassphraseStorageKey);

    /// <summary>
    /// FIX applicato a seguito di TESTING.md §2.3 ("bug reale"). Comportamento PRIMA del
    /// fix: qualunque eccezione da SecureStorage.GetAsync veniva interpretata come
    /// "nessuna chiave esiste ancora", causando la generazione silenziosa di una nuova
    /// passphrase che sovrascriveva quella precedente — anche in presenza di un database
    /// già cifrato con la vecchia chiave, rendendolo permanentemente illeggibile.
    ///
    /// Comportamento DOPO il fix: un fallimento di lettura viene trattato come "primo
    /// avvio genuino" SOLO SE non esiste ancora alcun file di database su disco. Se un
    /// file esiste già, la generazione automatica viene bloccata e si propaga
    /// <see cref="SecureStorageUnavailableException"/>, lasciando al chiamante (vedi
    /// MauiProgram.InitializeDatabase) la responsabilità di informare esplicitamente
    /// l'utente invece di perdere l'accesso ai dati senza alcun avviso.
    /// </summary>
    private async Task<string?> TryGetPassphraseAsync()
    {
        try
        {
            return await _secureStorage.GetAsync(PassphraseStorageKey).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            if (_databaseFileAlreadyExists())
            {
                throw new SecureStorageUnavailableException(
                    "Impossibile recuperare la chiave di cifratura del database da SecureStorage, " +
                    "ma un file di database già esistente è stato trovato su disco. Per evitare " +
                    "una perdita permanente dei dati storici, l'app non genera automaticamente " +
                    "una nuova chiave in questa situazione: verificare lo stato di " +
                    "SecureStorage/Keystore del dispositivo prima di riprovare.",
                    ex);
            }

            // Nessun database esistente sul disco: è ragionevole trattare questo come un
            // primo avvio genuino, in cui "chiave assente" è l'esito atteso e sicuro.
            return null;
        }
    }

    /// <summary>
    /// Genera 32 byte casuali con un CSPRNG (Cryptographically Secure PRNG) e li
    /// codifica in Base64: il risultato è la passphrase passata a SQLCipher tramite
    /// PRAGMA key, garantendo entropia piena a 256 bit.
    /// </summary>
    private static string GenerateSecurePassphrase()
    {
        Span<byte> keyBytes = stackalloc byte[KeySizeInBytes];
        RandomNumberGenerator.Fill(keyBytes);
        return Convert.ToBase64String(keyBytes);
    }
}
