using System.Reflection;
using ExpenseApp.Infrastructure.Security;
using FluentAssertions;
using Xunit;

namespace ExpenseApp.Application.Tests.Security;

/// <summary>
/// Verifica le proprietà crittografiche della generazione della passphrase in
/// SecurityService (dimensione della chiave, unicità/entropia), tramite reflection sul
/// metodo privato GenerateSecurePassphrase: l'API pubblica (GetOrCreateDatabasePassphraseAsync)
/// non è testabile in un host di unit test perché dipende da Microsoft.Maui.Storage.SecureStorage,
/// disponibile solo in un'app MAUI realmente in esecuzione su un dispositivo/emulatore.
/// La reflection su un dettaglio privato è un compromesso pragmatico accettabile qui perché
/// l'oggetto sotto test è un algoritmo di generazione chiave, non un comportamento di business:
/// vogliamo la garanzia crittografica, indipendentemente da come viene invocata.
/// </summary>
public sealed class SecurityServiceCryptoTests
{
    private static readonly MethodInfo GeneratePassphraseMethod = typeof(SecurityService)
        .GetMethod("GenerateSecurePassphrase", BindingFlags.NonPublic | BindingFlags.Static)
        ?? throw new InvalidOperationException(
            "SecurityService.GenerateSecurePassphrase non trovato: il test va aggiornato se il metodo è stato rinominato.");

    private static string GeneratePassphrase() => (string)GeneratePassphraseMethod.Invoke(null, null)!;

    [Fact]
    public void GeneratedPassphrase_DecodesToExactly256Bits()
    {
        var passphrase = GeneratePassphrase();

        var keyBytes = Convert.FromBase64String(passphrase);

        // 32 byte * 8 = 256 bit: dimensione di chiave raccomandata per SQLCipher/AES-256,
        // come esplicitamente richiesto dai requisiti di sicurezza del progetto.
        keyBytes.Should().HaveCount(32);
    }

    [Fact]
    public void GeneratedPassphrases_AreUniqueAcrossManyInvocations()
    {
        const int sampleSize = 1000;
        var passphrases = Enumerable.Range(0, sampleSize)
            .Select(_ => GeneratePassphrase())
            .ToList();

        // Con un CSPRNG a 256 bit di entropia, la probabilità di collisione su 1.000
        // campioni è astronomicamente vicina a zero (paradosso del compleanno su uno
        // spazio di 2^256): un duplicato indicherebbe un generatore non casuale/difettoso.
        passphrases.Distinct().Should().HaveCount(sampleSize);
    }

    [Fact]
    public void GeneratedPassphrase_HasHighByteLevelEntropy()
    {
        // Controllo euristico "anti generatore banale": su una chiave di 32 byte
        // realmente casuale è estremamente improbabile che più della metà dei byte
        // siano ripetuti o che la chiave sia tutta zeri/costante.
        var passphrase = GeneratePassphrase();
        var keyBytes = Convert.FromBase64String(passphrase);

        var distinctByteValues = keyBytes.Distinct().Count();

        distinctByteValues.Should().BeGreaterThan(keyBytes.Length / 2);
        keyBytes.Should().Contain(b => b != 0, "una chiave interamente a zero indicherebbe un CSPRNG non funzionante");
    }
}
