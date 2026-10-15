namespace SSR_Frameinator.Core.Dto;

public class GetAlbumsResponse
{
    public List<ImmichAlbum> Albums { get; set; } = [];
}

/// <summary>The fields we use from Immich's AlbumResponseDto (GET /api/albums returns an array of these).</summary>
public class ImmichAlbum
{
    public string Id { get; set; } = "";
    public string AlbumName { get; set; } = "";
    public int AssetCount { get; set; }
    public string? AlbumThumbnailAssetId { get; set; }
    public bool Shared { get; set; }
}
