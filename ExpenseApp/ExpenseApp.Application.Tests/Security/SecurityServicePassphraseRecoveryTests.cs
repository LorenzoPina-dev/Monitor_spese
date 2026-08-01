using ExpenseApp.Infrastructure.Security;
using FluentAssertions;
using Xunit;

namespace ExpenseApp.Application.Tests.Security;

/// <summary>
/// Verifica il fix descritto in TESTING.md §2.3: un fallimento di lettura da
/// SecureStorage non deve più tradursi automaticamente in una nuova passphrase generata
/// e persistita in silenzio quando un file di database già esistente si trova su disco
/// (rischio di perdita permanente dello storico dell'utente).
///
/// Usa il costruttore interno di SecurityService (abilitato per questo assembly tramite
/// InternalsVisibleTo nel .csproj di ExpenseApp.Infrastructure) per iniettare sia un
/// ISecureStorageAdapter finto sia un controllo "il DB esiste già?" finto, evitando così
/// la dipendenza da Microsoft.Maui.Storage (SecureStorage/FileSystem), non disponibile
/// in un host XUnit headless.
/// </summary>
public sealed class SecurityServicePassphraseRecoveryTests
{
    [Fact]
    public async Task GetOrCreateDatabasePassphraseAsync_WhenStorageThrows_AndDatabaseFileAlreadyExists_ThrowsInsteadOfSilentlyOverwriting()
    {
        var storage = new ThrowingSecureStorageAdapter();
        var sut = new SecurityService(storage, databaseFileAlreadyExists: () => true);

        var act = async () => await sut.GetOrCreateDatabasePassphraseAsync();

        await act.Should().ThrowAsync<SecureStorageUnavailableException>();

        // L'invariante che conta davvero: nessuna nuova chiave deve MAI essere scritta
        // sopra quella (potenzialmente) esistente in questa situazione.
        storage.SetWasCalled.Should().BeFalse();
    }

    [Fact]
    public async Task GetOrCreateDatabasePassphraseAsync_WhenStorageThrows_ButNoDatabaseFileExists_TreatsItAsFirstLaunch()
    {
        // Nessun file di database su disco: un fallimento di SecureStorage in questo
        // scenario è indistinguibile da un genuino primo avvio, quindi generare una
        // nuova chiave resta l'unico comportamento sicuro E utile.
        var storage = new ThrowingSecureStorageAdapter();
        var sut = new SecurityService(storage, databaseFileAlreadyExists: () => false);

        var passphrase = await sut.GetOrCreateDatabasePassphraseAsync();

        passphrase.Should().NotBeNullOrWhiteSpace();
        storage.SetWasCalled.Should().BeTrue();
    }

    [Fact]
    public async Task GetOrCreateDatabasePassphraseAsync_WhenKeyAlreadyExists_ReturnsItWithoutRegeneratingOrThrowing()
    {
        var storage = new InMemorySecureStorageAdapter();
        await storage.SetAsync(SecurityService.PassphraseStorageKey, "chiave-esistente-in-secure-storage");
        var sut = new SecurityService(storage, databaseFileAlreadyExists: () => true);

        var passphrase = await sut.GetOrCreateDatabasePassphraseAsync();

        passphrase.Should().Be("chiave-esistente-in-secure-storage");
    }

    [Fact]
    public async Task RegenerateDatabasePassphraseAsync_AlwaysOverwritesExplicitly_RegardlessOfDatabaseFileExistence()
    {
        // A differenza di GetOrCreateDatabasePassphraseAsync, qui la sovrascrittura è
        // sempre intenzionale e richiesta esplicitamente dal chiamante (es. rotazione
        // chiavi con un PRAGMA rekey a corredo): non deve quindi essere bloccata dalla
        // stessa protezione "file già esistente" introdotta dal fix.
        var storage = new InMemorySecureStorageAdapter();
        await storage.SetAsync(SecurityService.PassphraseStorageKey, "chiave-vecchia");
        var sut = new SecurityService(storage, databaseFileAlreadyExists: () => true);

        var newPassphrase = await sut.RegenerateDatabasePassphraseAsync();

        newPassphrase.Should().NotBe("chiave-vecchia");
        storage.SetWasCalled.Should().BeTrue();
    }

    private sealed class ThrowingSecureStorageAdapter : ISecureStorageAdapter
    {
        public bool SetWasCalled { get; private set; }

        public Task<string?> GetAsync(string key) =>
            throw new InvalidOperationException("Guasto simulato del Keystore/Keychain.");

        public Task SetAsync(string key, string value)
        {
            SetWasCalled = true;
            return Task.CompletedTask;
        }

        public bool Remove(string key) => true;
    }

    private sealed class InMemorySecureStorageAdapter : ISecureStorageAdapter
    {
        private readonly Dictionary<string, string> _store = new();

        public bool SetWasCalled { get; private set; }

        public Task<string?> GetAsync(string key) =>
            Task.FromResult(_store.TryGetValue(key, out var value) ? value : null);

        public Task SetAsync(string key, string value)
        {
            SetWasCalled = true;
            _store[key] = value;
            return Task.CompletedTask;
        }

        public bool Remove(string key) => _store.Remove(key);
    }
}
