namespace MusicWeb.Api.Domain;

public class Track
{
    public Guid Id { get; set; }
    public string Title { get; set; } = "";
    public Guid AlbumId { get; set; }
    public Album? Album { get; set; }
    public Guid ArtistId { get; set; }
    public Artist? Artist { get; set; }
    public int? TrackNumber { get; set; }
    public int DurationMs { get; set; }
    public string FullFileKey { get; set; } = "";
    public string PreviewFileKey { get; set; } = "";
    public long PlaysCount { get; set; }
    public bool IsHidden { get; set; }
    public DateTime? DeletedAt { get; set; }
    public DateTime CreatedAt { get; set; }
}
