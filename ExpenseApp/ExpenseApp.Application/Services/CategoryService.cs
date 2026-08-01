using ExpenseApp.Application.Common;
using ExpenseApp.Application.DTOs;
using ExpenseApp.Application.Interfaces;
using ExpenseApp.Application.Mapping;
using ExpenseApp.Domain.Entities;
using ExpenseApp.Domain.Exceptions;
using ExpenseApp.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace ExpenseApp.Application.Services;

/// <inheritdoc cref="ICategoryService" />
public sealed class CategoryService : ICategoryService
{
    private readonly IAppDbContextFactory _dbContextFactory;

    public CategoryService(IAppDbContextFactory dbContextFactory)
    {
        _dbContextFactory = dbContextFactory;
    }

    public async Task<IReadOnlyList<CategoryDto>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await using var context = _dbContextFactory.CreateDbContext();

        // Le categorie sono poche decine al massimo: nessuna paginazione necessaria,
        // ma AsNoTracking resta comunque best practice per query di sola lettura.
        return await context.Categories
            .AsNoTracking()
            .OrderBy(c => c.Name)
            .Select(c => new CategoryDto(c.Id, c.Name, c.ColorHex, c.IconName))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<CategoryDto?> GetByIdAsync(Guid categoryId, CancellationToken cancellationToken = default)
    {
        await using var context = _dbContextFactory.CreateDbContext();

        var category = await context.Categories
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == categoryId, cancellationToken)
            .ConfigureAwait(false);

        return category?.ToDto();
    }

    public async Task<Result<CategoryDto>> CreateAsync(
        string name,
        string colorHex,
        string iconName,
        CancellationToken cancellationToken = default)
    {
        await using var context = _dbContextFactory.CreateDbContext();

        // Verifica applicativa preventiva del vincolo di unicità sul nome, per restituire
        // un errore leggibile invece di lasciar propagare l'eccezione SQLite del vincolo UNIQUE.
        var nameAlreadyExists = await context.Categories
            .AsNoTracking()
            .AnyAsync(c => c.Name == name.Trim(), cancellationToken)
            .ConfigureAwait(false);

        if (nameAlreadyExists)
        {
            return Result.Failure<CategoryDto>($"Esiste già una categoria chiamata \"{name.Trim()}\".");
        }

        Category category;
        try
        {
            category = Category.Create(name, colorHex, iconName);
        }
        catch (DomainException ex)
        {
            return Result.Failure<CategoryDto>(ex.Message);
        }

        context.Categories.Add(category);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return Result.Success(category.ToDto());
    }

    public async Task<Result<CategoryDto>> UpdateAsync(
        Guid categoryId,
        string name,
        string colorHex,
        string iconName,
        CancellationToken cancellationToken = default)
    {
        await using var context = _dbContextFactory.CreateDbContext();

        var category = await context.Categories
            .FirstOrDefaultAsync(c => c.Id == categoryId, cancellationToken)
            .ConfigureAwait(false);

        if (category is null)
        {
            return Result.Failure<CategoryDto>("Categoria non trovata.");
        }

        var nameTaken = await context.Categories
            .AsNoTracking()
            .AnyAsync(c => c.Id != categoryId && c.Name == name.Trim(), cancellationToken)
            .ConfigureAwait(false);

        if (nameTaken)
        {
            return Result.Failure<CategoryDto>($"Esiste già una categoria chiamata \"{name.Trim()}\".");
        }

        try
        {
            category.Rename(name);
            category.ChangeColor(colorHex);
            category.ChangeIcon(iconName);
        }
        catch (DomainException ex)
        {
            return Result.Failure<CategoryDto>(ex.Message);
        }

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return Result.Success(category.ToDto());
    }

    public async Task<Result> DeleteAsync(Guid categoryId, CancellationToken cancellationToken = default)
    {
        await using var context = _dbContextFactory.CreateDbContext();

        var category = await context.Categories
            .FirstOrDefaultAsync(c => c.Id == categoryId, cancellationToken)
            .ConfigureAwait(false);

        if (category is null)
        {
            return Result.Failure("Categoria non trovata.");
        }

        // Guardia applicativa esplicita: sfrutta IX_Expenses_CategoryId per un controllo
        // rapido, ed evita di far arrivare all'utente l'eccezione SQLite generata dal
        // vincolo FK (DeleteBehavior.Restrict) configurato in AppDbContext.
        var hasExpenses = await context.Expenses
            .AsNoTracking()
            .AnyAsync(e => e.CategoryId == categoryId, cancellationToken)
            .ConfigureAwait(false);

        if (hasExpenses)
        {
            return Result.Failure(
                "Impossibile eliminare la categoria: esistono spese collegate. " +
                "Riassegna prima le spese a un'altra categoria.");
        }

        // Rimuove anche eventuali bucket MonthlySummary orfani rimasti a zero
        // (non dovrebbero esistere se non ci sono spese, ma per sicurezza li ripuliamo).
        var orphanSummaries = await context.MonthlySummaries
            .Where(ms => ms.CategoryId == categoryId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (orphanSummaries.Count > 0)
        {
            context.MonthlySummaries.RemoveRange(orphanSummaries);
        }

        context.Categories.Remove(category);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return Result.Success();
    }
}
