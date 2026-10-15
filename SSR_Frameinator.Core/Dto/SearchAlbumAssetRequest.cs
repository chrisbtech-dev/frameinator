using SSR_Frameinator.Core.Models;

namespace SSR_Frameinator.Core.Dto;

public class SearchAlbumAssetRequest
{
    public IdsFilter IdsFilter { get; set; }
    public FilterTypeAsset  FilterType { get; set; }
}