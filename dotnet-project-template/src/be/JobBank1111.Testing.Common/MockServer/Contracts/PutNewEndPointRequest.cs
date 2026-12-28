namespace JobBank1111.Testing.Common.MockServers.Contracts;

public class PutNewEndPointRequest
{
    public HttpRequest HttpRequest { get; set; } = new();
    public HttpResponse HttpResponse { get; set; } = new();
}