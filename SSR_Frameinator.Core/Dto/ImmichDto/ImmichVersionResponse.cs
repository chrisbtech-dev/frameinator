namespace SSR_Frameinator.Core.Dto.ImmichDto;

public class ImmichVersionResponse
{
    public int Major { get; init; }
    public int Minor { get; init; }
    public int Patch { get; init; }
    public int? PreRelease { get; init; }
}