namespace CanDoItAll.AppComponents;

public sealed record RunActivityItem(Guid RunId, Guid DefinitionId, string Name, string State, DateTimeOffset Updated,
    long? Tokens, decimal? Cost, string? Href = null, bool Incomplete = false);

public sealed record RunActivityQuery(string Search, int Days, int Page, bool Analytics) {
    public const int PageSize = 12;
}

public sealed record RunActivityPage(IReadOnlyList<RunActivityItem> Items, int Total, int Page, long? Tokens, decimal? Cost,
    int MissingCost, string Scope) {
    public static RunActivityPage From(IEnumerable<RunActivityItem> source, RunActivityQuery query, string scope) {
        var rows = source.Where(item => item.Name.Contains(query.Search, StringComparison.OrdinalIgnoreCase) ||
            item.State.Contains(query.Search, StringComparison.OrdinalIgnoreCase) ||
            item.RunId.ToString("D").Contains(query.Search, StringComparison.OrdinalIgnoreCase)).ToArray();
        var number = Math.Clamp(query.Page, 1, Math.Max(1, (rows.Length + RunActivityQuery.PageSize - 1) / RunActivityQuery.PageSize));
        var items = query.Analytics ? rows : rows.Skip((number - 1) * RunActivityQuery.PageSize).Take(RunActivityQuery.PageSize).ToArray();
        return new(items, rows.Length, number, rows.Any(row => row.Tokens.HasValue) ? rows.Sum(row => row.Tokens) : null,
            rows.Any(row => row.Cost.HasValue) ? rows.Sum(row => row.Cost) : null,
            rows.Count(row => row.Cost is null || row.Incomplete), scope);
    }

    public int Pages => Math.Max(1, (Total + RunActivityQuery.PageSize - 1) / RunActivityQuery.PageSize);
}
