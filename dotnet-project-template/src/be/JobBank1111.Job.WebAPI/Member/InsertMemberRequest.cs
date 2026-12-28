namespace JobBank1111.Job.WebAPI.Member;

public class InsertMemberRequest
{
    public string Email { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public int Age { get; set; }
}