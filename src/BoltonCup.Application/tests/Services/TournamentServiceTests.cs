using BoltonCup.Core;
using BoltonCup.Persistence.Data;
using BoltonCup.Application.Services;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;

namespace BoltonCup.Application.Tests.Services;

public class TournamentServiceTests
{
    const int VisibleId = 1;
    const int HiddenId = 2;

    static async Task<BoltonCupDbContext> SeedAsync(bool hiddenIsActive = false, bool hiddenIsStatsFeatured = false)
    {
        var db = new BoltonCupDbContext(new DbContextOptionsBuilder<BoltonCupDbContext>()
            .UseInMemoryDatabase($"tournament-{Guid.NewGuid()}")
            .Options);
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
        return db;
    }

    static TournamentService NewService(BoltonCupDbContext db) => new(db, Mock.Of<IStorageService>(), Mock.Of<IAssetKeyGenerator>());

    [Fact]
    public async Task GetAllAsync_ExcludesHiddenTournaments()
    {
        await using var db = await SeedAsync();

        var result = await NewService(db).GetAllAsync(new GetTournamentsQuery { Page = 1, Size = 10 });

        result.Items.Select(t => t.Id).Should().Equal(VisibleId);
        result.Total.Should().Be(1);
    }

    [Fact]
    public async Task GetByIdAsync_ReturnsNullForHiddenTournament()
    {
        await using var db = await SeedAsync();
        var service = NewService(db);

        (await service.GetByIdAsync(HiddenId)).Should().BeNull();
        (await service.GetByIdAsync(VisibleId)).Should().NotBeNull();
    }

    [Fact]
    public async Task GetActiveAsync_IgnoresHiddenActiveTournament()
    {
        await using var db = await SeedAsync(hiddenIsActive: true);

        (await NewService(db).GetActiveAsync()).Should().BeNull();
    }

    [Fact]
    public async Task GetFeaturedStatsAsync_IgnoresHiddenFeaturedTournament()
    {
        await using var db = await SeedAsync(hiddenIsStatsFeatured: true);

        (await NewService(db).GetFeaturedStatsAsync()).Should().BeNull();
    }
}