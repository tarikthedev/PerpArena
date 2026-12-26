using FluentValidation;
using PerpArena.Domain.Accounts;
using PerpArena.Domain.Orders;

namespace PerpArena.Application.Modules.Orders;

public sealed class PlaceOrderRequestValidator : AbstractValidator<PlaceOrderRequest>
{
    public PlaceOrderRequestValidator()
    {
        RuleFor(x => x.Symbol)
            .NotEmpty().WithMessage("Symbol is required.")
            .MaximumLength(20).WithMessage("Symbol must not exceed 20 characters.");

        RuleFor(x => x.Side)
            .IsInEnum().WithMessage("Order side must be Buy or Sell.");

        RuleFor(x => x.Type)
            .IsInEnum().WithMessage("Order type must be Market, Limit, StopLoss, or TakeProfit.");

        RuleFor(x => x.Quantity)
            .GreaterThan(0m).WithMessage("Quantity must be greater than zero.");

        When(x => x.Leverage.HasValue, () =>
        {
            RuleFor(x => x.Leverage!.Value)
                .InclusiveBetween(TradingAccount.MinLeverage, TradingAccount.MaxLeverage)
                .WithMessage($"Leverage must be between {TradingAccount.MinLeverage} and {TradingAccount.MaxLeverage}.");
        });

        When(x => x.Type == OrderType.Market, () =>
        {
            RuleFor(x => x.LimitPrice)
                .Null().WithMessage("Market orders must not specify a limit price.");
            RuleFor(x => x.StopPrice)
                .Null().WithMessage("Market orders must not specify a stop price.");
        });

        When(x => x.Type == OrderType.Limit, () =>
        {
            RuleFor(x => x.LimitPrice)
                .NotNull().WithMessage("Limit orders require a limit price.")
                .GreaterThan(0m).WithMessage("Limit price must be greater than zero.");
            RuleFor(x => x.StopPrice)
                .Null().WithMessage("Limit orders must not specify a stop price.");
        });

        When(x => x.Type is OrderType.StopLoss or OrderType.TakeProfit, () =>
        {
            RuleFor(x => x.StopPrice)
                .NotNull().WithMessage("Stop-loss and take-profit orders require a trigger price.")
                .GreaterThan(0m).WithMessage("Trigger price must be greater than zero.");
            RuleFor(x => x.LimitPrice)
                .Null().WithMessage("Stop-loss and take-profit orders must not specify a limit price.");
            RuleFor(x => x.TakeProfitPrice)
                .Null().WithMessage("Attached take-profit price is only supported on Market or Limit entry orders.");
            RuleFor(x => x.StopLossPrice)
                .Null().WithMessage("Attached stop-loss price is only supported on Market or Limit entry orders.");
        });

        When(x => x.TakeProfitPrice.HasValue, () =>
        {
            RuleFor(x => x.TakeProfitPrice!.Value)
                .GreaterThan(0m).WithMessage("Take-profit price must be greater than zero.");
        });

        When(x => x.StopLossPrice.HasValue, () =>
        {
            RuleFor(x => x.StopLossPrice!.Value)
                .GreaterThan(0m).WithMessage("Stop-loss price must be greater than zero.");
        });

        When(x => x.ReduceOnly, () =>
        {
            RuleFor(x => x.TakeProfitPrice)
                .Null().WithMessage("Reduce-only orders cannot attach bracket take-profit levels.");
            RuleFor(x => x.StopLossPrice)
                .Null().WithMessage("Reduce-only orders cannot attach bracket stop-loss levels.");
        });

        When(x => x.TakeProfitPrice.HasValue && x.StopLossPrice.HasValue, () =>
        {
            RuleFor(x => x)
                .Must(x => x.Side == OrderSide.Buy
                    ? x.StopLossPrice!.Value < x.TakeProfitPrice!.Value
                    : x.TakeProfitPrice!.Value < x.StopLossPrice!.Value)
                .WithMessage(x => x.Side == OrderSide.Buy
                    ? "For a Long order, Stop-Loss price must be below Take-Profit price."
                    : "For a Short order, Take-Profit price must be below Stop-Loss price.");
        });
    }
}
