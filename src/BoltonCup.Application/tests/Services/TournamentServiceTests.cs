using BoltonCup.Application.Services;
using BoltonCup.Application.Tests.Helpers;
using BoltonCup.Core;
using BoltonCup.Core.Exceptions;
using BoltonCup.Persistence.Data;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;

namespace BoltonCup.Application.Tests.Services;

public class TournamentServiceTests
{
    const int VisibleId = 1;
    const int HiddenId = 2;
    const int OtherVisibleId = 3;

    readonly TestDbContextFactory _factory = new();

    async Task SeedAsync(bool hiddenIsActive = false, bool hiddenIsStatsFeatured = false)
    {
        await using var db = _factory.CreateDbContext();
        db.Tournaments.AddRange(
            new Tournament
            {
                Id = VisibleId,
                Name = "Visible Cup",
                IsVisible = true
            },
            new Tournament
            {
                Id = HiddenId,
                Name = "Hidden Cup",
                IsActive = hiddenIsActive,
                IsStatsFeatured = hiddenIsStatsFeatured
            });
        await db.SaveChangesAsync();
    }

    /// <summary>Two visible tournaments, each with two teams, a player and a game with a goal.</summary>
    async Task SeedTwoTournamentsWithDataAsync()
    {
        await using var db = _factory.CreateDbContext();
        db.Tournaments.AddRange(
            new Tournament
            {
                Id = VisibleId,
                Name = "Visible Cup",
                IsVisible = true
            },
            new Tournament
            {
                Id = OtherVisibleId,
                Name = "Other Cup",
                IsVisible = true
            });
        db.Teams.AddRange(
            TestData.Team(10, 1, VisibleId),
            TestData.Team(11, 1, VisibleId),
            TestData.Team(30, 1, OtherVisibleId),
            TestData.Team(31, 1, OtherVisibleId));
        db.Players.AddRange(
            new Player
            {
                Id = 1,
                TournamentId = VisibleId,
                AccountId = 1,
                TeamId = 10
            },
            new Player
            {
                Id = 3,
                TournamentId = OtherVisibleId,
                AccountId = 1,
                TeamId = 30
            });
        db.Games.AddRange(
            TestData.Game(100, 10, 11, 1, 0, tournamentId: VisibleId),
            TestData.Game(300, 30, 31, 1, 0, tournamentId: OtherVisibleId));
        await db.SaveChangesAsync();
    }

    TournamentService NewService(IStatisticsRefreshService? statisticsRefresh = null) => new(
        _factory,
        Mock.Of<IStorageService>(),
        Mock.Of<IAssetKeyGenerator>(),
        statisticsRefresh ?? Mock.Of<IStatisticsRefreshService>());

    [Fact]
    public async Task GetAllAsync_ExcludesHiddenTournaments()
    {
        await SeedAsync();

        var result = await NewService().GetAllAsync(new GetTournamentsQuery { Page = 1, Size = 10 });

        result.Items.Select(t => t.Id).Should().Equal(VisibleId);
        result.Total.Should().Be(1);
    }

    [Fact]
    public async Task GetByIdAsync_ReturnsNullForHiddenTournament()
    {
        await SeedAsync();
        var service = NewService();

        (await service.GetByIdAsync(HiddenId)).Should().BeNull();
        (await service.GetByIdAsync(VisibleId)).Should().NotBeNull();
    }

    [Fact]
    public async Task GetActiveAsync_IgnoresHiddenActiveTournament()
    {
        await SeedAsync(hiddenIsActive: true);

        (await NewService().GetActiveAsync()).Should().BeNull();
    }

    [Fact]
    public async Task GetFeaturedStatsAsync_IgnoresHiddenFeaturedTournament()
    {
        await SeedAsync(hiddenIsStatsFeatured: true);

        (await NewService().GetFeaturedStatsAsync()).Should().BeNull();
    }

    [Fact]
    public async Task ArchiveAsync_HidesOnlyThatTournamentAndItsData()
    {
        await SeedTwoTournamentsWithDataAsync();
        var service = NewService();

        await service.ArchiveAsync(VisibleId);

        (await service.GetByIdAsync(VisibleId)).Should().BeNull();
        (await service.GetAllAsync(new GetTournamentsQuery { Page = 1, Size = 10 })).Items
            .Select(t => t.Id).Should().Equal(OtherVisibleId);
        await using var db = _factory.CreateDbContext();
        (await db.Games.Select(g => g.Id).ToListAsync()).Should().Equal(300);
        (await db.Teams.Select(t => t.Id).ToListAsync()).Should().BeEquivalentTo([30, 31]);
        (await db.Players.Select(p => p.Id).ToListAsync()).Should().Equal(3);
        (await db.Goals.Select(g => g.GameId).ToListAsync()).Should().Equal(300);
    }

    [Fact]
    public async Task ArchiveAsync_ClosesOpenFlags()
    {
        await SeedAsync();
        await using (var db = _factory.CreateDbContext())
        {
            var tournament = await db.Tournaments.SingleAsync(t => t.Id == VisibleId);
            tournament.IsRegistrationOpen = true;
            tournament.IsPaymentOpen = true;
            tournament.IsPlayerInfoOpen = true;
            tournament.IsTradingOpen = true;
            await db.SaveChangesAsync();
        }

        await NewService().ArchiveAsync(VisibleId);

        await using var readDb = _factory.CreateDbContext();
        var archived = await readDb.Tournaments
            .IgnoreQueryFilters([QueryFilters.ArchivedTournament])
            .SingleAsync(t => t.Id == VisibleId);
        archived.IsArchived.Should().BeTrue();
        archived.IsRegistrationOpen.Should().BeFalse();
        archived.IsPaymentOpen.Should().BeFalse();
        archived.IsPlayerInfoOpen.Should().BeFalse();
        archived.IsTradingOpen.Should().BeFalse();
        archived.IsVisible.Should().BeTrue();
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task ArchiveAsync_RejectsActiveOrStatsFeaturedTournament(bool isActive, bool isStatsFeatured)
    {
        await SeedAsync(hiddenIsActive: isActive, hiddenIsStatsFeatured: isStatsFeatured);

        var archive = () => NewService().ArchiveAsync(HiddenId);

        await archive.Should().ThrowAsync<TournamentArchiveBlockedException>();
        await using var db = _factory.CreateDbContext();
        (await db.Tournaments.SingleAsync(t => t.Id == HiddenId)).IsArchived.Should().BeFalse();
    }

    [Fact]
    public async Task ArchiveAsync_RejectsTournamentWithCompletedRegistrationAwaitingPayment()
    {
        await SeedTwoTournamentsWithDataAsync();
        await using (var db = _factory.CreateDbContext())
        {
            db.TournamentRegistrations.AddRange(
                new TournamentRegistration
                {
                    TournamentId = VisibleId,
                    AccountId = 1,
                    IsComplete = true
                },
                new TournamentRegistration
                {
                    TournamentId = VisibleId,
                    AccountId = 2,
                    IsComplete = true
                },
                new TournamentRegistration
                {
                    TournamentId = VisibleId,
                    AccountId = 3,
                    IsComplete = false
                });
            await db.SaveChangesAsync();
        }

        var archive = () => NewService().ArchiveAsync(VisibleId);

        // Account 1 already has a player and account 3 never finished, so only account 2 is waiting on payment.
        (await archive.Should().ThrowAsync<TournamentArchiveBlockedException>())
            .Which.Reason.Should().StartWith("1 completed registration(s)");
    }

    [Fact]
    public async Task ArchiveAsync_SeesChangesSavedAfterABlockedAttempt()
    {
        await SeedAsync(hiddenIsActive: true);
        var service = NewService();
        var blocked = () => service.ArchiveAsync(HiddenId);
        await blocked.Should().ThrowAsync<TournamentArchiveBlockedException>();

        await using (var db = _factory.CreateDbContext())
        {
            (await db.Tournaments.SingleAsync(t => t.Id == HiddenId)).IsActive = false;
            await db.SaveChangesAsync();
        }

        await service.ArchiveAsync(HiddenId);

        (await service.GetByIdAsync(HiddenId)).Should().BeNull();
    }

    [Fact]
    public async Task UnarchiveAsync_RestoresTournamentAndItsDataAndRefreshesStats()
    {
        await SeedTwoTournamentsWithDataAsync();
        var statisticsRefresh = new Mock<IStatisticsRefreshService>();
        var service = NewService(statisticsRefresh.Object);
        await service.ArchiveAsync(VisibleId);

        await service.UnarchiveAsync(VisibleId);

        (await service.GetByIdAsync(VisibleId)).Should().NotBeNull();
        await using var db = _factory.CreateDbContext();
        (await db.Games.Select(g => g.Id).ToListAsync()).Should().BeEquivalentTo([100, 300]);
        (await db.Players.CountAsync()).Should().Be(2);
        statisticsRefresh.Verify(s => s.RefreshAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task UnarchiveAsync_ThrowsForTournamentThatIsNotArchived()
    {
        await SeedAsync();

        var unarchive = () => NewService().UnarchiveAsync(VisibleId);

        await unarchive.Should().ThrowAsync<EntityNotFoundException>();
    }
}