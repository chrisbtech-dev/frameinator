using System.Text.Json.Serialization;

namespace SSR_Frameinator.Core.Models;

public class SearchMetadataBody
{
    public SearchFilter Filter { get; set; } = new();
    public int Size { get; set; } = 1000;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Cursor { get; set; }
    
}

public class SearchFilter
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IdsFilter? AlbumIds { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FilterTypeAsset? Type { get; set; }
}