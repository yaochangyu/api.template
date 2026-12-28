namespace JobBank1111.Job.WebAPI;

public class PaginatedList<T>
{
    public List<T> Items { get; init; } = new();

    public int PageIndex { get; init; }

    public int TotalPages { get; init; }

    public bool HasPreviousPage => PageIndex > 0;

    public bool HasNextPage => PageIndex + 1 < TotalPages;

    public PaginatedList()
    {
        
    }
    public PaginatedList(List<T> items, int pageIndex, int pageSize, int totalCount)
    {
        var totalPages = (int)Math.Ceiling(totalCount / (double)pageSize);

        Items = items;
        PageIndex = pageIndex;
        TotalPages = totalPages;
    }
}