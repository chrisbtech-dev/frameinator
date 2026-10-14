using SSR_Frameinator.Api.Models;

namespace SSR_Frameinator.Api.Dto;

public class SearchAlbumAssetRequest
{
    public IdsFilter IdsFilter { get; set; }
    public FilterTypeAsset  FilterType { get; set; }
}