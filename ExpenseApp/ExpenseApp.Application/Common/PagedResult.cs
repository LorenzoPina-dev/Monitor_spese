namespace ExpenseApp.Application.Common;

/// <summary>
/// Pagina di risultati restituita da liste/ricerche. Fondamentale per il requisito di
/// performance con 30.000+ spese: la Presentation Layer non riceve mai l'intero storico,
/// solo una "fetta" (Skip/Take) più i metadati necessari per l'infinite-scroll/paginazione.
/// </summary>
/// <typeparam name="T">Tipo del DTO contenuto in ciascuna pagina.</typeparam>
public sealed class PagedResult<T>
{
    public IReadOnlyList<T> Items { get; }
    public int PageNumber { get; }
    public int PageSize { get; }
    public int TotalCount { get; }
    public int TotalPages => PageSize <= 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);
    public bool HasNextPage => PageNumber < TotalPages;
    public bool HasPreviousPage => PageNumber > 1;

    public PagedResult(IReadOnlyList<T> items, int pageNumber, int pageSize, int totalCount)
    {
        Items = items;
        PageNumber = pageNumber;
        PageSize = pageSize;
        TotalCount = totalCount;
    }

    public static PagedResult<T> Empty(int pageNumber, int pageSize) =>
        new(Array.Empty<T>(), pageNumber, pageSize, 0);
}
