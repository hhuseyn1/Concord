using Concord.Application.Enums;
using Concord.Application.Models;
using Concord.Domain.Entities;
using Concord.Domain.Exceptions;
using Concord.Infrastructure.Context;
using Concord.Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Stripe;

namespace Concord.Infrastructure.Services;

public class StarsService(
    ApplicationDbContext context,
    StripeClient stripeClient,
    IOptions<StripeSettings> stripeOptions,
    StripeCustomerService stripeCustomerService,
    FriendsService friendsService)
{
    private const string PurchaseIdMetadataKey = "PurchaseId";

    private readonly ApplicationDbContext _context = context;
    private readonly StripeClient _stripeClient = stripeClient;
    private readonly StripeSettings _stripeSettings = stripeOptions.Value;
    private readonly StripeCustomerService _stripeCustomerService = stripeCustomerService;
    private readonly FriendsService _friendsService = friendsService;

    public static StarsConfigResponse GetConfig()
    {
        return new StarsConfigResponse
        {
            ChatRewardAmount = StarsConstants.ChatRewardAmount,
            ChatRewardCooldownSeconds = StarsConstants.ChatRewardCooldownSeconds,
            ChatRewardDailyCap = StarsConstants.ChatRewardDailyCap,
            PremiumTrialCostStars = StarsConstants.PremiumTrialCostStars,
            PremiumTrialDurationDays = StarsConstants.PremiumTrialDurationDays,
            Packages = StarsConstants.Packages
                .Select(package => new StarPackageResponse
                {
                    Id = package.Id,
                    Stars = package.Stars,
                    PriceAmount = package.PriceAmount,
                    Currency = package.Currency
                })
                .ToList()
        };
    }

    public async Task<StarWalletResponse> GetWalletAsync(Guid userId)
    {
        var user = await _context.Users.FirstOrDefaultAsync(user => user.Id == userId);

        if (user is null)
            throw new UserNotFoundException(userId);

        var trialActive = IsTrialActive(user);
        var hasActiveSubscription = await HasActiveSubscriptionAsync(userId);

        return new StarWalletResponse
        {
            Balance = user.StarsBalance,
            PremiumTrialActive = trialActive,
            PremiumTrialExpiresAt = user.PremiumTrialExpiresAt,
            HasActivePremium = trialActive || hasActiveSubscription
        };
    }

    public async Task<PagedResult<StarTransactionResponse>> GetTransactionsAsync(Guid userId, int page, int pageSize)
    {
        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, GlobalConstants.MaxPageSize);

        var query = _context.StarTransactions.Where(transaction => transaction.UserId == userId);

        var totalCount = await query.CountAsync();

        var transactions = await query
            .OrderByDescending(transaction => transaction.Created)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        var counterpartyIds = transactions
            .Where(transaction => transaction.CounterpartyUserId.HasValue)
            .Select(transaction => transaction.CounterpartyUserId!.Value)
            .Distinct()
            .ToList();

        var usernamesById = await _context.Users
            .Where(user => counterpartyIds.Contains(user.Id))
            .ToDictionaryAsync(user => user.Id, user => user.Username);

        return new PagedResult<StarTransactionResponse>
        {
            Items = transactions
                .Select(transaction => new StarTransactionResponse
                {
                    Id = transaction.Id,
                    Type = transaction.Type,
                    Amount = transaction.Amount,
                    BalanceAfter = transaction.BalanceAfter,
                    CounterpartyUsername = transaction.CounterpartyUserId.HasValue
                        ? usernamesById.GetValueOrDefault(transaction.CounterpartyUserId.Value)
                        : null,
                    Created = transaction.Created
                })
                .ToList(),
            Page = page,
            PageSize = pageSize,
            TotalCount = totalCount
        };
    }

    public async Task<TransferStarsResponse> TransferAsync(Guid senderId, TransferStarsRequest request)
    {
        if (request.Amount <= 0)
            throw new ParameterValidationException(nameof(request.Amount), "Amount must be positive.");

        if (request.RecipientUserId == senderId)
            throw new CannotTargetSelfException();

        if (string.IsNullOrWhiteSpace(request.IdempotencyKey))
            throw new ParameterValidationException(nameof(request.IdempotencyKey));

        var existing = await _context.StarTransactions.FirstOrDefaultAsync(transaction =>
            transaction.UserId == senderId &&
            transaction.Type == StarTransactionType.TransferSent &&
            transaction.IdempotencyKey == request.IdempotencyKey);

        if (existing is not null)
            return new TransferStarsResponse { Balance = existing.BalanceAfter };

        var recipient = await _context.Users.FirstOrDefaultAsync(user => user.Id == request.RecipientUserId);

        if (recipient is null || recipient.Disabled.HasValue)
            throw new UserNotFoundException(request.RecipientUserId);

        var areFriends = await _friendsService.AreFriendsAsync(senderId, request.RecipientUserId);

        if (!areFriends)
            throw new NotFriendsException();

        await using var transaction = await _context.Database.BeginTransactionAsync();

        var debitedRows = await _context.Users
            .Where(user => user.Id == senderId && user.StarsBalance >= request.Amount)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(user => user.StarsBalance, user => user.StarsBalance - request.Amount));

        if (debitedRows == 0)
            throw new InsufficientStarsBalanceException();

        var senderBalance = await _context.Users
            .Where(user => user.Id == senderId)
            .Select(user => user.StarsBalance)
            .FirstAsync();

        await _context.Users
            .Where(user => user.Id == request.RecipientUserId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(user => user.StarsBalance, user => user.StarsBalance + request.Amount));

        var recipientBalance = await _context.Users
            .Where(user => user.Id == request.RecipientUserId)
            .Select(user => user.StarsBalance)
            .FirstAsync();

        _context.StarTransactions.Add(new StarTransaction
        {
            UserId = senderId,
            Type = StarTransactionType.TransferSent,
            Amount = -request.Amount,
            BalanceAfter = senderBalance,
            CounterpartyUserId = request.RecipientUserId,
            IdempotencyKey = request.IdempotencyKey
        });

        _context.StarTransactions.Add(new StarTransaction
        {
            UserId = request.RecipientUserId,
            Type = StarTransactionType.TransferReceived,
            Amount = request.Amount,
            BalanceAfter = recipientBalance,
            CounterpartyUserId = senderId
        });

        await _context.SaveChangesAsync();
        await transaction.CommitAsync();

        return new TransferStarsResponse { Balance = senderBalance };
    }

    public async Task<ActivatePremiumTrialResponse> ActivatePremiumTrialAsync(Guid userId, ActivatePremiumTrialRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.IdempotencyKey))
            throw new ParameterValidationException(nameof(request.IdempotencyKey));

        var existing = await _context.StarTransactions.FirstOrDefaultAsync(transaction =>
            transaction.UserId == userId &&
            transaction.Type == StarTransactionType.PremiumTrialPurchase &&
            transaction.IdempotencyKey == request.IdempotencyKey);

        if (existing is not null)
        {
            var existingUser = await _context.Users.FirstOrDefaultAsync(user => user.Id == userId);

            if (existingUser is null)
                throw new UserNotFoundException(userId);

            return new ActivatePremiumTrialResponse
            {
                Balance = existing.BalanceAfter,
                PremiumTrialExpiresAt = existingUser.PremiumTrialExpiresAt ?? existingUser.Created
            };
        }

        var user = await _context.Users.FirstOrDefaultAsync(user => user.Id == userId);

        if (user is null)
            throw new UserNotFoundException(userId);

        if (IsTrialActive(user))
            throw new PremiumTrialAlreadyActiveException();

        if (await HasActiveSubscriptionAsync(userId))
            throw new PremiumTrialAlreadyActiveException();

        await using var transaction = await _context.Database.BeginTransactionAsync();

        var now = DateTime.UtcNow;
        var expiresAt = now.AddDays(StarsConstants.PremiumTrialDurationDays);

        var debitedRows = await _context.Users
            .Where(u => u.Id == userId &&
                        u.StarsBalance >= StarsConstants.PremiumTrialCostStars &&
                        (u.PremiumTrialExpiresAt == null || u.PremiumTrialExpiresAt <= now))
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(u => u.StarsBalance, u => u.StarsBalance - StarsConstants.PremiumTrialCostStars)
                .SetProperty(u => u.PremiumTrialExpiresAt, expiresAt));

        if (debitedRows == 0)
        {
            if (await _context.Users.AnyAsync(u => u.Id == userId && u.PremiumTrialExpiresAt > now))
                throw new PremiumTrialAlreadyActiveException();

            throw new InsufficientStarsBalanceException();
        }

        var balanceAfter = await GetBalanceAsync(userId);

        _context.StarTransactions.Add(new StarTransaction
        {
            UserId = userId,
            Type = StarTransactionType.PremiumTrialPurchase,
            Amount = -StarsConstants.PremiumTrialCostStars,
            BalanceAfter = balanceAfter,
            IdempotencyKey = request.IdempotencyKey
        });

        await _context.SaveChangesAsync();
        await transaction.CommitAsync();

        return new ActivatePremiumTrialResponse
        {
            Balance = balanceAfter,
            PremiumTrialExpiresAt = expiresAt
        };
    }

    public async Task TryGrantChatRewardAsync(Guid userId, string? content)
    {
        var trimmed = content?.Trim() ?? string.Empty;

        if (trimmed.Length < StarsConstants.ChatRewardMinMessageLength)
            return;

        var now = DateTime.UtcNow;
        var cooldownEnd = now.AddSeconds(-StarsConstants.ChatRewardCooldownSeconds);
        var today = DateOnly.FromDateTime(now.AddHours(GlobalConstants.TimeZoneOffsetHours));

        await using var transaction = await _context.Database.BeginTransactionAsync();

        var rewardedRows = await _context.Users
            .Where(user => user.Id == userId &&
                           (user.LastStarRewardAt == null || user.LastStarRewardAt <= cooldownEnd) &&
                           (user.StarsEarnedTodayDate == null ||
                            user.StarsEarnedTodayDate != today ||
                            user.StarsEarnedToday + StarsConstants.ChatRewardAmount <= StarsConstants.ChatRewardDailyCap))
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(user => user.StarsBalance, user => user.StarsBalance + StarsConstants.ChatRewardAmount)
                .SetProperty(user => user.LastStarRewardAt, now)
                .SetProperty(user => user.StarsEarnedToday, user => user.StarsEarnedTodayDate == today
                    ? user.StarsEarnedToday + StarsConstants.ChatRewardAmount
                    : StarsConstants.ChatRewardAmount)
                .SetProperty(user => user.StarsEarnedTodayDate, today));

        if (rewardedRows == 0)
            return;

        _context.StarTransactions.Add(new StarTransaction
        {
            UserId = userId,
            Type = StarTransactionType.ChatReward,
            Amount = StarsConstants.ChatRewardAmount,
            BalanceAfter = await GetBalanceAsync(userId)
        });

        await _context.SaveChangesAsync();
        await transaction.CommitAsync();
    }

    public async Task<CreateStarsCheckoutSessionResponse> CreateCheckoutSessionAsync(Guid userId, string packageId)
    {
        var package = StarsConstants.Packages.FirstOrDefault(package => package.Id == packageId);

        if (package is null)
            throw new StarPackageNotFoundException();

        var user = await _context.Users.FirstOrDefaultAsync(user => user.Id == userId);

        if (user is null)
            throw new UserNotFoundException(userId);

        var customerId = await _stripeCustomerService.GetOrCreateStripeCustomerIdAsync(user);

        var purchase = new StarPurchase
        {
            UserId = userId,
            PackageId = package.Id,
            StarsGranted = package.Stars,
            PriceAmount = package.PriceAmount,
            Currency = package.Currency,
            Status = StarPurchaseStatus.Pending,
            PaymentProvider = "stripe"
        };

        _context.StarPurchases.Add(purchase);
        await _context.SaveChangesAsync();

        var options = new Stripe.Checkout.SessionCreateOptions
        {
            Mode = "payment",
            Customer = customerId,
            ClientReferenceId = purchase.Id.ToString(),
            UiMode = "hosted",
            BillingAddressCollection = "auto",
            AutomaticTax = new Stripe.Checkout.SessionAutomaticTaxOptions
            {
                Enabled = false
            },
            AllowPromotionCodes = false,
            SuccessUrl = AppendPurchaseIdQueryParam(_stripeSettings.StarsSuccessUrl, purchase.Id),
            CancelUrl = _stripeSettings.StarsCancelUrl,
            Metadata = new Dictionary<string, string>
            {
                ["Type"] = "StarsPurchase"
            },
            PaymentIntentData = new Stripe.Checkout.SessionPaymentIntentDataOptions
            {
                Metadata = new Dictionary<string, string>
                {
                    [PurchaseIdMetadataKey] = purchase.Id.ToString()
                }
            },
            LineItems =
            [
                new Stripe.Checkout.SessionLineItemOptions
                {
                    Quantity = 1,
                    PriceData = new Stripe.Checkout.SessionLineItemPriceDataOptions
                    {
                        Currency = package.Currency,
                        UnitAmountDecimal = package.PriceAmount * 100,
                        ProductData = new Stripe.Checkout.SessionLineItemPriceDataProductDataOptions
                        {
                            Name = $"{package.Stars} Concord Stars"
                        }
                    }
                }
            ]
        };

        var service = new Stripe.Checkout.SessionService(_stripeClient);
        var session = await service.CreateAsync(options);

        purchase.StripeCheckoutSessionId = session.Id;
        await _context.SaveChangesAsync();

        return new CreateStarsCheckoutSessionResponse { Url = session.Url, PurchaseId = purchase.Id };
    }

    private static string AppendPurchaseIdQueryParam(string successUrl, Guid purchaseId)
    {
        if (string.IsNullOrWhiteSpace(successUrl))
            return successUrl;

        var separator = successUrl.Contains('?') ? '&' : '?';

        return $"{successUrl}{separator}purchase_id={purchaseId}";
    }

    public async Task<StarPurchaseStatus> GetPurchaseStatusAsync(Guid userId, Guid purchaseId)
    {
        var purchase = await _context.StarPurchases.FirstOrDefaultAsync(purchase => purchase.Id == purchaseId);

        if (purchase is null)
            throw new StarPurchaseNotFoundException();

        if (purchase.UserId != userId)
            throw new AccessDeniedException();

        return purchase.Status;
    }

    public async Task CompleteStarsPurchaseAsync(Stripe.Checkout.Session session)
    {
        if (!Guid.TryParse(session.ClientReferenceId, out var purchaseId))
            return;

        await UpdatePurchaseAsync(purchaseId, purchase =>
        {
            purchase.StripePaymentIntentId ??= session.PaymentIntentId;

            // Delayed payment methods complete the checkout as unpaid and send another event once the money arrives.
            if (session.PaymentStatus != "paid" || purchase.Status == StarPurchaseStatus.Completed)
                return;

            purchase.Status = StarPurchaseStatus.Completed;
            purchase.CompletedAt = DateTime.UtcNow;
        });
    }

    public async Task FailStarsPurchaseAsync(Stripe.Checkout.Session session)
    {
        if (!Guid.TryParse(session.ClientReferenceId, out var purchaseId))
            return;

        await UpdatePurchaseAsync(purchaseId, purchase =>
        {
            if (purchase.Status == StarPurchaseStatus.Pending)
                purchase.Status = StarPurchaseStatus.Failed;
        });
    }

    public async Task RefundStarsPurchaseAsync(Charge charge)
    {
        var purchaseId = Guid.TryParse(charge.Metadata?.GetValueOrDefault(PurchaseIdMetadataKey), out var metadataPurchaseId)
            ? metadataPurchaseId
            : await FindPurchaseIdAsync(charge.PaymentIntentId);

        if (purchaseId is null)
            return;

        // Stripe can deliver events late or twice; the refunded total only grows.
        await UpdatePurchaseAsync(purchaseId.Value, purchase =>
            purchase.RefundedStars = Math.Max(
                purchase.RefundedStars,
                GetProportionalStars(purchase.StarsGranted, charge.AmountRefunded, charge.Amount)));
    }

    public async Task SetStarsPurchaseDisputeAsync(Dispute dispute, bool fundsWithdrawn)
    {
        var purchaseId = await FindPurchaseIdAsync(dispute.PaymentIntentId);

        if (purchaseId is null)
            return;

        await UpdatePurchaseAsync(purchaseId.Value, purchase =>
            purchase.DisputedStars = fundsWithdrawn
                ? GetProportionalStars(purchase.StarsGranted, dispute.Amount, (long)(purchase.PriceAmount * 100))
                : 0);
    }

    private async Task<Guid?> FindPurchaseIdAsync(string? paymentIntentId)
    {
        if (string.IsNullOrEmpty(paymentIntentId))
            return null;

        return await _context.StarPurchases
            .Where(purchase => purchase.StripePaymentIntentId == paymentIntentId)
            .Select(purchase => (Guid?)purchase.Id)
            .FirstOrDefaultAsync();
    }

    private static int GetProportionalStars(int stars, long amount, long totalAmount) =>
        amount >= totalAmount ? stars : (int)Math.Ceiling((decimal)stars * amount / totalAmount);

    private static int GetRevokedStars(StarPurchase purchase) =>
        Math.Min(purchase.StarsGranted, purchase.RefundedStars + purchase.DisputedStars);

    private async Task UpdatePurchaseAsync(Guid purchaseId, Action<StarPurchase> update)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync();

        // The row lock makes simultaneous webhook deliveries wait for each other.
        var purchase = await _context.StarPurchases
            .FromSql($"""SELECT * FROM "StarPurchase" WHERE "Id" = {purchaseId} FOR UPDATE""")
            .FirstOrDefaultAsync();

        if (purchase is null)
            return;

        var wasCompleted = purchase.Status == StarPurchaseStatus.Completed;
        var previouslyRevoked = wasCompleted ? GetRevokedStars(purchase) : 0;

        update(purchase);

        if (purchase.Status == StarPurchaseStatus.Completed)
        {
            if (!wasCompleted)
                await AddPurchaseTransactionAsync(purchase, StarTransactionType.PackagePurchase, purchase.StarsGranted);

            var revokedChange = GetRevokedStars(purchase) - previouslyRevoked;

            if (revokedChange != 0)
                await AddPurchaseTransactionAsync(purchase, StarTransactionType.PurchaseRefund, -revokedChange);
        }

        await _context.SaveChangesAsync();
        await transaction.CommitAsync();
    }

    // A refund may leave the balance below zero: the Stars could already have been spent or sent to someone else.
    private async Task AddPurchaseTransactionAsync(StarPurchase purchase, StarTransactionType type, int amount)
    {
        await _context.Users
            .Where(user => user.Id == purchase.UserId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(user => user.StarsBalance, user => user.StarsBalance + amount));

        _context.StarTransactions.Add(new StarTransaction
        {
            UserId = purchase.UserId,
            Type = type,
            Amount = amount,
            BalanceAfter = await GetBalanceAsync(purchase.UserId),
            RelatedPurchaseId = purchase.Id
        });
    }

    private async Task<int> GetBalanceAsync(Guid userId) =>
        await _context.Users
            .Where(user => user.Id == userId)
            .Select(user => user.StarsBalance)
            .FirstAsync();

    private static bool IsTrialActive(User user) =>
        user.PremiumTrialExpiresAt.HasValue && user.PremiumTrialExpiresAt.Value > DateTime.UtcNow;

    private async Task<bool> HasActiveSubscriptionAsync(Guid userId)
    {
        var latestStatus = await _context.Subscriptions
            .Where(subscription => subscription.UserId == userId)
            .OrderByDescending(subscription => subscription.Created)
            .Select(subscription => (SubscriptionStatus?)subscription.Status)
            .FirstOrDefaultAsync();

        return latestStatus is SubscriptionStatus.Active or SubscriptionStatus.PastDue;
    }
}
