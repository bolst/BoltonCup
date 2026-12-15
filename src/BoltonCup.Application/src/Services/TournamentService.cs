using BoltonCup.Core;
using BoltonCup.Core.Exceptions;
using BoltonCup.Persistence.Data;
using BoltonCup.Application.Extensions;
using Microsoft.EntityFrameworkCore;

namespace BoltonCup.Application.Services;

/// <summary>
/// Each call uses its own context from the factory, so the service is safe in the Blazor Server Admin app, where a
/// scoped context lives as long as the circuit and would return stale tracked copies.
/// </summary>
class TournamentService : ITournamentService
{
    readonly IDbContextFactory<BoltonCupDbContext> _dbContextFactory;
    readonly IStorageService _storageService;
    readonly IAssetKeyGenerator _assetKeyGenerator;
    readonly IStatisticsRefreshService _statisticsRefresh;

    public TournamentService(
        IDbContextFactory<BoltonCupDbContext> dbContextFactory,
        IStorageService storageService,
        IAssetKeyGenerator assetKeyGenerator,
        IStatisticsRefreshService statisticsRefresh)
    {
        _dbContextFactory = dbContextFactory;
        _storageService = storageService;
        _assetKeyGenerator = assetKeyGenerator;
        _statisticsRefresh = statisticsRefresh;
    }

    public async Task<IPagedList<Tournament>> GetAllAsync(GetTournamentsQuery query, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        return await db.Tournaments
            .AsNoTracking()
            .Where(e => e.IsVisible)
            .ConditionalWhere(e => e.IsRegistrationOpen == query.RegistrationOpen!.Value, query.RegistrationOpen.HasValue)
            .Include(e => e.Games)
            .Include(e => e.Teams)
            .Include(e => e.Gallery)
            .ApplySorting(query, x => x.OrderBy(t => t.StartDate))
            .ToPagedListAsync(query, cancellationToken: cancellationToken);
    }

    public async Task<Tournament?> GetByIdAsync(int id, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        return await WithDetails(db.Tournaments)
            .FirstOrDefaultAsync(e => e.Id == id && e.IsVisible, cancellationToken: cancellationToken);
    }

    public async Task<Tournament?> GetActiveAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        return await WithDetails(db.Tournaments)
            .FirstOrDefaultAsync(e => e.IsActive && e.IsVisible, cancellationToken: cancellationToken);
    }

    public async Task<Tournament?> GetFeaturedStatsAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        return await db.Tournaments
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.IsStatsFeatured && t.IsVisible, cancellationToken);
    }

    public async Task ArchiveAsync(int id, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tournament = await db.Tournaments.SingleOrDefaultAsync(t => t.Id == id, cancellationToken)
            ?? throw new EntityNotFoundException(nameof(Tournament), id);
        if (tournament.IsActive)
        {
            throw new TournamentArchiveBlockedException(id, "it is the active tournament");
        }

        if (tournament.IsStatsFeatured)
        {
            throw new TournamentArchiveBlockedException(id, "its stats are featured");
        }

        // A registration the player finished but that has no player row is waiting on its payment webhook. Once
        // archived, the webhook could no longer find it, and the payment would be taken without a player.
        var awaitingPayment = await db.TournamentRegistrations.CountAsync(
            r => r.TournamentId == id
                && r.IsComplete
                && !db.Players.Any(p => p.TournamentId == id && p.AccountId == r.AccountId),
            cancellationToken);
        if (awaitingPayment > 0)
        {
            throw new TournamentArchiveBlockedException(
                id,
                $"{awaitingPayment} completed registration(s) have no player yet; complete them on the Registrations page");
        }

        tournament.IsArchived = true;
        tournament.IsRegistrationOpen = false;
        tournament.IsPaymentOpen = false;
        tournament.IsPlayerInfoOpen = false;
        tournament.IsTradingOpen = false;
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task UnarchiveAsync(int id, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tournament = await db.Tournaments
                .IgnoreQueryFilters([QueryFilters.ArchivedTournament])
                .SingleOrDefaultAsync(t => t.Id == id && t.IsArchived, cancellationToken)
            ?? throw new EntityNotFoundException(nameof(Tournament), id);

        tournament.IsArchived = false;
        await db.SaveChangesAsync(cancellationToken);

        // Archiving leaves the tournament's game-log rows in place, hidden by the filter. Rebuild them, since the
        // names and avatars copied into them may have changed meanwhile.
        await _statisticsRefresh.RefreshAsync(cancellationToken);
    }

    public async Task UpdateLogoAsync(int tournamentId, string tempKey, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        await _storageService.UpdateAssetAsync<Tournament>(
            db,
            _assetKeyGenerator,
            t => t.Id == tournamentId,
            t => t.Logo,
            tempKey,
            tournamentId.ToString(),
            cancellationToken
        );
    }

    public async Task UpdateBackgroundImageAsync(int tournamentId, string tempKey, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        await _storageService.UpdateAssetAsync<Tournament>(
            db,
            _assetKeyGenerator,
            t => t.Id == tournamentId,
            t => t.BackgroundImage,
            tempKey,
            tournamentId.ToString(),
            cancellationToken
        );
    }

    static IQueryable<Tournament> WithDetails(IQueryable<Tournament> tournaments) => tournaments
        .AsNoTracking()
        .Include(e => e.InfoGuide)
        .Include(e => e.Games)
        .Include(e => e.Teams)
        .Include(e => e.Gallery)
        .Include(e => e.Sponsors
            .Where(s => s.IsActive)
            .OrderBy(s => s.SortKey)
        );
}