namespace BoltonCup.Core;

public class Tournament : EntityBase
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public string? Logo { get; set; }
    public string? BackgroundImage { get; set; }
    public DateTime? StartDate { get; set; }
    public DateTime? EndDate { get; set; }
    public int? WinningTeamId { get; set; }
    public bool IsActive { get; set; }
    public bool IsVisible { get; set; }
    public bool IsArchived { get; set; }
    public bool IsRegistrationOpen { get; set; }
    public bool IsPaymentOpen { get; set; }
    public bool IsPlayerInfoOpen { get; set; }
    public bool IsTradingOpen { get; set; }
    public string? SkaterPaymentLink { get; set; }
    public string? GoaliePaymentLink { get; set; }
    public int? SkaterLimit { get; set; }
    public int? GoalieLimit { get; set; }
    public decimal? SkaterRegistrationFee { get; set; }
    public decimal? GoalieRegistrationFee { get; set; }
    public int? GalleryId { get; set; }
    public bool IsStatsFeatured { get; set; }
    public string? FeaturedStatsLabel { get; set; }

    public ICollection<Player> Players { get; set; } = [];
    public ICollection<Team> Teams { get; set; } = [];
    public ICollection<Game> Games { get; set; } = [];
    public ICollection<TournamentRegistration> Registrations { get; set; } = [];
    public ICollection<TournamentPlayerInfo> PlayerInfos { get; set; } = [];
    public ICollection<TournamentSponsor> Sponsors { get; set; } = [];
    public ICollection<TournamentBudgetItem> Expenses { get; set; } = [];
    public ICollection<TournamentMusicTrack> MusicTracks { get; set; } = [];
    public Team? WinningTeam { get; set; }
    public InfoGuide? InfoGuide { get; set; }
    public Gallery? Gallery { get; set; }

    public override string ToString() => Name;
}

public class TournamentComparer : IEqualityComparer<Tournament>
{
    public bool Equals(Tournament? item1, Tournament? item2)
    {
        if (ReferenceEquals(item1, item2))
        {
            return true;
        }

        return item1 is not null && item2 is not null && item1.Id == item2.Id;
    }

    public int GetHashCode(Tournament item) => item.Id;
}