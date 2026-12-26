using PerpArena.Domain.Common;

namespace PerpArena.Domain.Services;

public sealed class PercentageFeeCalculator : IFeeCalculator
{
    public decimal CalculateFee(decimal grossAmount, decimal feeRate)
    {
        if (grossAmount < 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(grossAmount), "Gross amount cannot be negative.");
        }

        if (feeRate < 0m || feeRate >= 1m)
        {
            throw new ArgumentOutOfRangeException(nameof(feeRate), "Fee rate must be in the range [0, 1).");
        }

        if (feeRate == 0m || grossAmount == 0m)
        {
            return 0m;
        }

        return MoneyMath.CeilingToScale(checked(grossAmount * feeRate));
    }
}
