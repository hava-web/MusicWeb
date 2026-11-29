namespace MusicWeb.Api.Domain;

public class Genre
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public string? ImageKey { get; set; }
}
