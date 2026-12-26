using PerpArena.Domain.Common;

namespace PerpArena.Domain.MarketData;

public sealed class Instrument : Entity
{
    private Instrument()
    {
    }

    private Instrument(
        Guid id,
        string symbol,
        string externalSymbol,
        string name,
        AssetType assetType,
        string quoteCurrency,
        decimal tickSize,
        decimal lotSize,
        decimal minQuantity,
        decimal maxQuantity,
        decimal feeRate,
        int maxLeverage,
        decimal maintenanceMarginRate,
        bool isActive,
        DateTimeOffset createdAt)
        : base(id)
    {
        Symbol = symbol;
        ExternalSymbol = externalSymbol;
        Name = name;
        AssetType = assetType;
        QuoteCurrency = quoteCurrency;
        TickSize = tickSize;
        LotSize = lotSize;
        MinQuantity = minQuantity;
        MaxQuantity = maxQuantity;
        FeeRate = feeRate;
        MaxLeverage = maxLeverage;
        MaintenanceMarginRate = maintenanceMarginRate;
        IsActive = isActive;
        CreatedAt = createdAt;
    }

    public string Symbol { get; private set; } = string.Empty;

    public string ExternalSymbol { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public AssetType AssetType { get; private set; }

    public string QuoteCurrency { get; private set; } = "USD";

    public decimal TickSize { get; private set; }

    public decimal LotSize { get; private set; }

    public decimal MinQuantity { get; private set; }

    public decimal MaxQuantity { get; private set; }

    public decimal FeeRate { get; private set; }

    public int MaxLeverage { get; private set; } = 20;

    public decimal MaintenanceMarginRate { get; private set; } = 0.005m;

    public bool IsActive { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public void Deactivate() => IsActive = false;

    public Result UpdateFeeRate(decimal feeRate)
    {
        if (feeRate < 0m || feeRate >= 1m)
        {
            return Result.Failure(Error.Validation("instrument.invalid_fee_rate", "Fee rate must be in the range [0, 1)."));
        }

        FeeRate = feeRate;
        return Result.Success();
    }

    public static Result<Instrument> Create(
        string symbol,
        string externalSymbol,
        string name,
        AssetType assetType,
        string quoteCurrency,
        decimal tickSize,
        decimal lotSize,
        decimal minQuantity,
        decimal maxQuantity,
        decimal feeRate,
        DateTimeOffset createdAt,
        int maxLeverage = 20,
        decimal maintenanceMarginRate = 0.005m,
        bool isActive = true) =>
        Create(
            Guid.CreateVersion7(),
            symbol,
            externalSymbol,
            name,
            assetType,
            quoteCurrency,
            tickSize,
            lotSize,
            minQuantity,
            maxQuantity,
            feeRate,
            createdAt,
            maxLeverage,
            maintenanceMarginRate,
            isActive);

    public static Result<Instrument> Create(
        Guid id,
        string symbol,
        string externalSymbol,
        string name,
        AssetType assetType,
        string quoteCurrency,
        decimal tickSize,
        decimal lotSize,
        decimal minQuantity,
        decimal maxQuantity,
        decimal feeRate,
        DateTimeOffset createdAt,
        int maxLeverage = 20,
        decimal maintenanceMarginRate = 0.005m,
        bool isActive = true)
    {
        if (id == Guid.Empty)
        {
            return Error.Validation("instrument.id_required", "Instrument ID cannot be empty.");
        }

        if (string.IsNullOrWhiteSpace(symbol) || symbol.Trim().Length > 20)
        {
            return Error.Validation("instrument.invalid_symbol", "Symbol must be between 1 and 20 characters.");
        }

        if (string.IsNullOrWhiteSpace(externalSymbol) || externalSymbol.Trim().Length > 30)
        {
            return Error.Validation("instrument.invalid_external_symbol", "External symbol must be between 1 and 30 characters.");
        }

        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 120)
        {
            return Error.Validation("instrument.invalid_name", "Name must be between 1 and 120 characters.");
        }

        if (string.IsNullOrWhiteSpace(quoteCurrency) || quoteCurrency.Trim().Length != 3)
        {
            return Error.Validation("instrument.invalid_quote_currency", "Quote currency must be a 3-letter ISO code.");
        }

        if (tickSize <= 0m)
        {
            return Error.Validation("instrument.invalid_tick_size", "Tick size must be greater than zero.");
        }

        if (lotSize <= 0m)
        {
            return Error.Validation("instrument.invalid_lot_size", "Lot size must be greater than zero.");
        }

        if (minQuantity <= 0m)
        {
            return Error.Validation("instrument.invalid_min_quantity", "Minimum quantity must be greater than zero.");
        }

        if (maxQuantity < minQuantity)
        {
            return Error.Validation("instrument.invalid_max_quantity", "Maximum quantity must be greater than or equal to minimum quantity.");
        }

        if (feeRate < 0m || feeRate >= 1m)
        {
            return Error.Validation("instrument.invalid_fee_rate", "Fee rate must be in the range [0, 1).");
        }

        if (maxLeverage is < 1 or > 100)
        {
            return Error.Validation("instrument.invalid_max_leverage", "Max leverage must be between 1 and 100.");
        }

        if (maintenanceMarginRate <= 0m || maintenanceMarginRate >= 1m)
        {
            return Error.Validation("instrument.invalid_maintenance_margin_rate", "Maintenance margin rate must be in the range (0, 1).");
        }

        return Result.Success(new Instrument(
            id,
            symbol.Trim().ToUpperInvariant(),
            externalSymbol.Trim().ToUpperInvariant(),
            name.Trim(),
            assetType,
            quoteCurrency.Trim().ToUpperInvariant(),
            tickSize,
            lotSize,
            minQuantity,
            maxQuantity,
            feeRate,
            maxLeverage,
            maintenanceMarginRate,
            isActive,
            createdAt));
    }
}
