using System.Text.Json.Serialization;

namespace JobBank1111.Testing.Common.MockServers.Contracts;

public class HttpRequest
{
    public string Method { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Cookies? Cookies { get; set; }
}