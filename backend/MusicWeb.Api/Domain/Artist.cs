namespace MusicWeb.Api.Domain;

public class Artist
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public string? Bio { get; set; }
    public string? ImageKey { get; set; }
    public bool IsVerified { get; set; }
    public bool IsHidden { get; set; }
    public DateTime CreatedAt { get; set; }
}
