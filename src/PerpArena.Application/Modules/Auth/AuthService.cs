using FluentValidation;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PerpArena.Application.Abstractions;
using PerpArena.Application.Options;
using PerpArena.Domain.Accounts;
using PerpArena.Domain.Common;
using PerpArena.Domain.Identity;

namespace PerpArena.Application.Modules.Auth;

public sealed class AuthService : IAuthService
{
    private readonly IAuthRepository _authRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ITransactionRunner _transactionRunner;
    private readonly IPasswordHasher _passwordHasher;
    private readonly ITokenService _tokenService;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;
    private readonly TradingOptions _tradingOptions;
    private readonly IValidator<RegisterRequest> _registerValidator;
    private readonly IValidator<LoginRequest> _loginValidator;
    private readonly IValidator<RefreshTokenRequest> _refreshValidator;
    private readonly IValidator<LogoutRequest> _logoutValidator;
    private readonly ILogger<AuthService> _logger;

    public AuthService(
        IAuthRepository authRepository,
        IUnitOfWork unitOfWork,
        ITransactionRunner transactionRunner,
        IPasswordHasher passwordHasher,
        ITokenService tokenService,
        ICurrentUser currentUser,
        IClock clock,
        IOptions<TradingOptions> tradingOptions,
        IValidator<RegisterRequest> registerValidator,
        IValidator<LoginRequest> loginValidator,
        IValidator<RefreshTokenRequest> refreshValidator,
        IValidator<LogoutRequest> logoutValidator,
        ILogger<AuthService> logger)
    {
        _authRepository = authRepository;
        _unitOfWork = unitOfWork;
        _transactionRunner = transactionRunner;
        _passwordHasher = passwordHasher;
        _tokenService = tokenService;
        _currentUser = currentUser;
        _clock = clock;
        _tradingOptions = tradingOptions.Value;
        _registerValidator = registerValidator;
        _loginValidator = loginValidator;
        _refreshValidator = refreshValidator;
        _logoutValidator = logoutValidator;
        _logger = logger;
    }

    public async Task<Result<AuthResponse>> RegisterAsync(
        RegisterRequest request,
        CancellationToken cancellationToken = default)
    {
        var validationError = await ValidateAsync(_registerValidator, request, cancellationToken);
        if (validationError is not null)
        {
            return validationError;
        }

        var normalizedEmail = request.Email.Trim().ToLowerInvariant();
        if (await _authRepository.EmailExistsAsync(normalizedEmail, cancellationToken))
        {
            return Error.Conflict("auth.email_already_exists", "An account with this email already exists.");
        }

        var now = _clock.UtcNow;
        var passwordHash = _passwordHasher.Hash(request.Password);
        var userResult = User.Create(normalizedEmail, passwordHash, now);
        if (userResult.IsFailure)
        {
            return userResult.Error;
        }

        var user = userResult.Value;
        var initialBalance = _tradingOptions.InitialVirtualBalance;
        var accountResult = TradingAccount.Create(user.Id, _tradingOptions.DefaultCurrency, initialBalance, now);
        if (accountResult.IsFailure)
        {
            return accountResult.Error;
        }

        var account = accountResult.Value;
        var ledgerResult = LedgerEntry.Create(
            account.Id,
            LedgerEntryType.InitialDeposit,
            availableDelta: initialBalance,
            reservedDelta: 0m,
            positionMarginDelta: 0m,
            availableBalanceAfter: initialBalance,
            reservedBalanceAfter: 0m,
            positionMarginAfter: 0m,
            LedgerReferenceType.AccountProvisioning,
            referenceId: account.Id,
            createdAt: now,
            description: "Initial virtual account funding.");
        if (ledgerResult.IsFailure)
        {
            return ledgerResult.Error;
        }

        var generatedRefresh = _tokenService.GenerateRefreshToken();
        var refreshResult = RefreshToken.Create(
            user.Id,
            generatedRefresh.TokenHash,
            Guid.CreateVersion7(),
            generatedRefresh.ExpiresAt,
            now);
        if (refreshResult.IsFailure)
        {
            return refreshResult.Error;
        }

        var saved = await _transactionRunner.ExecuteInTransactionAsync(async ct =>
        {
            _authRepository.AddUser(user);
            _authRepository.AddTradingAccount(account);
            _authRepository.AddLedgerEntry(ledgerResult.Value);
            _authRepository.AddRefreshToken(refreshResult.Value);

            var ok = await _authRepository.SaveChangesHandlingUniqueViolationAsync(ct);
            return ok
                ? Result.Success()
                : Result.Failure(Error.Conflict("auth.email_already_exists", "An account with this email already exists."));
        }, cancellationToken);

        if (saved.IsFailure)
        {
            return saved.Error;
        }

        var accessToken = _tokenService.GenerateAccessToken(user.Id, account.Id, user.Email, user.SecurityStamp);

        _logger.LogInformation(
            "Registered new user {UserId} with virtual trading account {AccountId} funded with {InitialBalance} {Currency}.",
            user.Id,
            account.Id,
            initialBalance,
            account.Currency);

        return Result.Success(BuildAuthResponse(accessToken, generatedRefresh, user, account));
    }

    public async Task<Result<AuthResponse>> LoginAsync(
        LoginRequest request,
        CancellationToken cancellationToken = default)
    {
        var validationError = await ValidateAsync(_loginValidator, request, cancellationToken);
        if (validationError is not null)
        {
            return validationError;
        }

        var normalizedEmail = request.Email.Trim().ToLowerInvariant();
        var user = await _authRepository.GetUserByEmailAsync(normalizedEmail, cancellationToken);
        if (user is null || !user.IsActive)
        {
            return Error.Unauthorized("auth.invalid_credentials", "Invalid email or password.");
        }

        var now = _clock.UtcNow;
        if (user.IsLockedOut(now))
        {
            return Error.Unauthorized(
                "auth.account_locked",
                "Account is temporarily locked due to too many failed login attempts.");
        }

        if (!_passwordHasher.Verify(request.Password, user.PasswordHash))
        {
            user.RecordFailedLogin(now);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            return Error.Unauthorized("auth.invalid_credentials", "Invalid email or password.");
        }

        var account = await _authRepository.GetAccountByUserIdAsync(user.Id, cancellationToken);
        if (account is null)
        {
            return Error.Failure("auth.account_missing", "Trading account could not be found for user.");
        }

        var generatedRefresh = _tokenService.GenerateRefreshToken();
        var refreshResult = RefreshToken.Create(
            user.Id,
            generatedRefresh.TokenHash,
            Guid.CreateVersion7(),
            generatedRefresh.ExpiresAt,
            now);
        if (refreshResult.IsFailure)
        {
            return refreshResult.Error;
        }

        await _transactionRunner.ExecuteInTransactionAsync(async ct =>
        {
            user.RecordSuccessfulLogin(now);
            _authRepository.AddRefreshToken(refreshResult.Value);
            await _unitOfWork.SaveChangesAsync(ct);
            return Result.Success();
        }, cancellationToken);

        var accessToken = _tokenService.GenerateAccessToken(user.Id, account.Id, user.Email, user.SecurityStamp);
        return Result.Success(BuildAuthResponse(accessToken, generatedRefresh, user, account));
    }

    public async Task<Result<AuthResponse>> RefreshAsync(
        RefreshTokenRequest request,
        CancellationToken cancellationToken = default)
    {
        var validationError = await ValidateAsync(_refreshValidator, request, cancellationToken);
        if (validationError is not null)
        {
            return validationError;
        }

        var now = _clock.UtcNow;
        var tokenHash = _tokenService.HashRefreshToken(request.RefreshToken);
        var existingToken = await _authRepository.GetRefreshTokenByHashAsync(tokenHash, cancellationToken);
        if (existingToken is null)
        {
            return Error.Unauthorized("auth.invalid_refresh_token", "Invalid refresh token.");
        }

        if (existingToken.IsRevoked)
        {
            await _transactionRunner.ExecuteInTransactionAsync(async ct =>
            {
                var activeFamilyTokens = await _authRepository.GetActiveTokensByFamilyAsync(existingToken.FamilyId, ct);
                foreach (var familyToken in activeFamilyTokens)
                {
                    familyToken.Revoke(now);
                }

                await _unitOfWork.SaveChangesAsync(ct);
                return Result.Success();
            }, cancellationToken);

            _logger.LogWarning(
                "Refresh token reuse detected for UserId={UserId}, FamilyId={FamilyId}. Entire session family revoked.",
                existingToken.UserId,
                existingToken.FamilyId);

            return Error.Unauthorized(
                "auth.refresh_token_reused",
                "Refresh token reuse detected. Session family has been revoked.");
        }

        if (existingToken.IsExpired(now))
        {
            existingToken.Revoke(now);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            return Error.Unauthorized("auth.refresh_token_expired", "Refresh token has expired.");
        }

        var user = await _authRepository.GetUserByIdAsync(existingToken.UserId, cancellationToken);
        if (user is null || !user.IsActive)
        {
            return Error.Unauthorized("auth.invalid_refresh_token", "Invalid refresh token.");
        }

        var account = await _authRepository.GetAccountByUserIdAsync(user.Id, cancellationToken);
        if (account is null)
        {
            return Error.Failure("auth.account_missing", "Trading account could not be found for user.");
        }

        var generatedRefresh = _tokenService.GenerateRefreshToken();
        var replacementResult = RefreshToken.Create(
            user.Id,
            generatedRefresh.TokenHash,
            existingToken.FamilyId,
            generatedRefresh.ExpiresAt,
            now);
        if (replacementResult.IsFailure)
        {
            return replacementResult.Error;
        }

        var replacementToken = replacementResult.Value;

        await _transactionRunner.ExecuteInTransactionAsync(async ct =>
        {
            existingToken.Revoke(now, replacementToken.Id);
            _authRepository.AddRefreshToken(replacementToken);
            await _unitOfWork.SaveChangesAsync(ct);
            return Result.Success();
        }, cancellationToken);

        var accessToken = _tokenService.GenerateAccessToken(user.Id, account.Id, user.Email, user.SecurityStamp);
        return Result.Success(BuildAuthResponse(accessToken, generatedRefresh, user, account));
    }

    public async Task<Result> LogoutAsync(
        LogoutRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.IsAuthenticated)
        {
            return Result.Failure(Error.Unauthorized("auth.unauthenticated", "Authentication is required."));
        }

        var validationError = await ValidateAsync(_logoutValidator, request, cancellationToken);
        if (validationError is not null)
        {
            return Result.Failure(validationError);
        }

        var tokenHash = _tokenService.HashRefreshToken(request.RefreshToken);
        var token = await _authRepository.GetRefreshTokenByHashAsync(tokenHash, cancellationToken);
        if (token is null)
        {
            return Result.Failure(Error.Unauthorized("auth.invalid_refresh_token", "Invalid refresh token."));
        }

        // Prevent cross-user token revocation (IDOR protection).
        if (token.UserId != _currentUser.UserId)
        {
            return Result.Failure(Error.Forbidden("auth.forbidden_token", "Cannot revoke a token belonging to another user."));
        }

        var now = _clock.UtcNow;
        await _transactionRunner.ExecuteInTransactionAsync(async ct =>
        {
            var activeFamilyTokens = await _authRepository.GetActiveTokensByFamilyAsync(token.FamilyId, ct);
            foreach (var familyToken in activeFamilyTokens)
            {
                familyToken.Revoke(now);
            }

            if (!token.IsRevoked)
            {
                token.Revoke(now);
            }

            await _unitOfWork.SaveChangesAsync(ct);
            return Result.Success();
        }, cancellationToken);

        return Result.Success();
    }

    public async Task<Result<CurrentUserProfileResponse>> GetCurrentProfileAsync(
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.IsAuthenticated)
        {
            return Error.Unauthorized("auth.unauthenticated", "Authentication is required.");
        }

        var user = await _authRepository.GetUserByIdAsync(_currentUser.UserId, cancellationToken);
        if (user is null || !user.IsActive)
        {
            return Error.NotFound("auth.user_not_found", "User profile was not found.");
        }

        var account = await _authRepository.GetAccountByUserIdAsync(user.Id, cancellationToken);
        if (account is null)
        {
            return Error.NotFound("auth.account_not_found", "Trading account was not found.");
        }

        return Result.Success(new CurrentUserProfileResponse(
            user.Id,
            account.Id,
            user.Email,
            account.Currency,
            account.AvailableBalance,
            account.ReservedBalance,
            account.PositionMargin,
            account.TotalBalance,
            account.DefaultLeverage,
            user.CreatedAt));
    }

    private static AuthResponse BuildAuthResponse(
        AccessTokenResult accessToken,
        GeneratedRefreshToken refreshToken,
        User user,
        TradingAccount account) =>
        new(
            accessToken.Token,
            accessToken.ExpiresAt,
            refreshToken.RawToken,
            refreshToken.ExpiresAt,
            new AuthUserDto(
                user.Id,
                account.Id,
                user.Email,
                account.Currency,
                account.AvailableBalance,
                account.ReservedBalance,
                account.PositionMargin,
                account.DefaultLeverage));

    private static async Task<Error?> ValidateAsync<T>(
        IValidator<T> validator,
        T instance,
        CancellationToken cancellationToken)
    {
        var result = await validator.ValidateAsync(instance, cancellationToken);
        if (result.IsValid)
        {
            return null;
        }

        var message = string.Join(" ", result.Errors.Select(e => e.ErrorMessage).Distinct());
        return Error.Validation("validation.failed", message);
    }
}
