namespace ElternAnker.Infrastructure.Domain;

public sealed record SessionFeedback(
    int Rating,
    string? Comment,
    DateTimeOffset SubmittedAtUtc)
{
    public const int MinRating = 1;
    public const int MaxRating = 5;
}
