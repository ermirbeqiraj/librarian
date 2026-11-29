namespace Application.Domain;

public sealed class Ask
{
    private Ask()
    {
    }

    private Ask(string id, string question, string refinedJson, DateTime createdAt)
    {
        Id = id;
        Question = question;
        RefinedJson = refinedJson;
        CreatedAt = createdAt;
    }

    public string Id { get; private set; } = null!;
    public string Question { get; private set; } = null!;
    public string RefinedJson { get; private set; } = null!;
    public string? ResultJson { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime? CompletedAt { get; private set; }

    public static Ask Create(string id, string question, string refinedJson, DateTime createdAt)
        => new(id, question, refinedJson, createdAt);

    public void MarkCompleted(string resultJson, DateTime at)
    {
        ResultJson = resultJson;
        CompletedAt = at;
    }
}
