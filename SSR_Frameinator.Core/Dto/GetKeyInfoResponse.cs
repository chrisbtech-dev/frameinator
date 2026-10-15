namespace SSR_Frameinator.Core.Dto;

public class GetKeyInfoResponse
{
    public DateTime CreatedAt { get; set; }
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public List<string> Permissions { get; set; } = [];
    public DateTime UpdatedAt { get; set; }
}