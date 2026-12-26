namespace PerpArena.Infrastructure.Persistence.Seeding;

public static class DemoAccountConstants
{
    public const string PrimaryDemoEmail = "demo@perparena.app";

    public static readonly Guid PrimaryDemoUserId = Guid.Parse("01940000-0000-7000-9000-000000000001");
    public static readonly Guid PrimaryDemoAccountId = Guid.Parse("01940000-0000-7000-9100-000000000001");

    public static readonly Guid AlexUserId = Guid.Parse("01940000-0000-7000-9000-000000000002");
    public static readonly Guid AlexAccountId = Guid.Parse("01940000-0000-7000-9100-000000000002");

    public static readonly Guid DaveUserId = Guid.Parse("01940000-0000-7000-9000-000000000003");
    public static readonly Guid DaveAccountId = Guid.Parse("01940000-0000-7000-9100-000000000003");

    public static readonly Guid MayaUserId = Guid.Parse("01940000-0000-7000-9000-000000000004");
    public static readonly Guid MayaAccountId = Guid.Parse("01940000-0000-7000-9100-000000000004");

    public static readonly Guid KyleUserId = Guid.Parse("01940000-0000-7000-9000-000000000005");
    public static readonly Guid KyleAccountId = Guid.Parse("01940000-0000-7000-9100-000000000005");

    public static readonly Guid ElenaUserId = Guid.Parse("01940000-0000-7000-9000-000000000006");
    public static readonly Guid ElenaAccountId = Guid.Parse("01940000-0000-7000-9100-000000000006");

    public static readonly Guid[] AllDemoUserIds =
    [
        PrimaryDemoUserId,
        AlexUserId,
        DaveUserId,
        MayaUserId,
        KyleUserId,
        ElenaUserId
    ];

    public static readonly Guid[] AllDemoAccountIds =
    [
        PrimaryDemoAccountId,
        AlexAccountId,
        DaveAccountId,
        MayaAccountId,
        KyleAccountId,
        ElenaAccountId
    ];

    public static readonly IReadOnlySet<Guid> NpcFriendAccountIds = new HashSet<Guid>
    {
        AlexAccountId,
        DaveAccountId,
        MayaAccountId,
        KyleAccountId,
        ElenaAccountId
    };
}
