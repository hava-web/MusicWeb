namespace MusicWeb.Api.Domain;

public class Album
{
    public Guid Id { get; set; }
    public string Title { get; set; } = "";
    public Guid ArtistId { get; set; }
    public Artist? Artist { get; set; }
    public int? ReleaseYear { get; set; }
    public string? CoverKey { get; set; }
    public bool IsHidden { get; set; }
    public DateTime CreatedAt { get; set; }
}
