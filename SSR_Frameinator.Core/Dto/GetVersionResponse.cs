namespace SSR_Frameinator.Core.Dto;

public class GetVersionResponse
{
    public int Major { get; set; }
    public int Minor { get; set; }
    public int Patch { get; set; }

    public Version ToVersion() => new(Major, Minor, Patch);
    public override string ToString() => $"{Major}.{Minor}.{Patch}";
}