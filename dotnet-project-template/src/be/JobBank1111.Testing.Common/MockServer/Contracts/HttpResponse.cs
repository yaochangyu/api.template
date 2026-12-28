namespace JobBank1111.Testing.Common.MockServers.Contracts;

public class HttpResponse
{
    public string Body { get; set; } = string.Empty;
    
    public int StatusCode { get; set; }
}