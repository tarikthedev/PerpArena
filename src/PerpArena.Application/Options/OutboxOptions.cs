namespace PerpArena.Application.Options;

public sealed class OutboxOptions
{
    public const string SectionName = "Outbox";

    public bool Enabled { get; init; } = true;

    public int PollIntervalMs { get; init; } = 500;

    public int BatchSize { get; init; } = 50;

    public int MaxRetries { get; init; } = 5;
}
