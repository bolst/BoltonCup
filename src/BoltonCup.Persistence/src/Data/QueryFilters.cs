namespace BoltonCup.Persistence.Data;

/// <summary>Names of the global query filters on <c>BoltonCupDbContext</c>, for use with <c>IgnoreQueryFilters</c>.</summary>
public static class QueryFilters
{
    /// <summary>Hides archived tournaments and every row that belongs to one.</summary>
    public const string ArchivedTournament = "ArchivedTournament";
}