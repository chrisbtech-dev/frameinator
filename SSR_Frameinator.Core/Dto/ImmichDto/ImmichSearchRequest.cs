using System.Text.Json.Serialization;
using SSR_Frameinator.Core.Models.ImmichModels;

namespace SSR_Frameinator.Core.Dto.ImmichDto;

/// <summary>The body for POST api/search/metadata.</summary>
public class ImmichSearchRequest
{
    public SearchFilter Filter { get; set; } = new SearchFilter();

    // Left out on the first request, then set to the last page's nextCursor to get the next one.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Cursor { get; set; }
}
