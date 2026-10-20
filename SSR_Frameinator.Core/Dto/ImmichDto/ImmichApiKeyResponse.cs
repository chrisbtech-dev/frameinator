namespace SSR_Frameinator.Core.Dto.ImmichDto;

public class ImmichApiKeyResponse
{
    public string Name { get; set; } = string.Empty;
    public List<string> Permissions { get; set; } = [];
}