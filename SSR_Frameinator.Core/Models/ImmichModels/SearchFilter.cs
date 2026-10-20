using System.Text.Json.Serialization;

namespace SSR_Frameinator.Core.Models.ImmichModels;

/// <summary>The "filter" part of a metadata search. Only the filters the frame uses are here.</summary>
public class SearchFilter
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IdsFilter? AlbumIds { get; set; }
    public EnumFilterAssetType? Type { get; set; }
}

public class EnumFilterAssetType
{
    public AssetTypeEnum Eq { get; set; }
}

[JsonConverter(typeof(JsonStringEnumConverter<AssetTypeEnum>))]
public enum AssetTypeEnum
{
    IMAGE,
    VIDEO,
    AUDIO,
    OTHER,
}
