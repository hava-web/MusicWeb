namespace MusicWeb.Api.Domain;

public class SavedAlbum
{
    public Guid UserId { get; set; }
    public User? User { get; set; }
    public Guid AlbumId { get; set; }
    public Album? Album { get; set; }
    public DateTime SavedAt { get; set; }
}
