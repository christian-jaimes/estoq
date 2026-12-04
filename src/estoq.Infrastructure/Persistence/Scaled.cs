namespace Estoq.Infrastructure.Persistence;

/// <summary>Money and rates are stored as integers scaled by 10,000 (4 decimals), rounded half away from zero.</summary>
public static class Scaled
{
    public const long Factor = 10_000;

    public static long From(decimal value) => (long)decimal.Round(value * Factor, 0, MidpointRounding.AwayFromZero);

    public static decimal ToDecimal(long stored) => stored / (decimal)Factor;
}
