namespace SSR_Frameinator.Core.Models;

public class SearchMetadataResponse
{
    public SearchAssetPage Assets { get; set; } = new();
}

public class SearchAssetPage
{
    public List<AssetSummary> Items { get; set; } = [];
    public string? NextCursor { get; set; }
}

public class AssetSummary
{
    public string Id { get; set; } = "";
}