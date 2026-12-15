using BoltonCup.Application.Services;
using BoltonCup.Application.Tests.Helpers;
using BoltonCup.Application.Tests.Telemetry;
using BoltonCup.Core;
using BoltonCup.Core.Values;
using BoltonCup.Persistence.Data;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;
using static BoltonCup.Application.Tests.Helpers.TestData;

namespace BoltonCup.Application.Tests.Services;

// Postgres, not InMemory: the archive filters compile to SQL joins, and the stats refresh deletes and rebuilds rows.
[Collection(PostgresCollection.Name)]
public class TournamentArchivePostgresTests(PostgresFixture postgres) : IAsyncLifetime
{
    const int ArchivedId = 1;
    const int KeptId = 2;

    NpgsqlDbContextFactory _factory = null!;

    public async Task InitializeAsync()
    {
        _factory = new NpgsqlDbContextFactory(await postgres.CreateDatabaseAsync());

        await using var db = _factory.CreateDbContext();
        db.Franchises.AddRange(Franchise(1), Franchise(2));
        db.Accounts.Add(new Account
        {
            Id = 1,
            FirstName = "First",
            LastName = "Last",
            Email = "player@example.com",
            Birthday = new DateTime(1990, 1, 1),
        });
        db.Tournaments.AddRange(
            new Tournament
            {
                Id = ArchivedId,
                Name = "Old Cup",
                IsVisible = true,
            },
            new Tournament
            {
                Id = KeptId,
                Name = "New Cup",
                IsVisible = true,
            });
        db.Teams.AddRange(
            Team(10, franchiseId: 1, ArchivedId),
            Team(11, franchiseId: 1, ArchivedId),
            Team(20, franchiseId: 1, KeptId),
            Team(21, franchiseId: 1, KeptId));
        db.Players.AddRange(
            Player(1, ArchivedId, teamId: 10),
            Player(2, KeptId, teamId: 20));
        db.Games.AddRange(
            OneGoalGame(100, ArchivedId, homeId: 10, awayId: 11, scorerId: 1),
            OneGoalGame(200, KeptId, homeId: 20, awayId: 21, scorerId: 2));
        await db.SaveChangesAsync();

        await new StatisticsRefreshService(_factory).RefreshAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    static Player Player(int id, int tournamentId, int teamId) => new()
    {
        Id = id,
        TournamentId = tournamentId,
        AccountId = 1,
        TeamId = teamId,
        Position = Position.Forward,
    };

    static Game OneGoalGame(int id, int tournamentId, int homeId, int awayId, int scorerId)
    {
        var game = Game(id, homeId, awayId, homeGoals: 1, awayGoals: 0, tournamentId: tournamentId);
        game.Goals.Single().GoalPlayerId = scorerId;
        return game;
    }

    TournamentService NewTournamentService() => new(
        _factory,
        Mock.Of<IStorageService>(),
        Mock.Of<IAssetKeyGenerator>(),
        new StatisticsRefreshService(_factory));

    FranchiseService NewFranchiseService() => new(
        _factory,
        Mock.Of<IStorageService>(),
        Mock.Of<IAssetKeyGenerator>(),
        TestTelemetry.Instance);

    [Fact]
    public async Task Archive_HidesTheTournamentsData_AndUnarchiveBringsItBack()
    {
        await NewTournamentService().ArchiveAsync(ArchivedId);

        await using (var db = _factory.CreateDbContext())
        {
            (await db.Tournaments.Select(t => t.Id).ToListAsync()).Should().Equal(KeptId);
            (await db.Teams.Select(t => t.Id).ToListAsync()).Should().BeEquivalentTo([20, 21]);
            (await db.Players.Select(p => p.Id).ToListAsync()).Should().Equal(2);
            (await db.Games.Select(g => g.Id).ToListAsync()).Should().Equal(200);
            (await db.Goals.Select(g => g.GameId).ToListAsync()).Should().Equal(200);
            (await db.SkaterStats.Select(s => s.PlayerId).ToListAsync()).Should().Equal(2);
        }

        // A refresh while archived MUST NOT delete the hidden tournament's stats.
        await new StatisticsRefreshService(_factory).RefreshAsync();

        await NewTournamentService().UnarchiveAsync(ArchivedId);

        await using (var db = _factory.CreateDbContext())
        {
            (await db.Tournaments.Select(t => t.Id).ToListAsync()).Should().BeEquivalentTo([ArchivedId, KeptId]);
            (await db.Games.Select(g => g.Id).ToListAsync()).Should().BeEquivalentTo([100, 200]);
            (await db.SkaterStats.Select(s => s.PlayerId).ToListAsync()).Should().BeEquivalentTo([1, 2]);
        }
    }

    [Fact]
    public async Task Merge_MovesTeamsFromArchivedTournaments()
    {
        await NewTournamentService().ArchiveAsync(ArchivedId);

        await NewFranchiseService().MergeAsync(sourceId: 1, targetId: 2);

        await using var db = _factory.CreateDbContext();
        var franchiseIds = await db.Teams
            .IgnoreQueryFilters([QueryFilters.ArchivedTournament])
            .Select(t => t.FranchiseId)
            .Distinct()
            .ToListAsync();
        franchiseIds.Should().Equal(2);
        (await db.Franchises.Select(f => f.Id).ToListAsync()).Should().Equal(2);
    }

    [Fact]
    public async Task Delete_RefusesFranchiseWhoseOnlyTeamsAreArchived()
    {
        await using (var db = _factory.CreateDbContext())
        {
            await db.Teams
                .Where(t => t.TournamentId == KeptId)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.FranchiseId, 2));
        }

        await NewTournamentService().ArchiveAsync(ArchivedId);

        var act = () => NewFranchiseService().DeleteAsync(1);

        await act.Should().ThrowAsync<InvalidOperationException>();
    }
}

sealed class NpgsqlDbContextFactory(string connectionString) : IDbContextFactory<BoltonCupDbContext>
{
    readonly DbContextOptions<BoltonCupDbContext> _options = new DbContextOptionsBuilder<BoltonCupDbContext>()
        .UseNpgsql(connectionString)
        .Options;

    public BoltonCupDbContext CreateDbContext() => new(_options);
}