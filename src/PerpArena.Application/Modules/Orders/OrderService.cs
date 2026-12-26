using System.Globalization;
using System.Text.Json;
using FluentValidation;
using Microsoft.Extensions.Options;
using PerpArena.Application.Abstractions;
using PerpArena.Application.Events;
using PerpArena.Application.Options;
using PerpArena.Domain.Accounts;
using PerpArena.Domain.Common;
using PerpArena.Domain.MarketData;
using PerpArena.Domain.Orders;
using PerpArena.Domain.Services;

namespace PerpArena.Application.Modules.Orders;

public sealed class OrderService : IOrderService
{
    private const int MinPageSize = 1;
    private const int MaxPageSize = 100;
    private const int CreatedStatusCode = 201;
    private const int OkStatusCode = 200;
    private static readonly TimeSpan IdempotencyTtl = TimeSpan.FromHours(24);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IOrderRepository _orderRepository;
    private readonly IInstrumentRepository _instrumentRepository;
    private readonly IAccountRepository _accountRepository;
    private readonly IRowLocker _rowLocker;
    private readonly ITransactionRunner _transactionRunner;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IIdempotencyStore _idempotencyStore;
    private readonly IMarketDataProvider _marketDataProvider;
    private readonly IOrderMatchingNotifier _matchingNotifier;
    private readonly IOutboxWriter _outboxWriter;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;
    private readonly IDemoActivityTracker _demoActivityTracker;
    private readonly TradingOptions _tradingOptions;
    private readonly IValidator<PlaceOrderRequest> _placeOrderValidator;

    public OrderService(
        IOrderRepository orderRepository,
        IInstrumentRepository instrumentRepository,
        IAccountRepository accountRepository,
        IRowLocker rowLocker,
        ITransactionRunner transactionRunner,
        IUnitOfWork unitOfWork,
        IIdempotencyStore idempotencyStore,
        IMarketDataProvider marketDataProvider,
        IOrderMatchingNotifier matchingNotifier,
        IOutboxWriter outboxWriter,
        ICurrentUser currentUser,
        IClock clock,
        IDemoActivityTracker demoActivityTracker,
        IOptions<TradingOptions> tradingOptions,
        IValidator<PlaceOrderRequest> placeOrderValidator)
    {
        _orderRepository = orderRepository;
        _instrumentRepository = instrumentRepository;
        _accountRepository = accountRepository;
        _rowLocker = rowLocker;
        _transactionRunner = transactionRunner;
        _unitOfWork = unitOfWork;
        _idempotencyStore = idempotencyStore;
        _marketDataProvider = marketDataProvider;
        _matchingNotifier = matchingNotifier;
        _outboxWriter = outboxWriter;
        _currentUser = currentUser;
        _clock = clock;
        _demoActivityTracker = demoActivityTracker;
        _tradingOptions = tradingOptions.Value;
        _placeOrderValidator = placeOrderValidator;
    }

    public async Task<Result<IdempotentCommandResult<OrderResponse>>> PlaceOrderAsync(
        PlaceOrderRequest request,
        string? idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.IsAuthenticated)
        {
            return Error.Unauthorized("auth.unauthenticated", "Authentication is required.");
        }

        var keyResult = NormalizeIdempotencyKey(idempotencyKey);
        if (keyResult.IsFailure)
        {
            return keyResult.Error;
        }

        var validationResult = await _placeOrderValidator.ValidateAsync(request, cancellationToken);
        if (!validationResult.IsValid)
        {
            var msg = string.Join(" ", validationResult.Errors.Select(e => e.ErrorMessage).Distinct());
            return Error.Validation("validation.failed", msg);
        }

        var normalizedSymbol = request.Symbol.Trim().ToUpperInvariant();
        var canonicalPayload = FormattableString.Invariant(
            $"place|{normalizedSymbol}|{request.Side}|{request.Type}|{request.Quantity:G29}|{request.LimitPrice:G29}|{request.StopPrice:G29}|{request.Leverage}|{request.ReduceOnly}|{request.TakeProfitPrice:G29}|{request.StopLossPrice:G29}");
        var requestHash = _idempotencyStore.ComputeRequestHash(canonicalPayload);

        var acquire = await _idempotencyStore.TryAcquireAsync(
            _currentUser.AccountId,
            keyResult.Value,
            requestHash,
            IdempotencyTtl,
            cancellationToken);

        var earlyResult = HandleNonAcquiredIdempotency(acquire, CreatedStatusCode);
        if (earlyResult is not null)
        {
            return earlyResult;
        }

        var recordId = acquire.RecordId!.Value;
        try
        {
            var outcome = await ExecutePlaceOrderAsync(
                request,
                normalizedSymbol,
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

            await _matchingNotifier.NotifyOrderPlacedAsync(outcome.Value.InstrumentId, cancellationToken);
            return Result.Success(new IdempotentCommandResult<OrderResponse>(outcome.Value, CreatedStatusCode, IsReplayed: false));
        }
        catch
        {
            await _idempotencyStore.MarkFailedAsync(recordId, CancellationToken.None);
            throw;
        }
    }

    public async Task<Result<IdempotentCommandResult<OrderResponse>>> CancelOrderAsync(
        Guid orderId,
        string? idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.IsAuthenticated)
        {
            return Error.Unauthorized("auth.unauthenticated", "Authentication is required.");
        }

        var keyResult = NormalizeIdempotencyKey(idempotencyKey);
        if (keyResult.IsFailure)
        {
            return keyResult.Error;
        }

        var canonicalPayload = $"cancel|{orderId:N}";
        var requestHash = _idempotencyStore.ComputeRequestHash(canonicalPayload);

        var acquire = await _idempotencyStore.TryAcquireAsync(
            _currentUser.AccountId,
            keyResult.Value,
            requestHash,
            IdempotencyTtl,
            cancellationToken);

        var earlyResult = HandleNonAcquiredIdempotency(acquire, OkStatusCode);
        if (earlyResult is not null)
        {
            return earlyResult;
        }

        var recordId = acquire.RecordId!.Value;
        try
        {
            var outcome = await ExecuteCancelOrderAsync(orderId, recordId, cancellationToken);
            if (outcome.IsFailure)
            {
                await _idempotencyStore.MarkFailedAsync(recordId, CancellationToken.None);
                return outcome.Error;
            }

            return Result.Success(new IdempotentCommandResult<OrderResponse>(outcome.Value, OkStatusCode, IsReplayed: false));
        }
        catch
        {
            await _idempotencyStore.MarkFailedAsync(recordId, CancellationToken.None);
            throw;
        }
    }

    public async Task<Result<OrderPageResponse>> GetMyOrdersAsync(
        bool activeOnly,
        string? symbol,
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
            return Error.Validation("order.invalid_page_size", $"Page size must be between {MinPageSize} and {MaxPageSize}.");
        }

        if (beforeSequence is <= 0)
        {
            return Error.Validation("order.invalid_cursor", "Cursor sequence number must be greater than zero.");
        }

        Guid? instrumentId = null;
        if (!string.IsNullOrWhiteSpace(symbol))
        {
            var instrument = await _instrumentRepository.GetBySymbolAsync(symbol.Trim().ToUpperInvariant(), cancellationToken);
            if (instrument is null)
            {
                return Error.NotFound("instrument.not_found", $"Instrument '{symbol.Trim().ToUpperInvariant()}' was not found.");
            }

            instrumentId = instrument.Id;
        }

        var rows = await _orderRepository.GetAccountOrdersPageAsync(
            _currentUser.AccountId,
            activeOnly,
            instrumentId,
            beforeSequence,
            pageSize + 1,
            cancellationToken);

        var hasMore = rows.Count > pageSize;
        var pageRows = hasMore ? rows.Take(pageSize).ToList() : rows.ToList();
        var symbolMap = await _instrumentRepository.GetSymbolsByIdsAsync(
            pageRows.Select(o => o.InstrumentId).Distinct(),
            cancellationToken);

        var items = pageRows
            .Select(o => ToResponse(o, symbolMap.GetValueOrDefault(o.InstrumentId, string.Empty)))
            .ToList();

        long? nextCursor = hasMore && items.Count > 0 ? items[^1].SequenceNumber : null;
        return Result.Success(new OrderPageResponse(items, nextCursor, hasMore));
    }

    public async Task<Result<OrderResponse>> GetMyOrderByIdAsync(
        Guid orderId,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.IsAuthenticated)
        {
            return Error.Unauthorized("auth.unauthenticated", "Authentication is required.");
        }

        var order = await _orderRepository.GetByIdReadOnlyAsync(orderId, _currentUser.AccountId, cancellationToken);
        if (order is null)
        {
            return Error.NotFound("order.not_found", "Order was not found.");
        }

        var instrument = await _instrumentRepository.GetByIdAsync(order.InstrumentId, cancellationToken);
        return Result.Success(ToResponse(order, instrument?.Symbol ?? string.Empty));
    }

    private async Task<Result<OrderResponse>> ExecutePlaceOrderAsync(
        PlaceOrderRequest request,
        string normalizedSymbol,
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

        var specError = ValidateInstrumentConstraints(request, instrument);
        if (specError is not null)
        {
            return specError;
        }

        var now = _clock.UtcNow;
        var maxAge = TimeSpan.FromSeconds(_tradingOptions.MarketDataMaxStalenessSeconds);
        var quote = _marketDataProvider.GetLatestQuote(instrument.Symbol);

        if (request.Type == OrderType.Market && (quote is null || quote.IsStale(now, maxAge)))
        {
            return Error.ServiceUnavailable(
                "market_data.stale_or_unavailable",
                $"Live market quote for '{instrument.Symbol}' is unavailable or stale.");
        }

        if (request.TakeProfitPrice.HasValue || request.StopLossPrice.HasValue)
        {
            var refPrice = request.Type == OrderType.Limit
                ? request.LimitPrice!.Value
                : (request.Side == OrderSide.Buy ? quote!.AskPrice : quote!.BidPrice);

            if (request.Side == OrderSide.Buy)
            {
                if (request.TakeProfitPrice.HasValue && request.TakeProfitPrice.Value <= refPrice)
                {
                    return Error.Validation(
                        "order.invalid_tp_sl_price",
                        $"For a Long order, Take-Profit price ({request.TakeProfitPrice.Value}) must be above reference price ({refPrice}).");
                }

                if (request.StopLossPrice.HasValue && request.StopLossPrice.Value >= refPrice)
                {
                    return Error.Validation(
                        "order.invalid_tp_sl_price",
                        $"For a Long order, Stop-Loss price ({request.StopLossPrice.Value}) must be below reference price ({refPrice}).");
                }
            }
            else
            {
                if (request.TakeProfitPrice.HasValue && request.TakeProfitPrice.Value >= refPrice)
                {
                    return Error.Validation(
                        "order.invalid_tp_sl_price",
                        $"For a Short order, Take-Profit price ({request.TakeProfitPrice.Value}) must be below reference price ({refPrice}).");
                }

                if (request.StopLossPrice.HasValue && request.StopLossPrice.Value <= refPrice)
                {
                    return Error.Validation(
                        "order.invalid_tp_sl_price",
                        $"For a Short order, Stop-Loss price ({request.StopLossPrice.Value}) must be above reference price ({refPrice}).");
                }
            }
        }

        var accountId = _currentUser.AccountId;

        return await _transactionRunner.ExecuteInTransactionAsync<Result<OrderResponse>>(async ct =>
        {
            // Mandatory global lock order: TradingAccount -> All Open Positions (InstrumentId ASC) -> Order
            var account = await _rowLocker.LockAccountAsync(accountId, ct);
            if (account is null)
            {
                return Error.NotFound("account.not_found", "Trading account was not found.");
            }

            var leverage = request.Leverage ?? account.DefaultLeverage;
            if (leverage > instrument.MaxLeverage)
            {
                return Error.Validation(
                    "order.exceeds_max_leverage",
                    $"Requested leverage ({leverage}x) exceeds max leverage ({instrument.MaxLeverage}x) for '{instrument.Symbol}'.");
            }

            var allPositions = await _rowLocker.LockAllAccountPositionsAsync(accountId, ct);
            var targetPosition = allPositions.FirstOrDefault(p => p.InstrumentId == instrument.Id);

            decimal? effectiveCapPrice = null;
            var reserveAmount = 0m;

            if (request.ReduceOnly)
            {
                if (targetPosition is null || !targetPosition.IsOpen)
                {
                    return Error.BusinessRule(
                        "order.reduce_only_rejected",
                        $"Reduce-only order rejected: no open position exists for '{instrument.Symbol}'.");
                }

                var isOppositeSide =
                    (targetPosition.NetQuantity > 0m && request.Side == OrderSide.Sell) ||
                    (targetPosition.NetQuantity < 0m && request.Side == OrderSide.Buy);

                if (!isOppositeSide)
                {
                    return Error.BusinessRule(
                        "order.reduce_only_rejected",
                        $"Reduce-only {request.Side} order must be opposite to your current {targetPosition.PositionSide} position.");
                }

                if (request.Quantity > targetPosition.AbsoluteQuantity)
                {
                    return Error.BusinessRule(
                        "order.reduce_only_exceeds_position",
                        $"Reduce-only quantity ({request.Quantity}) exceeds open position size ({targetPosition.AbsoluteQuantity}).");
                }
            }
            else
            {
                Result<ReserveCalculation> reserveResult;
                if (request.Type == OrderType.Limit)
                {
                    reserveResult = FuturesMarginCalculator.CalculateOrderReserve(
                        request.Quantity,
                        request.LimitPrice!.Value,
                        leverage,
                        instrument.FeeRate);
                }
                else if (request.Type == OrderType.Market)
                {
                    var refPrice = request.Side == OrderSide.Buy ? quote!.AskPrice : quote!.BidPrice;
                    reserveResult = FuturesMarginCalculator.CalculateMarketOrderReserve(
                        request.Quantity,
                        refPrice,
                        _tradingOptions.MarketBuySlippageBuffer,
                        leverage,
                        instrument.FeeRate);
                }
                else
                {
                    var livePrice = quote is not null && !quote.IsStale(now, maxAge)
                        ? (request.Side == OrderSide.Buy ? quote.AskPrice : quote.BidPrice)
                        : request.StopPrice!.Value;
                    var basePrice = Math.Max(request.StopPrice!.Value, livePrice);

                    reserveResult = FuturesMarginCalculator.CalculateMarketOrderReserve(
                        request.Quantity,
                        basePrice,
                        _tradingOptions.MarketBuySlippageBuffer,
                        leverage,
                        instrument.FeeRate);
                }

                if (reserveResult.IsFailure)
                {
                    return reserveResult.Error;
                }

                effectiveCapPrice = reserveResult.Value.EffectiveCapPrice;
                reserveAmount = reserveResult.Value.ReserveAmount;

                // Cross-margin check: open unrealized losses reduce effective available margin.
                var openPosIds = allPositions.Where(p => p.IsOpen).Select(p => p.InstrumentId).Distinct().ToArray();
                var totalUnrealizedPnl = 0m;
                if (openPosIds.Length > 0)
                {
                    var symbolMap = await _instrumentRepository.GetSymbolsByIdsAsync(openPosIds, ct);
                    foreach (var pos in allPositions.Where(p => p.IsOpen))
                    {
                        var posSymbol = symbolMap.GetValueOrDefault(pos.InstrumentId);
                        if (string.IsNullOrEmpty(posSymbol)) continue;
                        var posQuote = _marketDataProvider.GetLatestQuote(posSymbol);
                        if (posQuote is null) continue;
                        totalUnrealizedPnl = checked(totalUnrealizedPnl + pos.CalculateUnrealizedPnl(posQuote.EffectiveMarkPrice));
                    }
                }

                var effectiveAvailable = checked(account.AvailableBalance + Math.Min(0m, totalUnrealizedPnl));
                if (effectiveAvailable < reserveAmount)
                {
                    return Error.BusinessRule(
                        "account.insufficient_margin",
                        $"Insufficient cross-margin available balance. Required: {reserveAmount}, Effective Available: {effectiveAvailable}.");
                }

                var reserveFundsResult = account.ReserveFunds(reserveAmount, now);
                if (reserveFundsResult.IsFailure)
                {
                    return reserveFundsResult.Error;
                }
            }

            var orderResult = Order.Create(
                accountId,
                instrument.Id,
                request.Side,
                request.Type,
                request.Quantity,
                request.LimitPrice,
                request.StopPrice,
                effectiveCapPrice,
                reserveAmount,
                idempotencyKey,
                now,
                leverage,
                request.ReduceOnly,
                isLiquidation: false,
                takeProfitPrice: request.TakeProfitPrice,
                stopLossPrice: request.StopLossPrice);
            if (orderResult.IsFailure)
            {
                return orderResult.Error;
            }

            var order = orderResult.Value;
            _orderRepository.AddOrder(order);

            if (reserveAmount > 0m)
            {
                var ledgerResult = LedgerEntry.Create(
                    accountId,
                    LedgerEntryType.OrderReserve,
                    availableDelta: -reserveAmount,
                    reservedDelta: reserveAmount,
                    positionMarginDelta: 0m,
                    availableBalanceAfter: account.AvailableBalance,
                    reservedBalanceAfter: account.ReservedBalance,
                    positionMarginAfter: account.PositionMargin,
                    LedgerReferenceType.Order,
                    order.Id,
                    now,
                    $"Reserved order margin for {order.Leverage}x {order.Type} {order.Side} {order.Quantity.ToString(CultureInfo.InvariantCulture)} {instrument.Symbol}.");
                if (ledgerResult.IsFailure)
                {
                    return ledgerResult.Error;
                }

                _accountRepository.AddLedgerEntry(ledgerResult.Value);
                _outboxWriter.Enqueue(
                    TradingEventTypes.BalanceUpdated,
                    EventGroups.Account(accountId),
                    new BalanceUpdatedEvent(
                        account.Id,
                        account.Currency,
                        account.AvailableBalance,
                        account.ReservedBalance,
                        account.PositionMargin,
                        account.TotalBalance,
                        now),
                    now);
            }

            _outboxWriter.Enqueue(
                TradingEventTypes.OrderUpdated,
                EventGroups.Account(accountId),
                new OrderUpdatedEvent(
                    order.Id,
                    order.AccountId,
                    order.InstrumentId,
                    instrument.Symbol,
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

            await _unitOfWork.SaveChangesAsync(ct);

            var response = ToResponse(order, instrument.Symbol);
            var json = JsonSerializer.Serialize(response, JsonOptions);
            await _idempotencyStore.MarkCompletedAsync(idempotencyRecordId, CreatedStatusCode, json, ct);

            return Result.Success(response);
        }, cancellationToken);
    }

    private async Task<Result<OrderResponse>> ExecuteCancelOrderAsync(
        Guid orderId,
        Guid idempotencyRecordId,
        CancellationToken cancellationToken)
    {
        var accountId = _currentUser.AccountId;
        var meta = await _orderRepository.GetOwnershipMetaAsync(orderId, cancellationToken);
        if (meta is null || meta.AccountId != accountId)
        {
            return Error.NotFound("order.not_found", "Order was not found.");
        }

        var instrument = await _instrumentRepository.GetByIdAsync(meta.InstrumentId, cancellationToken);
        var symbol = instrument?.Symbol ?? string.Empty;
        var now = _clock.UtcNow;

        return await _transactionRunner.ExecuteInTransactionAsync<Result<OrderResponse>>(async ct =>
        {
            // Mandatory global lock order: TradingAccount -> Order
            var account = await _rowLocker.LockAccountAsync(accountId, ct);
            if (account is null)
            {
                return Error.NotFound("account.not_found", "Trading account was not found.");
            }

            var order = await _rowLocker.LockOrderAsync(orderId, ct);
            if (order is null || order.AccountId != accountId)
            {
                return Error.NotFound("order.not_found", "Order was not found.");
            }

            var cancelResult = order.Cancel(now);
            if (cancelResult.IsFailure)
            {
                return cancelResult.Error;
            }

            var releasedAmount = cancelResult.Value;
            if (releasedAmount > 0m)
            {
                var releaseResult = account.ReleaseFunds(releasedAmount, now);
                if (releaseResult.IsFailure)
                {
                    return releaseResult.Error;
                }

                var ledgerResult = LedgerEntry.Create(
                    accountId,
                    LedgerEntryType.OrderCancelRelease,
                    availableDelta: releasedAmount,
                    reservedDelta: -releasedAmount,
                    positionMarginDelta: 0m,
                    availableBalanceAfter: account.AvailableBalance,
                    reservedBalanceAfter: account.ReservedBalance,
                    positionMarginAfter: account.PositionMargin,
                    LedgerReferenceType.Order,
                    order.Id,
                    now,
                    $"Released order margin after cancelling {symbol} order.");
                if (ledgerResult.IsFailure)
                {
                    return ledgerResult.Error;
                }

                _accountRepository.AddLedgerEntry(ledgerResult.Value);
                _outboxWriter.Enqueue(
                    TradingEventTypes.BalanceUpdated,
                    EventGroups.Account(accountId),
                    new BalanceUpdatedEvent(
                        account.Id,
                        account.Currency,
                        account.AvailableBalance,
                        account.ReservedBalance,
                        account.PositionMargin,
                        account.TotalBalance,
                        now),
                    now);
            }

            _outboxWriter.Enqueue(
                TradingEventTypes.OrderUpdated,
                EventGroups.Account(accountId),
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

            await _unitOfWork.SaveChangesAsync(ct);

            var response = ToResponse(order, symbol);
            var json = JsonSerializer.Serialize(response, JsonOptions);
            await _idempotencyStore.MarkCompletedAsync(idempotencyRecordId, OkStatusCode, json, ct);

            return Result.Success(response);
        }, cancellationToken);
    }

    private static Error? ValidateInstrumentConstraints(PlaceOrderRequest request, Instrument instrument)
    {
        if (request.Quantity < instrument.MinQuantity)
        {
            return Error.Validation(
                "order.below_min_quantity",
                $"Quantity must be at least {instrument.MinQuantity} for '{instrument.Symbol}'.");
        }

        if (request.Quantity > instrument.MaxQuantity)
        {
            return Error.Validation(
                "order.exceeds_max_quantity",
                $"Quantity must not exceed {instrument.MaxQuantity} for '{instrument.Symbol}'.");
        }

        if (!MoneyMath.IsMultipleOfStep(request.Quantity, instrument.LotSize))
        {
            return Error.Validation(
                "order.invalid_lot_size",
                $"Quantity must be a multiple of lot size {instrument.LotSize} for '{instrument.Symbol}'.");
        }

        if (request.LimitPrice.HasValue && !MoneyMath.IsMultipleOfStep(request.LimitPrice.Value, instrument.TickSize))
        {
            return Error.Validation(
                "order.invalid_tick_size",
                $"Limit price must be a multiple of tick size {instrument.TickSize} for '{instrument.Symbol}'.");
        }

        if (request.StopPrice.HasValue && !MoneyMath.IsMultipleOfStep(request.StopPrice.Value, instrument.TickSize))
        {
            return Error.Validation(
                "order.invalid_tick_size",
                $"Stop price must be a multiple of tick size {instrument.TickSize} for '{instrument.Symbol}'.");
        }

        if (request.TakeProfitPrice.HasValue && !MoneyMath.IsMultipleOfStep(request.TakeProfitPrice.Value, instrument.TickSize))
        {
            return Error.Validation(
                "order.invalid_tick_size",
                $"Take-profit price must be a multiple of tick size {instrument.TickSize} for '{instrument.Symbol}'.");
        }

        if (request.StopLossPrice.HasValue && !MoneyMath.IsMultipleOfStep(request.StopLossPrice.Value, instrument.TickSize))
        {
            return Error.Validation(
                "order.invalid_tick_size",
                $"Stop-loss price must be a multiple of tick size {instrument.TickSize} for '{instrument.Symbol}'.");
        }

        return null;
    }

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

    private static Result<IdempotentCommandResult<OrderResponse>>? HandleNonAcquiredIdempotency(
        IdempotencyAcquireResult acquire,
        int defaultStatusCode)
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
            IdempotencyAcquireStatus.Replayed => DeserializeReplay(acquire, defaultStatusCode),
            _ => Error.Failure("idempotency.unknown_state", "Unexpected idempotency state.")
        };
    }

    private static Result<IdempotentCommandResult<OrderResponse>> DeserializeReplay(
        IdempotencyAcquireResult acquire,
        int defaultStatusCode)
    {
        if (string.IsNullOrWhiteSpace(acquire.CachedResponseBody))
        {
            return Error.Failure("idempotency.corrupt_cache", "Cached idempotent response body is missing.");
        }

        var payload = JsonSerializer.Deserialize<OrderResponse>(acquire.CachedResponseBody, JsonOptions);
        if (payload is null)
        {
            return Error.Failure("idempotency.corrupt_cache", "Cached idempotent response could not be deserialized.");
        }

        return Result.Success(new IdempotentCommandResult<OrderResponse>(
            payload,
            acquire.CachedStatusCode ?? defaultStatusCode,
            IsReplayed: true));
    }

    private static OrderResponse ToResponse(Order order, string symbol) =>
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
}
