using ExpenseApp.Application.Interfaces;
using ExpenseApp.Application.Services;
using Microsoft.Extensions.DependencyInjection;

namespace ExpenseApp.Application.DependencyInjection;

/// <summary>
/// Punto di ingresso unico per la registrazione di tutti i servizi dell'Application Layer,
/// speculare a ServiceCollectionExtensions dell'Infrastructure Layer (Fase 2). MauiProgram.cs
/// (Fase 5) chiama entrambe le estensioni in sequenza, senza conoscere i singoli servizi.
/// </summary>
public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddExpenseAppApplication(this IServiceCollection services)
    {
        // Singleton: ogni Service è stateless (non mantiene alcun DbContext tra una
        // chiamata e l'altra), crea un AppDbContext short-lived per ogni singola
        // operazione tramite IAppDbContextFactory. È lo stesso motivo per cui
        // IAppDbContextFactory stesso è registrato come Singleton in Infrastructure.
        services.AddSingleton<IExpenseService, ExpenseService>();
        services.AddSingleton<IAnalyticsService, AnalyticsService>();
        services.AddSingleton<ISearchService, SearchService>();
        services.AddSingleton<ICategoryService, CategoryService>();
        services.AddSingleton<IBudgetService, BudgetService>();
        services.AddSingleton<IDataPortabilityService, DataPortabilityService>();

        return services;
    }
}
