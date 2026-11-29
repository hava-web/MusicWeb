namespace MusicWeb.Api.Domain;

/// <summary>
/// When a user's play of a track was last counted in <see cref="Track.PlaysCount"/>. One row per
/// (user, track); it exists only to enforce "at most once per 30 seconds" (B3).
/// </summary>
public class TrackPlayMark
{
    public Guid UserId { get; set; }
    public User? User { get; set; }
    public Guid TrackId { get; set; }
    public Track? Track { get; set; }
    public DateTime LastCountedAt { get; set; }
}
