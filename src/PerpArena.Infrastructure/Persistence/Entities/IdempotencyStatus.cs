namespace PerpArena.Infrastructure.Persistence.Entities;

public enum IdempotencyStatus : short
{
    InProgress = 1,
    Completed = 2,
    Failed = 3
}
