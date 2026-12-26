namespace PerpArena.Domain.Common;

public static class MoneyMath
{
    public const int Scale = 8;

    private static readonly decimal[] PowersOfTen =
    [
        1m,
        10m,
        100m,
        1_000m,
        10_000m,
        100_000m,
        1_000_000m,
        10_000_000m,
        100_000_000m
    ];

    public static decimal CeilingToScale(decimal value, int scale = Scale)
    {
        var factor = GetFactor(scale);
        var scaled = checked(value * factor);
        var ceiled = Math.Ceiling(scaled);
        return ceiled / factor;
    }

    public static decimal FloorToScale(decimal value, int scale = Scale)
    {
        var factor = GetFactor(scale);
        var scaled = checked(value * factor);
        var floored = Math.Floor(scaled);
        return floored / factor;
    }

    public static decimal RoundHalfEven(decimal value, int scale = Scale) =>
        Math.Round(value, scale, MidpointRounding.ToEven);

    public static bool IsMultipleOfStep(decimal value, decimal step) =>
        step > 0m && value % step == 0m;

    private static decimal GetFactor(int scale)
    {
        if ((uint)scale >= (uint)PowersOfTen.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(scale), $"Scale must be between 0 and {Scale}.");
        }

        return PowersOfTen[scale];
    }
}
