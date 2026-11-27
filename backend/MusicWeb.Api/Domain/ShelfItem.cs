namespace MusicWeb.Api.Domain;

public enum ShelfItemType { Track, Album, Artist, Playlist }

public class ShelfItem
{
    public Guid Id { get; set; }
    public Guid ShelfId { get; set; }
    public Shelf? Shelf { get; set; }
    public ShelfItemType ItemType { get; set; }
    public Guid ItemId { get; set; }
    public int Position { get; set; }
}
