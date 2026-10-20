namespace SSR_Frameinator.Core.Models.ImmichModels;

/// <summary>Immich's id filter, e.g. { "any": [...] }. Whatever isn't set gets left out of the JSON.</summary>
public class IdsFilter
{
    public List<string>? All { get; set; }
    public List<string>? Any { get; set; }
    public List<string>? None { get; set; }
}
