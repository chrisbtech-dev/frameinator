
namespace SSR_Frameinator.Core.Dto.ImmichDto;

public class ImmichSearchResponse
{
    public SearchAssetResponse Assets { get; set; } = new();
}
public class SearchAssetResponse
{
    public int Count { get; set; }
    public int Total { get; set; }
    public string? NextPage  { get; set; }
    public string? NextCursor { get; set; }
    public List<AssetResponseDto> Items { get; set; } = [];
}

public class AssetResponseDto
{
    public string Id { get; set; } = string.Empty;
}