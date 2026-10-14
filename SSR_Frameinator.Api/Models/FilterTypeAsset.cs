using System.Text.Json.Serialization;

namespace SSR_Frameinator.Api.Models;

public class FilterTypeAsset
{
    public AssetTypeEnum Eq {get; set;}
}

[JsonConverter(typeof(JsonStringEnumConverter<AssetTypeEnum>))]
public enum AssetTypeEnum
{
    [JsonStringEnumMemberName("IMAGE")] Image,
    [JsonStringEnumMemberName("VIDEO")] Video,
    [JsonStringEnumMemberName("AUDIO")] Audio,
    [JsonStringEnumMemberName("OTHER")] Other,
}