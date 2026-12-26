using System.Text.Json;
using Microsoft.Extensions.Options;
using PerpArena.Application.Abstractions;
using PerpArena.Application.Events;
using PerpArena.Application.Modules.Orders;
using PerpArena.Application.Options;
using PerpArena.Domain.Accounts;
using PerpArena.Domain.Common;
using PerpArena.Domain.MarketData;
using PerpArena.Domain.Orders;
using PerpArena.Domain.Portfolio;
using PerpArena.Domain.Services;

namespace PerpArena.Application.Modules.Portfolio;

public sealed class PortfolioService : IPortfolioService
{
    private const int MinPageSize = 1;
    private const int MaxPageSize = 100;
    private const int CreatedStatusCode = 201;
    private static readonly TimeSpan IdempotencyTtl = TimeSpan.FromHours(24);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IPortfolioRepository _portfolioRepository;
    private readonly IAccountRepository _accountRepository;
    private readonly IInstrumentRepository _instrumentRepository;
    private readonly IOrderRepository _orderRepository;
    private readonly IRowLocker _rowLocker;
    private readonly ITransactionRunner _transactionRunner;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IIdempotencyStore _idempotencyStore;
    private readonly IMarketDataProvider _marketDataProvider;
    private readonly IOutboxWriter _outboxWriter;
    private readonly IOrderMatchingNotifier _matchingNotifier;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;
    private readonly IDemoActivityTracker _demoActivityTracker;
    private readonly TradingOptions _tradingOptions;

    public PortfolioService(
        IPortfolioRepository portfolioRepository,
        IAccountRepository accountRepository,
        IInstrumentRepository instrumentRepository,
        IOrderRepository orderRepository,
        IRowLocker rowLocker,
        ITransactionRunner transactionRunner,
        IUnitOfWork unitOfWork,
        IIdempotencyStore idempotencyStore,
        IMarketDataProvider marketDataProvider,
        IOutboxWriter outboxWriter,
        IOrderMatchingNotifier matchingNotifier,
        ICurrentUser currentUser,
        IClock clock,
        IDemoActivityTracker demoActivityTracker,
        IOptions<TradingOptions> tradingOptions)
    {
        _portfolioRepository = portfolioRepository;
        _accountRepository = accountRepository;
        _instrumentRepository = instrumentRepository;
        _orderRepository = orderRepository;
        _rowLocker = rowLocker;
        _transactionRunner = transactionRunner;
        _unitOfWork = unitOfWork;
        _idempotencyStore = idempotencyStore;
        _marketDataProvider = marketDataProvider;
        _outboxWriter = outboxWriter;
        _matchingNotifier = matchingNotifier;
        _currentUser = currentUser;
        _clock = clock;
        _demoActivityTracker = demoActivityTracker;
        _tradingOptions = tradingOptions.Value;
    }

    public async Task<Result<PortfolioSummaryResponse>> GetPortfolioSummaryAsync(
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.IsAuthenticated)
        {
            return Error.Unauthorized("auth.unauthenticated", "Authentication is required.");
        }

        var accountId = _currentUser.AccountId;
        var account = await _accountRepository.GetByIdReadOnlyAsync(accountId, cancellationToken);
        if (account is null)
        {
            return Error.NotFound("account.not_found", "Trading account was not found.");
        }

        var allPositions = await _portfolioRepository.GetAccountPositionsAsync(accountId, includeClosed: true, cancellationToken);
        var instrumentMap = await _instrumentRepository.GetByIdsAsync(
            allPositions.Select(p => p.InstrumentId).Distinct(),
            cancellationToken);
        var quotes = _marketDataProvider.GetAllLatestQuotes();
        var now = _clock.UtcNow;
        var maxAge = TimeSpan.FromSeconds(_tradingOptions.MarketDataMaxStalenessSeconds);

        var totalRealizedPnl = allPositions.Sum(p => p.CumulativeRealizedPnl);
        var openPositions = allPositions.Where(p => p.IsOpen && instrumentMap.ContainsKey(p.InstrumentId)).ToList();
        var activeTpSlOrders = openPositions.Count > 0
            ? await _portfolioRepository.GetActiveTpSlOrdersForAccountAsync(accountId, cancellationToken)
            : [];
        var tpByInstrument = activeTpSlOrders
            .Where(o => o.Type == OrderType.TakeProfit && o.StopPrice.HasValue)
            .GroupBy(o => o.InstrumentId)
            .ToDictionary(g => g.Key, g => g.First().StopPrice!.Value);
        var slByInstrument = activeTpSlOrders
            .Where(o => o.Type == OrderType.StopLoss && o.StopPrice.HasValue)
            .GroupBy(o => o.InstrumentId)
            .ToDictionary(g => g.Key, g => g.First().StopPrice!.Value);

        var walletBalance = account.TotalBalance;
        var totalUnrealizedPnl = 0m;
        var totalMaintenanceMargin = 0m;
        var totalNotional = 0m;
        var hasCompleteValuation = true;

        var precomputed = new List<(Position Position, Instrument Instrument, decimal? MarkPrice, decimal UnrealizedPnl, decimal MaintenanceMargin, decimal Notional, bool IsStale)>();

        foreach (var pos in openPositions)
        {
            var inst = instrumentMap[pos.InstrumentId];
            var quote = quotes.GetValueOrDefault(inst.Symbol);
            var isStale = quote is null || quote.IsStale(now, maxAge);
            if (isStale)
            {
                hasCompleteValuation = false;
                precomputed.Add((pos, inst, null, 0m, 0m, 0m, true));
                continue;
            }

            var mark = quote!.EffectiveMarkPrice;
            var uPnl = pos.CalculateUnrealizedPnl(mark);
            var mm = FuturesMarginCalculator.CalculateMaintenanceMargin(pos.AbsoluteQuantity, mark, inst.MaintenanceMarginRate);
            var notional = MoneyMath.RoundHalfEven(checked(pos.AbsoluteQuantity * mark));

            totalUnrealizedPnl = checked(totalUnrealizedPnl + uPnl);
            totalMaintenanceMargin = checked(totalMaintenanceMargin + mm);
            totalNotional = checked(totalNotional + notional);

            precomputed.Add((pos, inst, mark, uPnl, mm, notional, false));
        }

        var openPositionResponses = new List<PositionResponse>(precomputed.Count);
        foreach (var item in precomputed)
        {
            decimal? liqPrice = null;
            decimal? roePercent = null;

            if (!item.IsStale)
            {
                var otherCrossEquity = checked(
                    walletBalance + (totalUnrealizedPnl - item.UnrealizedPnl) - (totalMaintenanceMargin - item.MaintenanceMargin));
                liqPrice = FuturesMarginCalculator.CalculateCrossLiquidationPrice(
                    item.Position.NetQuantity,
                    item.Position.AverageEntryPrice,
                    item.Instrument.MaintenanceMarginRate,
                    otherCrossEquity);

                if (item.Position.InitialMargin > 0m)
                {
                    roePercent = MoneyMath.RoundHalfEven(checked((item.UnrealizedPnl / item.Position.InitialMargin) * 100m), 4);
                }
            }

            openPositionResponses.Add(new PositionResponse(
                item.Position.Id,
                item.Position.InstrumentId,
                item.Instrument.Symbol,
                item.Instrument.Name,
                item.Position.PositionSide,
                item.Position.NetQuantity,
                item.Position.AbsoluteQuantity,
                item.Position.Leverage,
                item.Position.InitialMargin,
                item.MaintenanceMargin,
                item.Position.AverageEntryPrice,
                item.MarkPrice,
                liqPrice,
                item.IsStale ? null : item.Notional,
                item.IsStale ? null : item.UnrealizedPnl,
                roePercent,
                item.Position.CumulativeRealizedPnl,
                item.IsStale,
                item.Position.UpdatedAt,
                tpByInstrument.TryGetValue(item.Position.InstrumentId, out var tpPrice) ? tpPrice : null,
                slByInstrument.TryGetValue(item.Position.InstrumentId, out var slPrice) ? slPrice : null));
        }

        openPositionResponses.Sort((a, b) => string.CompareOrdinal(a.Symbol, b.Symbol));

        var totalEquity = checked(walletBalance + totalUnrealizedPnl);
        var marginRatioPercent = totalEquity > 0m
            ? MoneyMath.RoundHalfEven(checked((totalMaintenanceMargin / totalEquity) * 100m), 2)
            : (totalMaintenanceMargin > 0m ? 100m : 0m);
        var effectiveAvailable = Math.Max(0m, checked(account.AvailableBalance + Math.Min(0m, totalUnrealizedPnl)));

        return Result.Success(new PortfolioSummaryResponse(
            account.Id,
            account.Currency,
            account.AvailableBalance,
            account.ReservedBalance,
            account.PositionMargin,
            walletBalance,
            totalEquity,
            totalNotional,
            totalMaintenanceMargin,
            marginRatioPercent,
            effectiveAvailable,
            totalUnrealizedPnl,
            totalRealizedPnl,
            openPositionResponses.Count,
            hasCompleteValuation,
            now,
            openPositionResponses));
    }

    public async Task<Result<IReadOnlyList<PositionResponse>>> GetPositionsAsync(
        bool includeClosed,
        CancellationToken cancellationToken = default)
    {
        var summary = await GetPortfolioSummaryAsync(cancellationToken);
        if (summary.IsFailure)
        {
            return summary.Error;
        }

        if (!includeClosed)
        {
            return Result.Success(summary.Value.OpenPositions);
        }

        var allPositions = await _portfolioRepository.GetAccountPositionsAsync(_currentUser.AccountId, includeClosed: true, cancellationToken);
        var closedOnly = allPositions.Where(p => !p.IsOpen).ToList();
        if (closedOnly.Count == 0)
        {
            return Result.Success(summary.Value.OpenPositions);
        }

        var instrumentMap = await _instrumentRepository.GetByIdsAsync(closedOnly.Select(p => p.InstrumentId).Distinct(), cancellationToken);
        var result = summary.Value.OpenPositions.ToList();
        foreach (var pos in closedOnly)
        {
            if (!instrumentMap.TryGetValue(pos.InstrumentId, out var inst)) continue;
            result.Add(new PositionResponse(
                pos.Id, pos.InstrumentId, inst.Symbol, inst.Name, "Flat", 0m, 0m,
                pos.Leverage, 0m, 0m, 0m, null, null, 0m, 0m, 0m, pos.CumulativeRealizedPnl, false, pos.UpdatedAt));
        }

        result.Sort((a, b) => string.CompareOrdinal(a.Symbol, b.Symbol));
        return Result.Success<IReadOnlyList<PositionResponse>>(result);
    }

    public async Task<Result<TradePageResponse>> GetTradeHistoryAsync(
        string? symbol,
        Guid? orderId,
        long? beforeSequence,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.IsAuthenticated)
        {
            return Error.Unauthorized("auth.unauthenticated", "Authentication is required.");
        }

        if (pageSize is < MinPageSize or > MaxPageSize)
        {
            return Error.Validation("trade.invalid_page_size", $"Page size must be between {MinPageSize} and {MaxPageSize}.");
        }

        if (beforeSequence is <= 0)
        {
            return Error.Validation("trade.invalid_cursor", "Cursor sequence number must be greater than zero.");
        }

        Guid? instrumentId = null;
        if (!string.IsNullOrWhiteSpace(symbol))
        {
            var normalized = symbol.Trim().ToUpperInvariant();
            var instrument = await _instrumentRepository.GetBySymbolAsync(normalized, cancellationToken);
            if (instrument is null)
            {
                return Error.NotFound("instrument.not_found", $"Instrument '{normalized}' was not found.");
            }

            instrumentId = instrument.Id;
        }

        var rows = await _portfolioRepository.GetAccountTradesPageAsync(
            _currentUser.AccountId,
            instrumentId,
            orderId,
            beforeSequence,
            pageSize + 1,
            cancellationToken);

        var hasMore = rows.Count > pageSize;
        var pageRows = hasMore ? rows.Take(pageSize).ToList() : rows.ToList();
        var symbolMap = await _instrumentRepository.GetSymbolsByIdsAsync(
            pageRows.Select(t => t.InstrumentId).Distinct(),
            cancellationToken);

        var items = pageRows
            .Select(t => new TradeDto(
                t.Id,
                t.SequenceNumber,
                t.OrderId,
                t.InstrumentId,
                symbolMap.GetValueOrDefault(t.InstrumentId, string.Empty),
                t.Side.ToString(),
                t.ExecutionPrice,
                t.Quantity,
                t.GrossAmount,
                t.FeeAmount,
                t.RealizedPnl,
                t.IsLiquidation,
                t.ExecutedAt))
            .ToList();

        long? nextCursor = hasMore && items.Count > 0 ? items[^1].SequenceNumber : null;
        return Result.Success(new TradePageResponse(items, nextCursor, hasMore));
    }

    public async Task<Result<IdempotentCommandResult<ClosePositionResponse>>> ClosePositionAsync(
        string symbol,
        ClosePositionRequest request,
        string? idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.IsAuthenticated)
        {
            return Error.Unauthorized("auth.unauthenticated", "Authentication is required.");
        }

        if (string.IsNullOrWhiteSpace(symbol))
        {
            return Error.Validation("instrument.symbol_required", "Symbol is required.");
        }

        var keyResult = NormalizeIdempotencyKey(idempotencyKey);
        if (keyResult.IsFailure)
        {
            return keyResult.Error;
        }

        var normalizedSymbol = symbol.Trim().ToUpperInvariant();
        var canonicalPayload = FormattableString.Invariant(
            $"close|{normalizedSymbol}|{request.CancelActiveOrders}|{request.Quantity:G29}");
        var requestHash = _idempotencyStore.ComputeRequestHash(canonicalPayload);

        var acquire = await _idempotencyStore.TryAcquireAsync(
            _currentUser.AccountId,
            keyResult.Value,
            requestHash,
            IdempotencyTtl,
            cancellationToken);

        var earlyResult = HandleNonAcquiredIdempotency(acquire);
        if (earlyResult is not null)
        {
            return earlyResult;
        }

        var recordId = acquire.RecordId!.Value;
        try
        {
            var outcome = await ExecuteClosePositionAsync(
                normalizedSymbol,
                request.CancelActiveOrders,
                request.Quantity,
                keyResult.Value,
                recordId,
                cancellationToken);

            if (outcome.IsFailure)
            {
                await _idempotencyStore.MarkFailedAsync(recordId, CancellationToken.None);
                return outcome.Error;
            }

            if (_demoActivityTracker.IsTrackedDemoAccount(_currentUser.AccountId))
            {
                _demoActivityTracker.MarkDemoAccountActive(_currentUser.AccountId);
            }

            await _matchingNotifier.NotifyOrderPlacedAsync(outcome.Value.CloseOrder.InstrumentId, cancellationToken);
            return Result.Success(new IdempotentCommandResult<ClosePositionResponse>(
                outcome.Value,
                CreatedStatusCode,
                IsReplayed: false));
        }
        catch
        {
            await _idempotencyStore.MarkFailedAsync(recordId, CancellationToken.None);
            throw;
        }
    }

    public async Task<Result<SetPositionTpSlResponse>> SetPositionTpSlAsync(
        string symbol,
        SetPositionTpSlRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.IsAuthenticated)
        {
            return Error.Unauthorized("auth.unauthenticated", "Authentication is required.");
        }

        if (string.IsNullOrWhiteSpace(symbol))
        {
            return Error.Validation("instrument.symbol_required", "Symbol is required.");
        }

        var normalizedSymbol = symbol.Trim().ToUpperInvariant();
        var instrument = await _instrumentRepository.GetBySymbolAsync(normalizedSymbol, cancellationToken);
        if (instrument is null)
        {
            return Error.NotFound("instrument.not_found", $"Instrument '{normalizedSymbol}' was not found.");
        }

        if (!instrument.IsActive)
        {
            return Error.BusinessRule("instrument.inactive", $"Instrument '{normalizedSymbol}' is not currently tradable.");
        }

        if (request.TakeProfitPrice.HasValue)
        {
            if (request.TakeProfitPrice.Value <= 0m)
            {
                return Error.Validation("order.invalid_take_profit_price", "Take-profit price must be greater than zero.");
            }

            if (!MoneyMath.IsMultipleOfStep(request.TakeProfitPrice.Value, instrument.TickSize))
            {
                return Error.Validation(
                    "order.invalid_tick_size",
                    $"Take-profit price must be a multiple of tick size {instrument.TickSize} for '{instrument.Symbol}'.");
            }
        }

        if (request.StopLossPrice.HasValue)
        {
            if (request.StopLossPrice.Value <= 0m)
            {
                return Error.Validation("order.invalid_stop_loss_price", "Stop-loss price must be greater than zero.");
            }

            if (!MoneyMath.IsMultipleOfStep(request.StopLossPrice.Value, instrument.TickSize))
            {
                return Error.Validation(
                    "order.invalid_tick_size",
                    $"Stop-loss price must be a multiple of tick size {instrument.TickSize} for '{instrument.Symbol}'.");
            }
        }

        var accountId = _currentUser.AccountId;
        var now = _clock.UtcNow;
        var maxAge = TimeSpan.FromSeconds(_tradingOptions.MarketDataMaxStalenessSeconds);
        var quote = _marketDataProvider.GetLatestQuote(instrument.Symbol);

        var outcome = await _transactionRunner.ExecuteInTransactionAsync<Result<SetPositionTpSlResponse>>(async ct =>
        {
            // Strict global lock order: TradingAccount -> Position -> Active Orders (Id ASC)
            var account = await _rowLocker.LockAccountAsync(accountId, ct);
            if (account is null)
            {
                return Error.NotFound("account.not_found", "Trading account was not found.");
            }

            var position = await _rowLocker.LockPositionAsync(accountId, instrument.Id, ct);
            if (position is null || !position.IsOpen)
            {
                return Error.NotFound("position.not_found", $"No open position exists for '{instrument.Symbol}'.");
            }

            var isLong = position.NetQuantity > 0m;
            var hasFreshQuote = quote is not null && !quote.IsStale(now, maxAge);
            var refPrice = hasFreshQuote
                ? (isLong ? quote!.BidPrice : quote!.AskPrice)
                : position.AverageEntryPrice;

            if (isLong)
            {
                if (request.TakeProfitPrice.HasValue && request.TakeProfitPrice.Value <= refPrice)
                {
                    return Error.Validation(
                        "order.invalid_tp_sl_price",
                        $"For a Long position, Take-Profit price ({request.TakeProfitPrice.Value}) must be above current price ({refPrice}).");
                }

                if (request.StopLossPrice.HasValue && request.StopLossPrice.Value >= refPrice)
                {
                    return Error.Validation(
                        "order.invalid_tp_sl_price",
                        $"For a Long position, Stop-Loss price ({request.StopLossPrice.Value}) must be below current price ({refPrice}).");
                }
            }
            else
            {
                if (request.TakeProfitPrice.HasValue && request.TakeProfitPrice.Value >= refPrice)
                {
                    return Error.Validation(
                        "order.invalid_tp_sl_price",
                        $"For a Short position, Take-Profit price ({request.TakeProfitPrice.Value}) must be below current price ({refPrice}).");
                }

                if (request.StopLossPrice.HasValue && request.StopLossPrice.Value <= refPrice)
                {
                    return Error.Validation(
                        "order.invalid_tp_sl_price",
                        $"For a Short position, Stop-Loss price ({request.StopLossPrice.Value}) must be above current price ({refPrice}).");
                }
            }

            var activeOrderIds = await _portfolioRepository.GetActiveOrderIdsForInstrumentAsync(accountId, instrument.Id, ct);
            var cancelledCount = 0;
            if (activeOrderIds.Count > 0)
            {
                var lockedOrders = await _rowLocker.LockOrdersByIdsAsync(activeOrderIds, ct);
                foreach (var existing in lockedOrders)
                {
                    if (!existing.IsActive || !existing.ReduceOnly || existing.Type is not (OrderType.TakeProfit or OrderType.StopLoss))
                    {
                        continue;
                    }

                    var cancelRes = existing.Cancel(now);
                    if (cancelRes.IsFailure) return cancelRes.Error;
                    EnqueueOrderUpdated(existing, instrument.Symbol, now);
                    cancelledCount++;
                }
            }

            var closeSide = isLong ? OrderSide.Sell : OrderSide.Buy;
            Guid? ocoGroupId = request.TakeProfitPrice.HasValue && request.StopLossPrice.HasValue
                ? Guid.CreateVersion7()
                : null;
            var ts = now.ToUnixTimeMilliseconds();

            Order? tpOrder = null;
            if (request.TakeProfitPrice.HasValue)
            {
                var tpRes = Order.Create(
                    accountId,
                    instrument.Id,
                    closeSide,
                    OrderType.TakeProfit,
                    position.AbsoluteQuantity,
                    limitPrice: null,
                    stopPrice: request.TakeProfitPrice.Value,
                    effectiveCapPrice: null,
                    initialReservedAmount: 0m,
                    idempotencyKey: $"pos-tp-{position.Id:N}-{ts}",
                    now,
                    leverage: position.Leverage,
                    reduceOnly: true,
                    isLiquidation: false,
                    ocoGroupId: ocoGroupId);
                if (tpRes.IsFailure) return tpRes.Error;
                tpOrder = tpRes.Value;
                _orderRepository.AddOrder(tpOrder);
                EnqueueOrderUpdated(tpOrder, instrument.Symbol, now);
            }

            Order? slOrder = null;
            if (request.StopLossPrice.HasValue)
            {
                var slRes = Order.Create(
                    accountId,
                    instrument.Id,
                    closeSide,
                    OrderType.StopLoss,
                    position.AbsoluteQuantity,
                    limitPrice: null,
                    stopPrice: request.StopLossPrice.Value,
                    effectiveCapPrice: null,
                    initialReservedAmount: 0m,
                    idempotencyKey: $"pos-sl-{position.Id:N}-{ts}",
                    now,
                    leverage: position.Leverage,
                    reduceOnly: true,
                    isLiquidation: false,
                    ocoGroupId: ocoGroupId);
                if (slRes.IsFailure) return slRes.Error;
                slOrder = slRes.Value;
                _orderRepository.AddOrder(slOrder);
                EnqueueOrderUpdated(slOrder, instrument.Symbol, now);
            }

            await _unitOfWork.SaveChangesAsync(ct);

            return Result.Success(new SetPositionTpSlResponse(
                instrument.Symbol,
                tpOrder is not null ? ToOrderResponse(tpOrder, instrument.Symbol) : null,
                slOrder is not null ? ToOrderResponse(slOrder, instrument.Symbol) : null,
                cancelledCount));
        }, cancellationToken);

        if (outcome.IsSuccess && (outcome.Value.TakeProfitOrder is not null || outcome.Value.StopLossOrder is not null))
        {
            if (_demoActivityTracker.IsTrackedDemoAccount(accountId))
            {
                _demoActivityTracker.MarkDemoAccountActive(accountId);
            }

            await _matchingNotifier.NotifyOrderPlacedAsync(instrument.Id, cancellationToken);
        }

        return outcome;
    }

    public async Task<Result<PortfolioReconciliationReport>> GetMyReconciliationAsync(
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.IsAuthenticated)
        {
            return Error.Unauthorized("auth.unauthenticated", "Authentication is required.");
        }

        var report = await _portfolioRepository.GetFullReconciliationReportAsync(
            _currentUser.AccountId,
            cancellationToken);

        if (report is null)
        {
            return Error.NotFound("account.not_found", "Trading account was not found.");
        }

        return Result.Success(report);
    }

    private async Task<Result<ClosePositionResponse>> ExecuteClosePositionAsync(
        string normalizedSymbol,
        bool cancelActiveOrders,
        decimal? requestedQuantity,
        string idempotencyKey,
        Guid idempotencyRecordId,
        CancellationToken cancellationToken)
    {
        var instrument = await _instrumentRepository.GetBySymbolAsync(normalizedSymbol, cancellationToken);
        if (instrument is null)
        {
            return Error.NotFound("instrument.not_found", $"Instrument '{normalizedSymbol}' was not found.");
        }

        if (!instrument.IsActive)
        {
            return Error.BusinessRule("instrument.inactive", $"Instrument '{normalizedSymbol}' is not currently tradable.");
        }

        if (requestedQuantity.HasValue)
        {
            if (requestedQuantity.Value <= 0m)
            {
                return Error.Validation("order.invalid_quantity", "Close quantity must be greater than zero.");
            }

            if (requestedQuantity.Value < instrument.MinQuantity)
            {
                return Error.Validation(
                    "order.below_min_quantity",
                    $"Close quantity must be at least {instrument.MinQuantity} for '{instrument.Symbol}'.");
            }

            if (!MoneyMath.IsMultipleOfStep(requestedQuantity.Value, instrument.LotSize))
            {
                return Error.Validation(
                    "order.invalid_lot_size",
                    $"Close quantity must be a multiple of lot size {instrument.LotSize} for '{instrument.Symbol}'.");
            }
        }

        var now = _clock.UtcNow;
        var maxAge = TimeSpan.FromSeconds(_tradingOptions.MarketDataMaxStalenessSeconds);
        var quote = _marketDataProvider.GetLatestQuote(instrument.Symbol);
        if (quote is null || quote.IsStale(now, maxAge))
        {
            return Error.ServiceUnavailable(
                "market_data.stale_or_unavailable",
                $"Live market quote for '{instrument.Symbol}' is unavailable or stale.");
        }

        var accountId = _currentUser.AccountId;

        return await _transactionRunner.ExecuteInTransactionAsync<Result<ClosePositionResponse>>(async ct =>
        {
            // Strict global lock order: TradingAccount -> Position -> Orders (sorted by Id ASC)
            var account = await _rowLocker.LockAccountAsync(accountId, ct);
            if (account is null)
            {
                return Error.NotFound("account.not_found", "Trading account was not found.");
            }

            var position = await _rowLocker.LockPositionAsync(accountId, instrument.Id, ct);
            if (position is null || !position.IsOpen)
            {
                return Error.NotFound("position.not_found", $"No open position exists for '{instrument.Symbol}'.");
            }

            var cancelledCount = 0;
            if (cancelActiveOrders)
            {
                var orderIds = await _portfolioRepository.GetActiveOrderIdsForInstrumentAsync(accountId, instrument.Id, ct);
                if (orderIds.Count > 0)
                {
                    var lockedOrders = await _rowLocker.LockOrdersByIdsAsync(orderIds, ct);
                    foreach (var activeOrder in lockedOrders)
                    {
                        if (!activeOrder.IsActive) continue;
                        var cancelResult = activeOrder.Cancel(now);
                        if (cancelResult.IsFailure) return cancelResult.Error;

                        var released = cancelResult.Value;
                        if (released > 0m)
                        {
                            var relRes = account.ReleaseFunds(released, now);
                            if (relRes.IsFailure) return relRes.Error;

                            var ledgerRes = LedgerEntry.Create(
                                accountId,
                                LedgerEntryType.OrderCancelRelease,
                                availableDelta: released,
                                reservedDelta: -released,
                                positionMarginDelta: 0m,
                                availableBalanceAfter: account.AvailableBalance,
                                reservedBalanceAfter: account.ReservedBalance,
                                positionMarginAfter: account.PositionMargin,
                                LedgerReferenceType.Order,
                                activeOrder.Id,
                                now,
                                $"Released reserved margin while cancelling {instrument.Symbol} order before close.");
                            if (ledgerRes.IsFailure) return ledgerRes.Error;
                            _accountRepository.AddLedgerEntry(ledgerRes.Value);
                        }

                        EnqueueOrderUpdated(activeOrder, instrument.Symbol, now);
                        cancelledCount++;
                    }

                    if (cancelledCount > 0)
                    {
                        _outboxWriter.Enqueue(
                            TradingEventTypes.BalanceUpdated,
                            EventGroups.Account(accountId),
                            new BalanceUpdatedEvent(
                                account.Id, account.Currency, account.AvailableBalance, account.ReservedBalance,
                                account.PositionMargin, account.TotalBalance, now),
                            now);
                    }
                }
            }

            var closeSide = position.NetQuantity > 0m ? OrderSide.Sell : OrderSide.Buy;
            decimal quantityToClose;
            if (requestedQuantity.HasValue)
            {
                if (requestedQuantity.Value > position.AbsoluteQuantity)
                {
                    return Error.BusinessRule(
                        "order.reduce_only_exceeds_position",
                        $"Close quantity ({requestedQuantity.Value}) exceeds open position size ({position.AbsoluteQuantity}) for '{instrument.Symbol}'.");
                }

                quantityToClose = requestedQuantity.Value;
            }
            else
            {
                quantityToClose = position.AbsoluteQuantity;
            }

            var orderResult = Order.Create(
                accountId,
                instrument.Id,
                closeSide,
                OrderType.Market,
                quantityToClose,
                limitPrice: null,
                stopPrice: null,
                effectiveCapPrice: null,
                initialReservedAmount: 0m,
                idempotencyKey,
                now,
                leverage: position.Leverage,
                reduceOnly: true,
                isLiquidation: false);
            if (orderResult.IsFailure)
            {
                return orderResult.Error;
            }

            var closeOrder = orderResult.Value;
            _orderRepository.AddOrder(closeOrder);
            EnqueueOrderUpdated(closeOrder, instrument.Symbol, now);

            await _unitOfWork.SaveChangesAsync(ct);

            var response = new ClosePositionResponse(ToOrderResponse(closeOrder, instrument.Symbol), cancelledCount);
            var json = JsonSerializer.Serialize(response, JsonOptions);
            await _idempotencyStore.MarkCompletedAsync(idempotencyRecordId, CreatedStatusCode, json, ct);

            return Result.Success(response);
        }, cancellationToken);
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

    private static OrderResponse ToOrderResponse(Order order, string symbol) =>
        new(
            order.Id,
            order.SequenceNumber,
            order.AccountId,
            order.InstrumentId,
            symbol,
            order.Side.ToString(),
            order.Type.ToString(),
            order.Status.ToString(),
            order.Quantity,
            order.FilledQuantity,
            order.RemainingQuantity,
            order.LimitPrice,
            order.StopPrice,
            order.EffectiveCapPrice,
            order.InitialReservedAmount,
            order.RemainingReservedAmount,
            order.Leverage,
            order.ReduceOnly,
            order.IsLiquidation,
            order.AverageFillPrice,
            order.RejectionReason,
            order.TriggeredAt,
            order.CreatedAt,
            order.UpdatedAt,
            order.TakeProfitPrice,
            order.StopLossPrice,
            order.ParentOrderId,
            order.OcoGroupId);

    private static Result<string> NormalizeIdempotencyKey(string? idempotencyKey)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return Error.Validation("idempotency.key_required", "The 'Idempotency-Key' header is required.");
        }

        var trimmed = idempotencyKey.Trim();
        if (trimmed.Length > 128)
        {
            return Error.Validation("idempotency.key_too_long", "The 'Idempotency-Key' header must not exceed 128 characters.");
        }

        return Result.Success(trimmed);
    }

    private static Result<IdempotentCommandResult<ClosePositionResponse>>? HandleNonAcquiredIdempotency(
        IdempotencyAcquireResult acquire)
    {
        return acquire.Status switch
        {
            IdempotencyAcquireStatus.Acquired => null,
            IdempotencyAcquireStatus.PayloadMismatch => Error.BusinessRule(
                "idempotency.payload_mismatch",
                "Idempotency key was already used with a different request payload."),
            IdempotencyAcquireStatus.InProgress => Error.Conflict(
                "idempotency.request_in_progress",
                "A request with this idempotency key is currently in progress."),
            IdempotencyAcquireStatus.Replayed => DeserializeReplay(acquire),
            _ => Error.Failure("idempotency.unknown_state", "Unexpected idempotency state.")
        };
    }

    private static Result<IdempotentCommandResult<ClosePositionResponse>> DeserializeReplay(
        IdempotencyAcquireResult acquire)
    {
        if (string.IsNullOrWhiteSpace(acquire.CachedResponseBody))
        {
            return Error.Failure("idempotency.corrupt_cache", "Cached idempotent response body is missing.");
        }

        var payload = JsonSerializer.Deserialize<ClosePositionResponse>(acquire.CachedResponseBody, JsonOptions);
        if (payload is null)
        {
            return Error.Failure("idempotency.corrupt_cache", "Cached idempotent response could not be deserialized.");
        }

        return Result.Success(new IdempotentCommandResult<ClosePositionResponse>(
            payload,
            acquire.CachedStatusCode ?? CreatedStatusCode,
            IsReplayed: true));
    }
}
