namespace MusicWeb.Api.Domain;

public class Shelf
{
    public Guid Id { get; set; }
    public string Title { get; set; } = "";
    public int Position { get; set; }
}
