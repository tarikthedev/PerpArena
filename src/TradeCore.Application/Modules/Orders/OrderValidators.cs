using FluentValidation;
using TradeCore.Domain.Accounts;
using TradeCore.Domain.Orders;

namespace TradeCore.Application.Modules.Orders;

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
            .IsInEnum().WithMessage("Order type must be Market, Limit, or StopLoss.");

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

        When(x => x.Type == OrderType.StopLoss, () =>
        {
            RuleFor(x => x.StopPrice)
                .NotNull().WithMessage("Stop-loss orders require a stop price.")
                .GreaterThan(0m).WithMessage("Stop price must be greater than zero.");
            RuleFor(x => x.LimitPrice)
                .Null().WithMessage("Stop-loss orders must not specify a limit price.");
        });
    }
}
