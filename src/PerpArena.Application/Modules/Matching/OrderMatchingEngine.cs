using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PerpArena.Application.Abstractions;
using PerpArena.Application.Events;
using PerpArena.Application.Options;
using PerpArena.Domain.Accounts;
using PerpArena.Domain.Common;
using PerpArena.Domain.MarketData;
using PerpArena.Domain.Orders;
using PerpArena.Domain.Portfolio;
using PerpArena.Domain.Services;

namespace PerpArena.Application.Modules.Matching;

public sealed class OrderMatchingEngine : IOrderMatchingEngine
{
    private readonly IInstrumentRepository _instrumentRepository;
    private readonly IMatchingRepository _matchingRepository;
    private readonly IAccountRepository _accountRepository;
    private readonly IRowLocker _rowLocker;
    private readonly ITransactionRunner _transactionRunner;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IMarketDataProvider _marketDataProvider;
    private readonly IOutboxWriter _outboxWriter;
    private readonly IFeeCalculator _feeCalculator;
    private readonly IClock _clock;
    private readonly TradingOptions _tradingOptions;
    private readonly ILogger<OrderMatchingEngine> _logger;

    public OrderMatchingEngine(
        IInstrumentRepository instrumentRepository,
        IMatchingRepository matchingRepository,
        IAccountRepository accountRepository,
        IRowLocker rowLocker,
        ITransactionRunner transactionRunner,
        IUnitOfWork unitOfWork,
        IMarketDataProvider marketDataProvider,
        IOutboxWriter outboxWriter,
        IFeeCalculator feeCalculator,
        IClock clock,
        IOptions<TradingOptions> tradingOptions,
        ILogger<OrderMatchingEngine> logger)
    {
        _instrumentRepository = instrumentRepository;
        _matchingRepository = matchingRepository;
        _accountRepository = accountRepository;
        _rowLocker = rowLocker;
        _transactionRunner = transactionRunner;
        _unitOfWork = unitOfWork;
        _marketDataProvider = marketDataProvider;
        _outboxWriter = outboxWriter;
        _feeCalculator = feeCalculator;
        _clock = clock;
        _tradingOptions = tradingOptions.Value;
        _logger = logger;
    }

    public async Task<MatchCycleResult> ProcessInstrumentAsync(
        Guid instrumentId,
        CancellationToken cancellationToken = default)
    {
        var instrument = await _instrumentRepository.GetByIdAsync(instrumentId, cancellationToken);
        if (instrument is null || !instrument.IsActive)
        {
            return new MatchCycleResult(instrumentId, string.Empty, 0, 0, 0, HasRemainingWork: false);
        }

        var now = _clock.UtcNow;
        var maxAge = TimeSpan.FromSeconds(_tradingOptions.MarketDataMaxStalenessSeconds);
        var snapshot = _marketDataProvider.GetQuoteSnapshot(instrument.Symbol);
        if (snapshot is null || snapshot.Quote.IsStale(now, maxAge))
        {
            return new MatchCycleResult(instrument.Id, instrument.Symbol, 0, 0, 0, HasRemainingWork: true);
        }

        // Phase A: Stop-Loss Triggers
        var triggeredCount = await ProcessStopLossTriggersAsync(instrument, snapshot.Quote, cancellationToken);

        // Phase B: Open Orders (Long / Short / Close / Flip / Reduce-Only)
        var (tradesExecuted, rejectedCount) = await ProcessOpenOrdersAsync(instrument, snapshot, cancellationToken);

        // Phase C: Cross-Margin Automatic Liquidation check on accounts holding this symbol
        var liquidatedCount = await ProcessLiquidationsForInstrumentAsync(instrument, cancellationToken);

        var hasRemainingWork = await _matchingRepository.HasActiveWorkForInstrumentAsync(instrument.Id, cancellationToken);

        if (triggeredCount > 0 || tradesExecuted > 0 || rejectedCount > 0 || liquidatedCount > 0)
        {
            _logger.LogInformation(
                "Matching cycle completed for {Symbol}: Triggered={Triggered}, Trades={Trades}, Rejected={Rejected}, Liquidated={Liquidated}. Bid={Bid}, Ask={Ask}, Mark={Mark}.",
                instrument.Symbol,
                triggeredCount,
                tradesExecuted,
                rejectedCount,
                liquidatedCount,
                snapshot.Quote.BidPrice,
                snapshot.Quote.AskPrice,
                snapshot.Quote.EffectiveMarkPrice);
        }

        return new MatchCycleResult(instrument.Id, instrument.Symbol, triggeredCount, tradesExecuted, rejectedCount, hasRemainingWork);
    }

    private async Task<int> ProcessStopLossTriggersAsync(
        Instrument instrument,
        MarketQuote quote,
        CancellationToken cancellationToken)
    {
        var candidates = await _matchingRepository.GetPendingStopCandidatesAsync(
            instrument.Id,
            quote.BidPrice,
            quote.AskPrice,
            cancellationToken);

        var triggered = 0;

        foreach (var candidate in candidates.OrderBy(c => c.SequenceNumber))
        {
            var outcome = await _transactionRunner.ExecuteInTransactionAsync<Result<bool>>(async ct =>
            {
                // Global lock order: TradingAccount -> Order
                var account = await _rowLocker.LockAccountAsync(candidate.AccountId, ct);
                if (account is null)
                {
                    return Result.Success(false);
                }

                var order = await _rowLocker.LockOrderAsync(candidate.OrderId, ct);
                if (order is null ||
                    order.Status != OrderStatus.PendingTrigger ||
                    order.Type is not (OrderType.StopLoss or OrderType.TakeProfit) ||
                    !order.StopPrice.HasValue)
                {
                    return Result.Success(false);
                }

                var shouldTrigger = order.Type == OrderType.StopLoss
                    ? (order.Side == OrderSide.Sell
                        ? quote.BidPrice <= order.StopPrice.Value
                        : quote.AskPrice >= order.StopPrice.Value)
                    : (order.Side == OrderSide.Sell
                        ? quote.BidPrice >= order.StopPrice.Value
                        : quote.AskPrice <= order.StopPrice.Value);

                if (!shouldTrigger)
                {
                    return Result.Success(false);
                }

                var now = _clock.UtcNow;
                var triggerResult = order.Trigger(now);
                if (triggerResult.IsFailure)
                {
                    return triggerResult.Error;
                }

                EnqueueOrderUpdated(order, instrument.Symbol, now);
                await _unitOfWork.SaveChangesAsync(ct);

                return Result.Success(true);
            }, cancellationToken);

            if (outcome.IsSuccess && outcome.Value)
            {
                triggered++;
            }
        }

        return triggered;
    }

    private async Task<(int TradesExecuted, int RejectedCount)> ProcessOpenOrdersAsync(
        Instrument instrument,
        QuoteSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        var quote = snapshot.Quote;
        var candidates = await _matchingRepository.GetEligibleOpenCandidatesAsync(
            instrument.Id,
            quote.BidPrice,
            quote.AskPrice,
            cancellationToken);

        if (candidates.Count == 0)
        {
            return (0, 0);
        }

        var buyQueue = candidates
            .Where(c => c.Side == OrderSide.Buy)
            .OrderBy(c => c.Type == OrderType.Limit ? 1 : 0)
            .ThenByDescending(c => c.LimitPrice ?? decimal.MaxValue)
            .ThenBy(c => c.SequenceNumber)
            .ToList();

        var sellQueue = candidates
            .Where(c => c.Side == OrderSide.Sell)
            .OrderBy(c => c.Type == OrderType.Limit ? 1 : 0)
            .ThenBy(c => c.LimitPrice ?? 0m)
            .ThenBy(c => c.SequenceNumber)
            .ToList();

        var tradesExecuted = 0;
        var rejectedCount = 0;

        foreach (var candidate in buyQueue)
        {
            var freshSnapshot = _marketDataProvider.GetQuoteSnapshot(instrument.Symbol);
            if (freshSnapshot is null || freshSnapshot.Sequence != snapshot.Sequence || freshSnapshot.RemainingAskVolume < instrument.LotSize)
            {
                break;
            }

            var step = await MatchCandidateAsync(
                instrument,
                candidate,
                OrderSide.Buy,
                quote.AskPrice,
                snapshot.Sequence,
                freshSnapshot.RemainingAskVolume,
                cancellationToken);

            if (step.FilledQuantity > 0m) tradesExecuted++;
            if (step.WasRejected) rejectedCount++;
        }

        foreach (var candidate in sellQueue)
        {
            var freshSnapshot = _marketDataProvider.GetQuoteSnapshot(instrument.Symbol);
            if (freshSnapshot is null || freshSnapshot.Sequence != snapshot.Sequence || freshSnapshot.RemainingBidVolume < instrument.LotSize)
            {
                break;
            }

            var step = await MatchCandidateAsync(
                instrument,
                candidate,
                OrderSide.Sell,
                quote.BidPrice,
                snapshot.Sequence,
                freshSnapshot.RemainingBidVolume,
                cancellationToken);

            if (step.FilledQuantity > 0m) tradesExecuted++;
            if (step.WasRejected) rejectedCount++;
        }

        return (tradesExecuted, rejectedCount);
    }

    private async Task<OrderMatchOutcome> MatchCandidateAsync(
        Instrument instrument,
        OrderMatchCandidate candidate,
        OrderSide side,
        decimal executionPrice,
        long quoteSequence,
        decimal availableLiquidity,
        CancellationToken cancellationToken)
    {
        var result = await _transactionRunner.ExecuteInTransactionAsync<Result<OrderMatchOutcome>>(async ct =>
        {
            // Mandatory global lock order: TradingAccount -> Position -> Order
            var account = await _rowLocker.LockAccountAsync(candidate.AccountId, ct);
            if (account is null)
            {
                return Result.Success(OrderMatchOutcome.Skipped);
            }

            var position = await _rowLocker.LockPositionAsync(candidate.AccountId, instrument.Id, ct);
            var activeOrderIds = await _matchingRepository.GetActiveOrderIdsForAccountInstrumentAsync(candidate.AccountId, instrument.Id, ct);
            var orderIdsToLock = activeOrderIds.Append(candidate.OrderId).Distinct().ToArray();
            var lockedOrders = await _rowLocker.LockOrdersByIdsAsync(orderIdsToLock, ct);
            var order = lockedOrders.FirstOrDefault(o => o.Id == candidate.OrderId);

            if (order is null || order.Status is not (OrderStatus.Open or OrderStatus.PartiallyFilled))
            {
                return Result.Success(OrderMatchOutcome.Skipped);
            }

            if (order.Type == OrderType.Limit && order.LimitPrice.HasValue)
            {
                if (side == OrderSide.Buy && executionPrice > order.LimitPrice.Value)
                {
                    return Result.Success(OrderMatchOutcome.Skipped);
                }
                if (side == OrderSide.Sell && executionPrice < order.LimitPrice.Value)
                {
                    return Result.Success(OrderMatchOutcome.Skipped);
                }
            }

            var now = _clock.UtcNow;

            // Enforce Reduce-Only invariant strictly at execution time.
            var maxFillQty = order.RemainingQuantity;
            if (order.ReduceOnly)
            {
                var hasOpposite = position is not null && position.IsOpen &&
                    ((position.NetQuantity > 0m && side == OrderSide.Sell) ||
                     (position.NetQuantity < 0m && side == OrderSide.Buy));

                if (!hasOpposite)
                {
                    var rejectResult = order.Reject(
                        "Reduce-only order cancelled: no opposite position remains to reduce.",
                        now);
                    if (rejectResult.IsFailure) return rejectResult.Error;

                    EnqueueOrderUpdated(order, instrument.Symbol, now);
                    await _unitOfWork.SaveChangesAsync(ct);
                    return Result.Success(new OrderMatchOutcome(0m, WasRejected: true));
                }

                maxFillQty = Math.Min(maxFillQty, position!.AbsoluteQuantity);
            }

            var fillQty = ComputeQuantizedFillQuantity(maxFillQty, availableLiquidity, instrument.LotSize);
            if (fillQty <= 0m)
            {
                return Result.Success(OrderMatchOutcome.Skipped);
            }

            var newRemainingQty = checked(order.RemainingQuantity - fillQty);
            var reserveStepResult = order.ReduceOnly
                ? Result.Success(new OrderReserveStep(0m, 0m))
                : FuturesMarginCalculator.CalculateOrderReserveStep(
                    order.RemainingReservedAmount,
                    newRemainingQty,
                    order.EffectiveCapPrice ?? executionPrice,
                    order.Leverage,
                    instrument.FeeRate);

            if (reserveStepResult.IsFailure)
            {
                return reserveStepResult.Error;
            }

            var reserveStep = reserveStepResult.Value;
            var grossNotional = MoneyMath.FloorToScale(checked(fillQty * executionPrice));
            var feeAmount = _feeCalculator.CalculateFee(grossNotional, instrument.FeeRate);

            // Preview required position margin for open/increase leg so slippage cap breach cleanly rejects.
            var existingNet = position?.NetQuantity ?? 0m;
            var signedFill = side == OrderSide.Buy ? fillQty : -fillQty;
            var isPureOpenOrIncrease =
                existingNet == 0m ||
                (existingNet > 0m && signedFill > 0m) ||
                (existingNet < 0m && signedFill < 0m);

            if (!order.ReduceOnly && isPureOpenOrIncrease)
            {
                var requiredMargin = MoneyMath.CeilingToScale(checked(fillQty * executionPrice) / order.Leverage);
                if (checked(requiredMargin + feeAmount) > checked(account.AvailableBalance + reserveStep.ReserveToConsume) ||
                    (order.Type != OrderType.Limit && checked(requiredMargin + feeAmount) > reserveStep.ReserveToConsume))
                {
                    return await RejectAndReleaseOrderAsync(
                        account,
                        order,
                        instrument.Symbol,
                        $"Execution price ({executionPrice.ToString(CultureInfo.InvariantCulture)}) exceeded reserved margin cap.",
                        now,
                        ct);
                }
            }

            if (position is null)
            {
                var posResult = Position.Create(account.Id, instrument.Id, now, order.Leverage);
                if (posResult.IsFailure) return posResult.Error;
                position = posResult.Value;
                _matchingRepository.AddPosition(position);
            }

            var posFillResult = position.ApplyFuturesFill(
                side,
                fillQty,
                executionPrice,
                order.Leverage,
                feeAmount,
                now);
            if (posFillResult.IsFailure)
            {
                return posFillResult.Error;
            }

            var pf = posFillResult.Value;

            // Step 1: Release order margin consumed by this fill back to AvailableBalance.
            if (reserveStep.ReserveToConsume > 0m)
            {
                var relRes = account.ReleaseFunds(reserveStep.ReserveToConsume, now);
                if (relRes.IsFailure) return relRes.Error;

                AddLedgerOrThrow(
                    account,
                    LedgerEntryType.OrderMarginRelease,
                    availableDelta: reserveStep.ReserveToConsume,
                    reservedDelta: -reserveStep.ReserveToConsume,
                    positionMarginDelta: 0m,
                    LedgerReferenceType.Order,
                    order.Id,
                    now,
                    $"Released order margin for {instrument.Symbol} fill.");
            }

            // Step 2: Release position margin freed by closing/reducing/flipping.
            if (pf.ReleasedPositionMargin > 0m)
            {
                var relPosRes = account.ReleasePositionMargin(pf.ReleasedPositionMargin, now);
                if (relPosRes.IsFailure) return relPosRes.Error;

                AddLedgerOrThrow(
                    account,
                    LedgerEntryType.PositionMarginRelease,
                    availableDelta: pf.ReleasedPositionMargin,
                    reservedDelta: 0m,
                    positionMarginDelta: -pf.ReleasedPositionMargin,
                    LedgerReferenceType.Order,
                    order.Id,
                    now,
                    $"Released position margin for {instrument.Symbol} {(pf.DidFlip ? "flip close" : "close")}.");
            }

            // Step 3: Apply realized PnL and trading fee.
            if (pf.RawRealizedPnl != 0m)
            {
                var pnlAbsRes = account.ApplyRealizedPnl(pf.RawRealizedPnl, now);
                if (pnlAbsRes.IsFailure) return pnlAbsRes.Error;

                var absorption = pnlAbsRes.Value;
                var effectiveDelta = checked(pf.RawRealizedPnl + absorption);

                AddLedgerOrThrow(
                    account,
                    pf.RawRealizedPnl > 0m ? LedgerEntryType.RealizedPnlCredit : LedgerEntryType.RealizedPnlDebit,
                    availableDelta: effectiveDelta,
                    reservedDelta: 0m,
                    positionMarginDelta: 0m,
                    LedgerReferenceType.Order,
                    order.Id,
                    now,
                    $"Realized PnL on {instrument.Symbol} ({pf.ClosedQuantity.ToString(CultureInfo.InvariantCulture)} @ {executionPrice.ToString(CultureInfo.InvariantCulture)}).");

                if (absorption > 0m)
                {
                    AddLedgerOrThrow(
                        account,
                        LedgerEntryType.LiquidationInsuranceAbsorption,
                        availableDelta: 0m,
                        reservedDelta: 0m,
                        positionMarginDelta: 0m,
                        LedgerReferenceType.System,
                        order.Id,
                        now,
                        $"Insurance fund absorbed negative equity deficit of {absorption.ToString(CultureInfo.InvariantCulture)} USD.");
                }
            }

            if (feeAmount > 0m)
            {
                var feeRes = account.ChargeFee(feeAmount, now);
                if (feeRes.IsFailure) return feeRes.Error;

                var feeAbsorption = feeRes.Value;
                var feeDelta = checked(-feeAmount + feeAbsorption);
                AddLedgerOrThrow(
                    account,
                    LedgerEntryType.FeeCharge,
                    availableDelta: feeDelta,
                    reservedDelta: 0m,
                    positionMarginDelta: 0m,
                    LedgerReferenceType.Order,
                    order.Id,
                    now,
                    $"Trading fee for {instrument.Symbol} fill.");
            }

            // Step 4: Lock initial margin for opened / increased / flipped-new leg.
            if (pf.AddedPositionMargin > 0m)
            {
                if (account.AvailableBalance < pf.AddedPositionMargin)
                {
                    return Error.BusinessRule(
                        "account.insufficient_margin",
                        $"Insufficient available margin ({account.AvailableBalance}) to open {pf.AddedPositionMargin} position margin.");
                }

                var lockRes = account.LockPositionMargin(pf.AddedPositionMargin, now);
                if (lockRes.IsFailure) return lockRes.Error;

                AddLedgerOrThrow(
                    account,
                    LedgerEntryType.PositionMarginLock,
                    availableDelta: -pf.AddedPositionMargin,
                    reservedDelta: 0m,
                    positionMarginDelta: pf.AddedPositionMargin,
                    LedgerReferenceType.Order,
                    order.Id,
                    now,
                    $"Locked {order.Leverage}x initial margin for {pf.OpenedQuantity.ToString(CultureInfo.InvariantCulture)} {instrument.Symbol}.");
            }

            var fillOrderResult = order.ApplyFill(fillQty, executionPrice, reserveStep.NewRemainingReserved, now);
            if (fillOrderResult.IsFailure) return fillOrderResult.Error;

            var tradeResult = Trade.Create(
                order.Id,
                account.Id,
                instrument.Id,
                side,
                executionPrice,
                fillQty,
                grossNotional,
                feeAmount,
                pf.NetRealizedPnl,
                now,
                isLiquidation: false);
            if (tradeResult.IsFailure) return tradeResult.Error;

            var trade = tradeResult.Value;
            _matchingRepository.AddTrade(trade);

            // 1. OCO sibling cancellation: if this filled order belongs to an OCO group, cancel active siblings.
            if (order.OcoGroupId.HasValue)
            {
                foreach (var sibling in lockedOrders.Where(o =>
                             o.Id != order.Id &&
                             o.OcoGroupId == order.OcoGroupId &&
                             o.IsActive))
                {
                    var cancelRes = sibling.Cancel(now);
                    if (cancelRes.IsFailure) return cancelRes.Error;
                    if (cancelRes.Value > 0m)
                    {
                        var relSib = account.ReleaseFunds(cancelRes.Value, now);
                        if (relSib.IsFailure) return relSib.Error;
                        AddLedgerOrThrow(
                            account,
                            LedgerEntryType.OrderCancelRelease,
                            availableDelta: cancelRes.Value,
                            reservedDelta: -cancelRes.Value,
                            positionMarginDelta: 0m,
                            LedgerReferenceType.Order,
                            sibling.Id,
                            now,
                            $"Released order margin after OCO cancellation on {instrument.Symbol}.");
                    }

                    EnqueueOrderUpdated(sibling, instrument.Symbol, now);
                }
            }

            // 2. Flat-position cleanup: cancel orphaned reduce-only TP/SL orders when position reaches 0.
            if (!position.IsOpen)
            {
                foreach (var orphan in lockedOrders.Where(o =>
                             o.Id != order.Id &&
                             o.IsActive &&
                             o.ReduceOnly &&
                             o.Type is OrderType.StopLoss or OrderType.TakeProfit))
                {
                    var cancelRes = orphan.Cancel(now);
                    if (cancelRes.IsFailure) return cancelRes.Error;
                    EnqueueOrderUpdated(orphan, instrument.Symbol, now);
                }
            }

            // 3. Bracket child spawning: attach reduce-only TP and/or SL orders for entry fills.
            if (!order.ReduceOnly && (order.TakeProfitPrice.HasValue || order.StopLossPrice.HasValue) && position.IsOpen)
            {
                var positionMatchesEntry =
                    (order.Side == OrderSide.Buy && position.NetQuantity > 0m) ||
                    (order.Side == OrderSide.Sell && position.NetQuantity < 0m);

                if (positionMatchesEntry)
                {
                    var bracketQty = Math.Min(fillQty, position.AbsoluteQuantity);
                    if (bracketQty > 0m)
                    {
                        var closeSide = order.Side == OrderSide.Buy ? OrderSide.Sell : OrderSide.Buy;
                        Guid? ocoGroupId = order.TakeProfitPrice.HasValue && order.StopLossPrice.HasValue
                            ? Guid.CreateVersion7()
                            : null;

                        if (order.TakeProfitPrice.HasValue)
                        {
                            var tpRes = Order.Create(
                                account.Id,
                                instrument.Id,
                                closeSide,
                                OrderType.TakeProfit,
                                bracketQty,
                                limitPrice: null,
                                stopPrice: order.TakeProfitPrice.Value,
                                effectiveCapPrice: null,
                                initialReservedAmount: 0m,
                                idempotencyKey: $"tp-{order.Id:N}-{trade.Id:N}",
                                now,
                                leverage: position.Leverage,
                                reduceOnly: true,
                                isLiquidation: false,
                                parentOrderId: order.Id,
                                ocoGroupId: ocoGroupId);
                            if (tpRes.IsFailure) return tpRes.Error;
                            _matchingRepository.AddOrder(tpRes.Value);
                            EnqueueOrderUpdated(tpRes.Value, instrument.Symbol, now);
                        }

                        if (order.StopLossPrice.HasValue)
                        {
                            var slRes = Order.Create(
                                account.Id,
                                instrument.Id,
                                closeSide,
                                OrderType.StopLoss,
                                bracketQty,
                                limitPrice: null,
                                stopPrice: order.StopLossPrice.Value,
                                effectiveCapPrice: null,
                                initialReservedAmount: 0m,
                                idempotencyKey: $"sl-{order.Id:N}-{trade.Id:N}",
                                now,
                                leverage: position.Leverage,
                                reduceOnly: true,
                                isLiquidation: false,
                                parentOrderId: order.Id,
                                ocoGroupId: ocoGroupId);
                            if (slRes.IsFailure) return slRes.Error;
                            _matchingRepository.AddOrder(slRes.Value);
                            EnqueueOrderUpdated(slRes.Value, instrument.Symbol, now);
                        }
                    }
                }
            }

            EnqueueOrderUpdated(order, instrument.Symbol, now);
            EnqueueTradeExecuted(trade, instrument.Symbol);
            EnqueueBalanceUpdated(account, now);
            EnqueuePositionUpdated(position, instrument.Symbol, now);

            await _unitOfWork.SaveChangesAsync(ct);

            if (!_marketDataProvider.TryConsumeLiquidity(instrument.Symbol, quoteSequence, side, fillQty))
            {
                return Error.Conflict("market_data.liquidity_exhausted", "Tick liquidity was already consumed.");
            }

            return Result.Success(new OrderMatchOutcome(fillQty, WasRejected: false));
        }, cancellationToken);

        return result.IsSuccess ? result.Value : OrderMatchOutcome.Skipped;
    }

    private async Task<int> ProcessLiquidationsForInstrumentAsync(
        Instrument instrument,
        CancellationToken cancellationToken)
    {
        var accountIds = await _matchingRepository.GetAccountIdsWithOpenPositionAsync(instrument.Id, cancellationToken);
        if (accountIds.Count == 0)
        {
            return 0;
        }

        var liquidatedCount = 0;

        foreach (var accountId in accountIds)
        {
            var outcome = await _transactionRunner.ExecuteInTransactionAsync<Result<bool>>(async ct =>
            {
                // Strict global lock order: TradingAccount -> All Positions (InstrumentId ASC) -> All Active Orders (Id ASC)
                var account = await _rowLocker.LockAccountAsync(accountId, ct);
                if (account is null)
                {
                    return Result.Success(false);
                }

                var positions = await _rowLocker.LockAllAccountPositionsAsync(accountId, ct);
                var openPositions = positions.Where(p => p.IsOpen).ToList();
                if (openPositions.Count == 0)
                {
                    return Result.Success(false);
                }

                var instrumentIds = openPositions.Select(p => p.InstrumentId).Distinct().ToArray();
                var instrumentsMap = await _instrumentRepository.GetByIdsAsync(instrumentIds, ct);

                var totalUnrealizedPnl = 0m;
                var totalMaintenanceMargin = 0m;

                foreach (var pos in openPositions)
                {
                    if (!instrumentsMap.TryGetValue(pos.InstrumentId, out var posInst))
                    {
                        return Result.Success(false);
                    }

                    var quote = _marketDataProvider.GetLatestQuote(posInst.Symbol);
                    if (quote is null)
                    {
                        return Result.Success(false);
                    }

                    var markPrice = quote.EffectiveMarkPrice;
                    totalUnrealizedPnl = checked(totalUnrealizedPnl + pos.CalculateUnrealizedPnl(markPrice));
                    totalMaintenanceMargin = checked(totalMaintenanceMargin + FuturesMarginCalculator.CalculateMaintenanceMargin(
                        pos.AbsoluteQuantity,
                        markPrice,
                        posInst.MaintenanceMarginRate));
                }

                var equity = checked(account.TotalBalance + totalUnrealizedPnl);
                if (equity > totalMaintenanceMargin)
                {
                    return Result.Success(false);
                }

                var now = _clock.UtcNow;
                var activeOrders = await _rowLocker.LockAllActiveAccountOrdersAsync(accountId, ct);
                var orderInstrumentIds = activeOrders.Select(o => o.InstrumentId).Distinct().ToArray();
                var allSymbols = orderInstrumentIds.Length > 0
                    ? await _instrumentRepository.GetSymbolsByIdsAsync(orderInstrumentIds, ct)
                    : new Dictionary<Guid, string>();

                // Cancel all active orders first and release their reserved order margin.
                var cancelledOrdersCount = 0;
                foreach (var activeOrder in activeOrders)
                {
                    var cancelResult = activeOrder.Cancel(now);
                    if (cancelResult.IsFailure) return cancelResult.Error;

                    var released = cancelResult.Value;
                    if (released > 0m)
                    {
                        var relRes = account.ReleaseFunds(released, now);
                        if (relRes.IsFailure) return relRes.Error;

                        AddLedgerOrThrow(
                            account,
                            LedgerEntryType.OrderCancelRelease,
                            availableDelta: released,
                            reservedDelta: -released,
                            positionMarginDelta: 0m,
                            LedgerReferenceType.Liquidation,
                            activeOrder.Id,
                            now,
                            "Cancelled active order during cross-margin liquidation.");
                    }

                    EnqueueOrderUpdated(activeOrder, allSymbols.GetValueOrDefault(activeOrder.InstrumentId, string.Empty), now);
                    cancelledOrdersCount++;
                }

                // Liquidate every open position atomically at current executable market price.
                var totalRealizedPnl = 0m;
                var totalInsuranceAbsorption = 0m;
                var positionsClosedCount = 0;

                foreach (var pos in openPositions)
                {
                    var posInst = instrumentsMap[pos.InstrumentId];
                    var quote = _marketDataProvider.GetLatestQuote(posInst.Symbol)!;
                    var closeSide = pos.NetQuantity > 0m ? OrderSide.Sell : OrderSide.Buy;
                    var closeQty = pos.AbsoluteQuantity;
                    var closePrice = closeSide == OrderSide.Sell ? quote.BidPrice : quote.AskPrice;
                    if (closePrice <= 0m) closePrice = quote.EffectiveMarkPrice;

                    var liqOrderResult = Order.Create(
                        account.Id,
                        posInst.Id,
                        closeSide,
                        OrderType.Market,
                        closeQty,
                        limitPrice: null,
                        stopPrice: null,
                        effectiveCapPrice: null,
                        initialReservedAmount: 0m,
                        idempotencyKey: $"liq-{account.Id:N}-{posInst.Symbol}-{now.ToUnixTimeMilliseconds()}",
                        now,
                        leverage: pos.Leverage,
                        reduceOnly: true,
                        isLiquidation: true);
                    if (liqOrderResult.IsFailure) return liqOrderResult.Error;

                    var liqOrder = liqOrderResult.Value;
                    _matchingRepository.AddOrder(liqOrder);

                    var grossNotional = MoneyMath.FloorToScale(checked(closeQty * closePrice));
                    var feeAmount = _feeCalculator.CalculateFee(grossNotional, posInst.FeeRate);

                    var posFillResult = pos.ApplyFuturesFill(closeSide, closeQty, closePrice, pos.Leverage, feeAmount, now);
                    if (posFillResult.IsFailure) return posFillResult.Error;

                    var pf = posFillResult.Value;

                    if (pf.ReleasedPositionMargin > 0m)
                    {
                        var relPosRes = account.ReleasePositionMargin(pf.ReleasedPositionMargin, now);
                        if (relPosRes.IsFailure) return relPosRes.Error;

                        AddLedgerOrThrow(
                            account,
                            LedgerEntryType.PositionMarginRelease,
                            availableDelta: pf.ReleasedPositionMargin,
                            reservedDelta: 0m,
                            positionMarginDelta: -pf.ReleasedPositionMargin,
                            LedgerReferenceType.Liquidation,
                            liqOrder.Id,
                            now,
                            $"Released position margin on {posInst.Symbol} liquidation.");
                    }

                    if (pf.RawRealizedPnl != 0m)
                    {
                        var pnlAbsRes = account.ApplyRealizedPnl(pf.RawRealizedPnl, now);
                        if (pnlAbsRes.IsFailure) return pnlAbsRes.Error;

                        var absorption = pnlAbsRes.Value;
                        totalInsuranceAbsorption = checked(totalInsuranceAbsorption + absorption);
                        var delta = checked(pf.RawRealizedPnl + absorption);

                        AddLedgerOrThrow(
                            account,
                            pf.RawRealizedPnl > 0m ? LedgerEntryType.RealizedPnlCredit : LedgerEntryType.RealizedPnlDebit,
                            availableDelta: delta,
                            reservedDelta: 0m,
                            positionMarginDelta: 0m,
                            LedgerReferenceType.Liquidation,
                            liqOrder.Id,
                            now,
                            $"Liquidation realized PnL for {posInst.Symbol}.");

                        if (absorption > 0m)
                        {
                            AddLedgerOrThrow(
                                account,
                                LedgerEntryType.LiquidationInsuranceAbsorption,
                                availableDelta: 0m,
                                reservedDelta: 0m,
                                positionMarginDelta: 0m,
                                LedgerReferenceType.Liquidation,
                                liqOrder.Id,
                                now,
                                $"Insurance fund absorbed {absorption.ToString(CultureInfo.InvariantCulture)} USD deficit during {posInst.Symbol} liquidation.");
                        }
                    }

                    if (feeAmount > 0m)
                    {
                        var feeRes = account.ChargeFee(feeAmount, now);
                        if (feeRes.IsFailure) return feeRes.Error;

                        var feeAbsorption = feeRes.Value;
                        totalInsuranceAbsorption = checked(totalInsuranceAbsorption + feeAbsorption);
                        AddLedgerOrThrow(
                            account,
                            LedgerEntryType.FeeCharge,
                            availableDelta: checked(-feeAmount + feeAbsorption),
                            reservedDelta: 0m,
                            positionMarginDelta: 0m,
                            LedgerReferenceType.Liquidation,
                            liqOrder.Id,
                            now,
                            $"Liquidation fee for {posInst.Symbol}.");
                    }

                    var fillOrderRes = liqOrder.ApplyFill(closeQty, closePrice, 0m, now);
                    if (fillOrderRes.IsFailure) return fillOrderRes.Error;

                    var tradeRes = Trade.Create(
                        liqOrder.Id,
                        account.Id,
                        posInst.Id,
                        closeSide,
                        closePrice,
                        closeQty,
                        grossNotional,
                        feeAmount,
                        pf.NetRealizedPnl,
                        now,
                        isLiquidation: true);
                    if (tradeRes.IsFailure) return tradeRes.Error;

                    var trade = tradeRes.Value;
                    _matchingRepository.AddTrade(trade);

                    totalRealizedPnl = checked(totalRealizedPnl + pf.NetRealizedPnl);
                    positionsClosedCount++;

                    EnqueueOrderUpdated(liqOrder, posInst.Symbol, now);
                    EnqueueTradeExecuted(trade, posInst.Symbol);
                    EnqueuePositionUpdated(pos, posInst.Symbol, now);
                }

                EnqueueBalanceUpdated(account, now);
                _outboxWriter.Enqueue(
                    TradingEventTypes.AccountLiquidated,
                    EventGroups.Account(account.Id),
                    new AccountLiquidatedEvent(
                        account.Id,
                        positionsClosedCount,
                        cancelledOrdersCount,
                        totalRealizedPnl,
                        totalInsuranceAbsorption,
                        account.TotalBalance,
                        now),
                    now);

                await _unitOfWork.SaveChangesAsync(ct);

                _logger.LogWarning(
                    "LIQUIDATED AccountId={AccountId}: Closed={Closed} positions, Cancelled={Cancelled} orders, RealizedPnL={PnL}, InsuranceAbsorption={Absorption}, RemainingWallet={Wallet}.",
                    account.Id,
                    positionsClosedCount,
                    cancelledOrdersCount,
                    totalRealizedPnl,
                    totalInsuranceAbsorption,
                    account.TotalBalance);

                return Result.Success(true);
            }, cancellationToken);

            if (outcome.IsSuccess && outcome.Value)
            {
                liquidatedCount++;
            }
        }

        return liquidatedCount;
    }

    private async Task<Result<OrderMatchOutcome>> RejectAndReleaseOrderAsync(
        TradingAccount account,
        Order order,
        string symbol,
        string reason,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var rejectResult = order.Reject(reason, now);
        if (rejectResult.IsFailure) return rejectResult.Error;

        var released = rejectResult.Value;
        if (released > 0m)
        {
            var relRes = account.ReleaseFunds(released, now);
            if (relRes.IsFailure) return relRes.Error;

            AddLedgerOrThrow(
                account,
                LedgerEntryType.OrderRejectRelease,
                availableDelta: released,
                reservedDelta: -released,
                positionMarginDelta: 0m,
                LedgerReferenceType.Order,
                order.Id,
                now,
                $"Released reserved order margin after rejecting {symbol} order.");
            EnqueueBalanceUpdated(account, now);
        }

        EnqueueOrderUpdated(order, symbol, now);
        await _unitOfWork.SaveChangesAsync(ct);
        return Result.Success(new OrderMatchOutcome(0m, WasRejected: true));
    }

    private void AddLedgerOrThrow(
        TradingAccount account,
        LedgerEntryType entryType,
        decimal availableDelta,
        decimal reservedDelta,
        decimal positionMarginDelta,
        LedgerReferenceType referenceType,
        Guid referenceId,
        DateTimeOffset createdAt,
        string description)
    {
        var result = LedgerEntry.Create(
            account.Id,
            entryType,
            availableDelta,
            reservedDelta,
            positionMarginDelta,
            account.AvailableBalance,
            account.ReservedBalance,
            account.PositionMargin,
            referenceType,
            referenceId,
            createdAt,
            description);

        if (result.IsFailure)
        {
            throw new InvalidOperationException($"Failed to create ledger entry ({entryType}): {result.Error.Message}");
        }

        _accountRepository.AddLedgerEntry(result.Value);
    }

    private static decimal ComputeQuantizedFillQuantity(
        decimal orderRemainingQuantity,
        decimal availableLiquidity,
        decimal lotSize)
    {
        var raw = Math.Min(orderRemainingQuantity, availableLiquidity);
        if (raw <= 0m) return 0m;
        if (raw >= orderRemainingQuantity) return orderRemainingQuantity;
        var lots = Math.Floor(raw / lotSize);
        return checked(lots * lotSize);
    }

    private void EnqueueOrderUpdated(Order order, string symbol, DateTimeOffset now) =>
        _outboxWriter.Enqueue(
            TradingEventTypes.OrderUpdated,
            EventGroups.Account(order.AccountId),
            new OrderUpdatedEvent(
                order.Id,
                order.AccountId,
                order.InstrumentId,
                symbol,
                order.Side.ToString(),
                order.Type.ToString(),
                order.Status.ToString(),
                order.Quantity,
                order.FilledQuantity,
                order.RemainingQuantity,
                order.Leverage,
                order.ReduceOnly,
                order.IsLiquidation,
                order.AverageFillPrice,
                order.RejectionReason,
                now),
            now);

    private void EnqueueTradeExecuted(Trade trade, string symbol) =>
        _outboxWriter.Enqueue(
            TradingEventTypes.TradeExecuted,
            EventGroups.Account(trade.AccountId),
            new TradeExecutedEvent(
                trade.Id,
                trade.OrderId,
                trade.AccountId,
                trade.InstrumentId,
                symbol,
                trade.Side.ToString(),
                trade.ExecutionPrice,
                trade.Quantity,
                trade.GrossAmount,
                trade.FeeAmount,
                trade.RealizedPnl,
                trade.IsLiquidation,
                trade.ExecutedAt),
            trade.ExecutedAt);

    private void EnqueueBalanceUpdated(TradingAccount account, DateTimeOffset now) =>
        _outboxWriter.Enqueue(
            TradingEventTypes.BalanceUpdated,
            EventGroups.Account(account.Id),
            new BalanceUpdatedEvent(
                account.Id,
                account.Currency,
                account.AvailableBalance,
                account.ReservedBalance,
                account.PositionMargin,
                account.TotalBalance,
                now),
            now);

    private void EnqueuePositionUpdated(Position position, string symbol, DateTimeOffset now) =>
        _outboxWriter.Enqueue(
            TradingEventTypes.PositionUpdated,
            EventGroups.Account(position.AccountId),
            new PositionUpdatedEvent(
                position.AccountId,
                position.InstrumentId,
                symbol,
                position.PositionSide,
                position.NetQuantity,
                position.AbsoluteQuantity,
                position.Leverage,
                position.InitialMargin,
                position.AverageEntryPrice,
                position.CumulativeRealizedPnl,
                now),
            now);

    private sealed record OrderMatchOutcome(decimal FilledQuantity, bool WasRejected)
    {
        public static readonly OrderMatchOutcome Skipped = new(0m, false);
    }
}
