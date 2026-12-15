namespace BoltonCup.Core.Exceptions;

public sealed class TournamentArchiveBlockedException(int TournamentId, string reason)
    : BoltonCupException($"Tournament {TournamentId} cannot be archived: {reason}.")
{
    /// <summary>Why the tournament cannot be archived, phrased to follow "Can't archive: ".</summary>
    public string Reason { get; } = reason;
}