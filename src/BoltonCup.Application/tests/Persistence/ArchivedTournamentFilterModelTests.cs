using BoltonCup.Core;
using BoltonCup.Persistence.Data;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Xunit;

namespace BoltonCup.Application.Tests.Persistence;

public class ArchivedTournamentFilterModelTests
{
    static readonly IModel Model = BuildModel();

    static IModel BuildModel()
    {
        // Building the model needs no connection.
        using var db = new BoltonCupDbContext(new DbContextOptionsBuilder<BoltonCupDbContext>()
            .UseNpgsql("Host=localhost;Database=archived-tournament-model-test")
            .Options);
        return db.GetService<IDesignTimeModel>().Model;
    }

    static string? Filter<TEntity>() => Model.FindEntityType(typeof(TEntity))!
        .GetDeclaredQueryFilters()
        .SingleOrDefault(f => f.Key == QueryFilters.ArchivedTournament)?
        .Expression?
        .ToString();

    [Fact]
    public void Filters_FollowEachEntitysPathToItsTournament()
    {
        Filter<Tournament>().Should().Be("e => Not(e.IsArchived)");
        Filter<Game>().Should().Be("e => Not(e.Tournament.IsArchived)");
        Filter<Goal>().Should().Be("e => Not(e.Game.Tournament.IsArchived)");
        Filter<SkaterStat>().Should().Be("e => Not(e.Game.Tournament.IsArchived)");
        Filter<Team>().Should().Be("e => ((e.TournamentId == null) OrElse Not(e.Tournament.IsArchived))");
        Filter<TeamGeneralManager>().Should().Be("e => ((e.Team.TournamentId == null) OrElse Not(e.Team.Tournament.IsArchived))");
        Filter<HighlightTag>().Should().Be(
            "e => ((((e.GameId == null) OrElse Not(e.Game.Tournament.IsArchived))"
            + " AndAlso ((e.TeamId == null) OrElse ((e.Team.TournamentId == null) OrElse Not(e.Team.Tournament.IsArchived))))"
            + " AndAlso ((e.TournamentId == null) OrElse Not(e.Tournament.IsArchived)))");
        Filter<Account>().Should().BeNull();
        Filter<Franchise>().Should().BeNull();
    }

    /// <summary>
    /// An unfiltered row pointing at a filtered one outlives its hidden parent: EF returns it with a missing
    /// navigation, or drops it from inner-joined queries. Implicit many-to-many join tables are skipped, since EF
    /// applies the target's filter to skip navigations.
    /// </summary>
    [Fact]
    public void EveryForeignKeyToAFilteredEntity_HasAFilteredDependent()
    {
        var unfilteredDependents = Model
            .GetEntityTypes()
            .SelectMany(e => e.GetForeignKeys())
            .Where(fk => !fk.DeclaringEntityType.IsPropertyBag
                && fk.PrincipalEntityType.GetDeclaredQueryFilters().Count > 0
                && fk.DeclaringEntityType.GetRootType().GetDeclaredQueryFilters().Count == 0)
            .Select(fk => $"{fk.DeclaringEntityType.DisplayName()} -> {fk.PrincipalEntityType.DisplayName()}")
            .ToList();

        unfilteredDependents.Should().BeEmpty();
    }
}