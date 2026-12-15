using System.Linq.Expressions;
using BoltonCup.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace BoltonCup.Persistence.Data;

/// <summary>
/// Derives the <see cref="QueryFilters.ArchivedTournament"/> filter for every entity from its foreign keys, so a
/// new table that hangs off a tournament is hidden with it without being listed anywhere.
/// </summary>
/// <remarks>
/// Each entity follows one foreign key towards <see cref="Tournament"/>, preferring required keys and then the
/// shortest path, e.g. <c>goal => !goal.Game.Tournament.IsArchived</c>. Its other paths lead to the same
/// tournament. A null optional key passes, so a team with no tournament stays visible. Tags are the exception:
/// a tag row points at one of several unrelated targets, so it checks each of them.
/// </remarks>
static class ArchivedTournamentFilters
{
    /// <summary>Builds "this row's tournament isn't archived" for a row expression.</summary>
    delegate Expression NotArchived(Expression row);

    sealed record Path(NotArchived Filter, int Depth);

    public static void Apply(ModelBuilder modelBuilder)
    {
        var paths = new Dictionary<IReadOnlyEntityType, Path?>();
        var rootEntityTypes = modelBuilder.Model.GetEntityTypes()
            .Where(e => e.BaseType is null && !e.IsPropertyBag && !e.IsOwned())
            .ToList();
        foreach (var entityType in rootEntityTypes)
        {
            if (FindPath(entityType, paths) is { } path)
            {
                var row = Expression.Parameter(entityType.ClrType, "e");
                modelBuilder.Entity(entityType.ClrType)
                    .HasQueryFilter(QueryFilters.ArchivedTournament, Expression.Lambda(path.Filter(row), row));
            }
        }
    }

    static Path? FindPath(IReadOnlyEntityType entityType, Dictionary<IReadOnlyEntityType, Path?> paths)
    {
        if (paths.TryGetValue(entityType, out var known))
        {
            return known;
        }

        if (entityType.ClrType == typeof(Tournament))
        {
            return paths[entityType] = new Path(row => Expression.Not(Expression.Property(row, nameof(Tournament.IsArchived))), 0);
        }

        // Marks the entity as in progress, so a foreign-key cycle ends instead of recursing forever.
        paths[entityType] = null;

        var steps = entityType.GetForeignKeys()
            .Where(fk => fk.DependentToPrincipal is not null)
            .Select(fk => (ForeignKey: fk, Principal: FindPath(fk.PrincipalEntityType, paths)))
            .Where(step => step.Principal is not null)
            .ToList();
        if (steps.Count == 0)
        {
            return paths[entityType] = null;
        }

        if (typeof(EntityTag).IsAssignableFrom(entityType.ClrType))
        {
            return paths[entityType] = new Path(
                row => steps.Select(step => Step(row, step.ForeignKey, step.Principal!)).Aggregate(Expression.AndAlso),
                steps.Max(step => step.Principal!.Depth) + 1);
        }

        var (foreignKey, principal) = steps
            .OrderBy(step => !step.ForeignKey.IsRequired)
            .ThenBy(step => step.Principal!.Depth)
            .First();
        var path = new Path(row => Step(row, foreignKey, principal!), principal!.Depth + 1);
        return paths[entityType] = path;
    }

    /// <summary>The principal's filter applied through one foreign key; a null optional key passes.</summary>
    static Expression Step(Expression row, IReadOnlyForeignKey foreignKey, Path principal)
    {
        var principalNotArchived = principal.Filter(Navigate(row, foreignKey));

        return foreignKey.IsRequired
            ? principalNotArchived
            : Expression.OrElse(IsNull(row, foreignKey), principalNotArchived);
    }

    static MemberExpression Navigate(Expression row, IReadOnlyForeignKey foreignKey)
        => Expression.Property(row, foreignKey.DependentToPrincipal!.PropertyInfo
            ?? throw new InvalidOperationException($"{foreignKey.DependentToPrincipal} has no CLR property."));

    static Expression IsNull(Expression row, IReadOnlyForeignKey foreignKey)
        => foreignKey.Properties
            .Select(property => (Expression)Expression.Equal(
                Expression.Property(row, property.PropertyInfo
                    ?? throw new InvalidOperationException($"{property} has no CLR property.")),
                Expression.Constant(null, property.ClrType)))
            .Aggregate(Expression.OrElse);
}