using System.Text.Json.Serialization;

namespace JobBank1111.Job.WebAPI.Member;

public class GetMemberResponse
{
    public string Id { get; set; } = string.Empty;

    public string? Name { get; set; }

    public int? Age { get; set; }

    public string Email { get; set; } = string.Empty;

    [JsonIgnore]
    public long? SequenceId { get; set; }
}