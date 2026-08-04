using ExpenseApp.Application.Common;
using ExpenseApp.Application.DTOs;
using ExpenseApp.Application.Interfaces;
using ExpenseApp.Domain.Entities;
using ExpenseApp.Domain.Exceptions;
using ExpenseApp.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace ExpenseApp.Application.Services;

/// <inheritdoc cref="IBudgetService" />
public sealed class BudgetService : IBudgetService
{
    private readonly IAppDbContextFactory _dbContextFactory;

    public BudgetService(IAppDbContextFactory dbContextFactory)
    {
        _dbContextFactory = dbContextFactory;
    }

    public async Task<IReadOnlyList<BudgetDto>> GetBudgetsForMonthAsync(
        int year,
        int month,
        CancellationToken cancellationToken = default)
    {
        await using var context = _dbContextFactory.CreateDbContext();

        // LEFT JOIN verso MonthlySummaries (GroupJoin + SelectMany con DefaultIfEmpty):
        // un budget può esistere anche per una categoria in cui non è ancora stata
        // registrata nessuna spesa in quel mese (SpentAmount deve restare 0, non
        // scomparire dalla lista come farebbe un INNER JOIN).
        var query =
            from b in context.Budgets.AsNoTracking()
            where b.Year == year && b.Month == month
            join c in context.Categories.AsNoTracking() on b.CategoryId equals c.Id
            join ms in context.MonthlySummaries.AsNoTracking().Where(x => x.Year == year && x.Month == month)
                on b.CategoryId equals ms.CategoryId into msGroup
            from ms in msGroup.DefaultIfEmpty()
            orderby c.Name
            select new BudgetDto(
                b.Id,
                b.CategoryId,
                c.Name,
                c.ColorHex,
                b.Year,
                b.Month,
                b.LimitAmount,
                ms == null ? 0m : ms.TotalAmount);

        return await query.ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<Result<BudgetDto>> SetBudgetAsync(
        Guid categoryId,
        int year,
        int month,
        decimal limitAmount,
        CancellationToken cancellationToken = default)
    {
        await using var context = _dbContextFactory.CreateDbContext();

        var category = await context.Categories
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == categoryId, cancellationToken)
            .ConfigureAwait(false);

        if (category is null)
        {
            return Result.Failure<BudgetDto>("Categoria non trovata.");
        }

        var existing = await context.Budgets
            .FirstOrDefaultAsync(
                b => b.CategoryId == categoryId && b.Year == year && b.Month == month,
                cancellationToken)
            .ConfigureAwait(false);

        try
        {
            if (existing is null)
            {
                existing = Budget.Create(categoryId, year, month, limitAmount);
                context.Budgets.Add(existing);
            }
            else
            {
                existing.UpdateLimit(limitAmount);
            }
        }
        catch (DomainException ex)
        {
            return Result.Failure<BudgetDto>(ex.Message);
        }

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        var spent = await context.MonthlySummaries
            .AsNoTracking()
            .Where(ms => ms.CategoryId == categoryId && ms.Year == year && ms.Month == month)
            .Select(ms => (decimal?)ms.TotalAmount)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false) ?? 0m;

        return Result.Success(new BudgetDto(
            existing.Id, categoryId, category.Name, category.ColorHex, year, month, limitAmount, spent));
    }

    public async Task<Result> DeleteBudgetAsync(Guid budgetId, CancellationToken cancellationToken = default)
    {
        await using var context = _dbContextFactory.CreateDbContext();

        var budget = await context.Budgets
            .FirstOrDefaultAsync(b => b.Id == budgetId, cancellationToken)
            .ConfigureAwait(false);

        if (budget is null)
        {
            return Result.Failure("Budget non trovato.");
        }

        context.Budgets.Remove(budget);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return Result.Success();
    }
}
