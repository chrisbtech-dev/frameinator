namespace SSR_Frameinator.Core.Dto.ImmichDto;

/// <summary>One album from GET api/albums. That endpoint returns a plain array of these, not a wrapper object.</summary>
public class ImmichAlbumDto
{
    public int AssetCount { get; set; }
    public string Id { get; set; } = string.Empty;
    public bool Shared { get; set; }
    public string AlbumName { get; set; } = string.Empty;
}
