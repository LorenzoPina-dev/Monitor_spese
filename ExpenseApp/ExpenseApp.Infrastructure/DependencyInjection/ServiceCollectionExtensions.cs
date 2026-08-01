using ExpenseApp.Infrastructure.Data;
using ExpenseApp.Infrastructure.Security;
using Microsoft.Extensions.DependencyInjection;

namespace ExpenseApp.Infrastructure.DependencyInjection;

/// <summary>
/// Punto di ingresso unico per la registrazione di tutti i servizi dell'Infrastructure Layer.
/// Mantiene MauiProgram.cs (Fase 5) sottile e privo di dettagli implementativi: la Presentation
/// Layer conosce solo "AddExpenseAppInfrastructure", non i singoli servizi che la compongono.
/// </summary>
public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddExpenseAppInfrastructure(this IServiceCollection services)
    {
        // Deve avvenire prima di qualsiasi accesso al DB: registra il provider SQLCipher
        // presso SQLitePCLRaw. Idempotente, quindi sicuro anche se chiamato più volte
        // (es. in scenari di test che ricompongono il container).
        SqlCipherInitializer.EnsureInitialized();

        services.AddSingleton<ISecureStorageAdapter, MauiSecureStorageAdapter>();
        services.AddSingleton<ISecurityService, SecurityService>();
        services.AddSingleton<ISqliteConnectionFactory, SqliteConnectionFactory>();

        // Singleton: la factory stessa è stateless una volta inizializzata (mantiene solo
        // la connection string cifrata in cache); i DbContext che produce sono invece
        // sempre istanze nuove e short-lived, create on-demand da chi le usa.
        services.AddSingleton<IAppDbContextFactory, AppDbContextFactory>();

        return services;
    }
}
