namespace MusicWeb.Api.Domain;

public class LikedTrack
{
    public Guid UserId { get; set; }
    public User? User { get; set; }
    public Guid TrackId { get; set; }
    public Track? Track { get; set; }
    public DateTime LikedAt { get; set; }
}
