using PerpArena.Domain.Common;

namespace PerpArena.Domain.Accounts;

public sealed class TradingAccount : AggregateRoot
{
    public const int MinLeverage = 1;
    public const int MaxLeverage = 20;

    private TradingAccount()
    {
    }

    private TradingAccount(
        Guid id,
        Guid userId,
        string currency,
        decimal availableBalance,
        int defaultLeverage,
        DateTimeOffset utcNow)
        : base(id)
    {
        UserId = userId;
        Currency = currency;
        AvailableBalance = availableBalance;
        ReservedBalance = 0m;
        PositionMargin = 0m;
        DefaultLeverage = defaultLeverage;
        CreatedAt = utcNow;
        UpdatedAt = utcNow;
    }

    public Guid UserId { get; private set; }

    public string Currency { get; private set; } = "USD";

    public decimal AvailableBalance { get; private set; }

    public decimal ReservedBalance { get; private set; }

    public decimal PositionMargin { get; private set; }

    public int DefaultLeverage { get; private set; } = 5;

    /// <summary>
    /// Total cross-margin wallet balance = Available + Order Reserve + Position Margin.
    /// </summary>
    public decimal TotalBalance => checked(AvailableBalance + ReservedBalance + PositionMargin);

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static Result<TradingAccount> Create(
        Guid userId,
        string currency,
        decimal initialBalance,
        DateTimeOffset utcNow,
        int defaultLeverage = 5) =>
        Create(Guid.CreateVersion7(), userId, currency, initialBalance, utcNow, defaultLeverage);

    public static Result<TradingAccount> Create(
        Guid id,
        Guid userId,
        string currency,
        decimal initialBalance,
        DateTimeOffset utcNow,
        int defaultLeverage = 5)
    {
        if (id == Guid.Empty)
        {
            return Error.Validation("account.id_required", "Account ID cannot be empty.");
        }

        if (userId == Guid.Empty)
        {
            return Error.Validation("account.user_id_required", "User ID is required.");
        }

        if (string.IsNullOrWhiteSpace(currency) || currency.Trim().Length != 3)
        {
            return Error.Validation("account.invalid_currency", "Currency must be a 3-letter ISO code.");
        }

        if (initialBalance < 0m)
        {
            return Error.Validation("account.negative_initial_balance", "Initial balance cannot be negative.");
        }

        if (defaultLeverage is < MinLeverage or > MaxLeverage)
        {
            return Error.Validation("account.invalid_leverage", $"Default leverage must be between {MinLeverage} and {MaxLeverage}.");
        }

        return Result.Success(new TradingAccount(
            id,
            userId,
            currency.Trim().ToUpperInvariant(),
            initialBalance,
            defaultLeverage,
            utcNow));
    }

    public Result SetDefaultLeverage(int leverage, DateTimeOffset utcNow)
    {
        if (leverage is < MinLeverage or > MaxLeverage)
        {
            return Result.Failure(Error.Validation("account.invalid_leverage", $"Leverage must be between {MinLeverage} and {MaxLeverage}."));
        }

        DefaultLeverage = leverage;
        UpdatedAt = utcNow;
        return Result.Success();
    }

    public Result ReserveFunds(decimal amount, DateTimeOffset utcNow)
    {
        if (amount <= 0m)
        {
            return Result.Failure(Error.Validation("account.invalid_reserve_amount", "Reserve amount must be greater than zero."));
        }

        if (AvailableBalance < amount)
        {
            return Result.Failure(Error.BusinessRule(
                "account.insufficient_available_balance",
                $"Insufficient available margin. Required: {amount}, Available: {AvailableBalance}."));
        }

        checked
        {
            AvailableBalance -= amount;
            ReservedBalance += amount;
        }

        UpdatedAt = utcNow;
        return Result.Success();
    }

    public Result ReleaseFunds(decimal amount, DateTimeOffset utcNow)
    {
        if (amount <= 0m)
        {
            return Result.Failure(Error.Validation("account.invalid_release_amount", "Release amount must be greater than zero."));
        }

        if (ReservedBalance < amount)
        {
            return Result.Failure(Error.BusinessRule(
                "account.insufficient_reserved_balance",
                $"Cannot release more than reserved balance. Requested: {amount}, Reserved: {ReservedBalance}."));
        }

        checked
        {
            ReservedBalance -= amount;
            AvailableBalance += amount;
        }

        UpdatedAt = utcNow;
        return Result.Success();
    }

    public Result LockPositionMargin(decimal amount, DateTimeOffset utcNow)
    {
        if (amount <= 0m)
        {
            return Result.Failure(Error.Validation("account.invalid_margin_amount", "Position margin lock amount must be greater than zero."));
        }

        if (AvailableBalance < amount)
        {
            return Result.Failure(Error.BusinessRule(
                "account.insufficient_available_balance",
                $"Insufficient available balance to lock position margin. Required: {amount}, Available: {AvailableBalance}."));
        }

        checked
        {
            AvailableBalance -= amount;
            PositionMargin += amount;
        }

        UpdatedAt = utcNow;
        return Result.Success();
    }

    public Result ReleasePositionMargin(decimal amount, DateTimeOffset utcNow)
    {
        if (amount <= 0m)
        {
            return Result.Failure(Error.Validation("account.invalid_margin_amount", "Position margin release amount must be greater than zero."));
        }

        if (PositionMargin < amount)
        {
            return Result.Failure(Error.BusinessRule(
                "account.insufficient_position_margin",
                $"Cannot release more than locked position margin. Requested: {amount}, PositionMargin: {PositionMargin}."));
        }

        checked
        {
            PositionMargin -= amount;
            AvailableBalance += amount;
        }

        UpdatedAt = utcNow;
        return Result.Success();
    }

    /// <summary>
    /// Applies realized PnL to AvailableBalance. If a severe adverse move would drive AvailableBalance below zero,
    /// clamps AvailableBalance to 0 and returns the deficit to record as LiquidationInsuranceAbsorption.
    /// </summary>
    public Result<decimal> ApplyRealizedPnl(decimal pnl, DateTimeOffset utcNow)
    {
        decimal insuranceAbsorption = 0m;
        checked
        {
            if (pnl >= 0m)
            {
                AvailableBalance += pnl;
            }
            else if (AvailableBalance + pnl >= 0m)
            {
                AvailableBalance += pnl;
            }
            else
            {
                insuranceAbsorption = -(AvailableBalance + pnl);
                AvailableBalance = 0m;
            }
        }

        UpdatedAt = utcNow;
        return Result.Success(insuranceAbsorption);
    }

    /// <summary>
    /// Charges trading fee from AvailableBalance, clamping at 0 and returning any deficit as insurance absorption.
    /// </summary>
    public Result<decimal> ChargeFee(decimal feeAmount, DateTimeOffset utcNow)
    {
        if (feeAmount < 0m)
        {
            return Error.Validation("account.invalid_fee_amount", "Fee amount cannot be negative.");
        }

        if (feeAmount == 0m)
        {
            return Result.Success(0m);
        }

        return ApplyRealizedPnl(-feeAmount, utcNow);
    }
}
