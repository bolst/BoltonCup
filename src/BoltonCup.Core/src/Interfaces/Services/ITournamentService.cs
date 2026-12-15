namespace BoltonCup.Core;

public interface ITournamentService
{
    Task<IPagedList<Tournament>> GetAllAsync(GetTournamentsQuery query, CancellationToken cancellationToken = default);
    Task<Tournament?> GetByIdAsync(int id, CancellationToken cancellationToken = default);
    Task<Tournament?> GetActiveAsync(CancellationToken cancellationToken = default);
    Task<Tournament?> GetFeaturedStatsAsync(CancellationToken cancellationToken = default);
    /// <summary>
    /// Archives a tournament, hiding it and everything that belongs to it from every query, and closes
    /// registration, payment, player info and trading.
    /// </summary>
    /// <exception cref="Exceptions.TournamentArchiveBlockedException">
    /// The tournament is active, has featured stats, or has completed registrations still waiting on payment.
    /// </exception>
    Task ArchiveAsync(int id, CancellationToken cancellationToken = default);
    /// <summary>Restores an archived tournament and everything that belongs to it.</summary>
    Task UnarchiveAsync(int id, CancellationToken cancellationToken = default);
    Task UpdateLogoAsync(int teamId, string tempKey, CancellationToken cancellationToken = default);
    Task UpdateBackgroundImageAsync(int tournamentId, string tempKey, CancellationToken cancellationToken = default);
}