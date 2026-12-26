namespace PerpArena.Domain.Services;

public interface IFeeCalculator
{
    decimal CalculateFee(decimal grossAmount, decimal feeRate);
}
