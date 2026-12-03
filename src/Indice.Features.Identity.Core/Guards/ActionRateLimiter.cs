using Indice.Configuration;
using Indice.Features.Identity.Core.Data;
using Indice.Features.Identity.Core.Data.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Indice.Features.Identity.Core.Guards;

/// <summary>Options for the <see cref="IActionRateLimiter"/> implementation.</summary>
public class ActionRateLimiterOptions
{
    /// <summary>The section name in configuration.</summary>
    public static readonly string Name = "ActionRateLimiter";
    /// <summary>Default max attempts within the active window.</summary>
    public const int DefaultMaxAttempts = 5;
    /// <summary>Default sliding window in hours.</summary>
    public static readonly TimeSpan DefaultWindow = TimeSpan.FromHours(24);

    /// <summary>Maximum attempts allowed within the active window.</summary>
    public int MaxAttempts { get; set; } = DefaultMaxAttempts;
    /// <summary>Duration of the sliding window.</summary>
    public TimeSpan Window { get; set; } = DefaultWindow;
    /// <summary>Indicates whether the rate limiter is enabled.</summary>
    public bool Enabled { get; set; } = true;
}

/// <summary>Action names used with <see cref="IActionRateLimiter"/>.</summary>
public static class ActionRateLimiterActionNames
{
    /// <summary>Signing in with a user name that does not belong to a user (Identity UI login page and resource owner password grant).</summary>
    public const string Login = "Login";
    /// <summary>Sending a password reset email (forgot password page and API).</summary>
    public const string ForgotPassword = "Email:ForgotPassword";
    /// <summary>Sending a registration email confirmation link (Identity UI).</summary>
    public const string SendConfirmationEmail = "Email:SendConfirmationEmail";
    /// <summary>Sending an email change confirmation link (Identity UI).</summary>
    public const string ChangeEmail = "Email:ChangeEmail";
    /// <summary>Sending an email verification code (Identity UI).</summary>
    public const string VerificationEmail = "Email:VerificationEmail";
    /// <summary>Sending a phone number verification SMS (Identity UI).</summary>
    public const string ChangePhoneNumber = "Sms:ChangePhoneNumber";
    /// <summary>Sending a phone number verification SMS (my account API).</summary>
    public const string PhoneNumberChange = "Sms:PhoneNumberChange";

    /// <summary>
    /// Builds the action name used to count an action for an identifier (email, user name or phone number) that does not belong to a known user.
    /// Use it with a null user id in <see cref="IActionRateLimiter.CheckAndAdvanceAsync(string?, string, CancellationToken)"/>.
    /// </summary>
    /// <remarks>
    /// The identifier is trimmed and converted to upper case, so <c>Bob@example.com</c> and <c>bob@example.com</c> share one counter.
    /// It is stored as part of the action name, which is truncated to fit the 256 character <see cref="UserRateCounter.ActionName"/> column.
    /// Identifiers that are too long to fit therefore share a counter when they start with the same characters.
    /// </remarks>
    /// <param name="actionName">One of the action names in <see cref="ActionRateLimiterActionNames"/>.</param>
    /// <param name="identifier">The email, user name or phone number that was entered.</param>
    /// <returns>The action name in the form <c>{actionName}:{IDENTIFIER}</c>, for example <c>Email:ForgotPassword:BOB@EXAMPLE.COM</c>.</returns>
    /// <exception cref="ArgumentException"><paramref name="actionName"/> leaves no room for the identifier.</exception>
    public static string ForIdentifier(string actionName, string identifier) {
        ArgumentException.ThrowIfNullOrWhiteSpace(actionName);
        ArgumentException.ThrowIfNullOrWhiteSpace(identifier);
        var prefix = $"{actionName}:";
        var maxIdentifierLength = TextSizePresets.M256 - prefix.Length;
        if (maxIdentifierLength <= 0) {
            throw new ArgumentException($"The action name must be shorter than {TextSizePresets.M256 - 1} characters.", nameof(actionName));
        }
        var normalized = identifier.Trim().ToUpperInvariant();
        if (normalized.Length > maxIdentifierLength) {
            // Do not split a surrogate pair, so the value stays valid UTF-16.
            var length = char.IsHighSurrogate(normalized[maxIdentifierLength - 1]) ? maxIdentifierLength - 1 : maxIdentifierLength;
            normalized = normalized[..length];
        }
        return prefix + normalized;
    }
}

/// <summary>Provides action-scoped attempt limiting operations per user.</summary>
public interface IActionRateLimiter
{
    /// <summary>Attempts to record an action and returns whether the action is allowed by the configured limit.</summary>
    /// <returns>True if the action is allowed; otherwise, false.</returns>
    /// <remarks>
    /// When the user is not known, pass a null <paramref name="userId"/> and build <paramref name="actionName"/> with
    /// <see cref="ActionRateLimiterActionNames.ForIdentifier(string, string)"/>, so the action is counted per identifier (email, user name or phone number).
    /// </remarks>
    /// <param name="userId">The id of the user, or null when the user is not known.</param>
    /// <param name="actionName">The action name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    Task<bool> CheckAndAdvanceAsync(string? userId, string actionName, CancellationToken cancellationToken = default);
    /// <summary>Resets the action counter for the given user.</summary>
    /// <returns>True if the action counter was successfully reset; otherwise, false.</returns>
    Task<bool> ResetActionCounterAsync(string userId, CancellationToken cancellationToken = default);
}

internal class NoOpActionRateLimiter : IActionRateLimiter
{
    /// <inheritdoc/>
    public Task<bool> CheckAndAdvanceAsync(string? userId, string actionName, CancellationToken cancellationToken = default) => Task.FromResult(true);
    /// <inheritdoc/>
    public Task<bool> ResetActionCounterAsync(string userId, CancellationToken cancellationToken = default) => Task.FromResult(true);
}

internal class ActionRateLimiter : IActionRateLimiter
{
    private readonly ExtendedIdentityDbContext<User, Role> _dbContext;
    private readonly ActionRateLimiterOptions _options;

    public ActionRateLimiter(
        ExtendedIdentityDbContext<User, Role> dbContext,
        IOptions<ActionRateLimiterOptions> options
    ) {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
    }

    /// <inheritdoc/>
    public async Task<bool> CheckAndAdvanceAsync(string? userId, string actionName, CancellationToken cancellationToken = default) {
        if (userId is not null) {
            ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        }
        ArgumentException.ThrowIfNullOrWhiteSpace(actionName);

        var maxAttempts = _options.MaxAttempts > 0 ? _options.MaxAttempts : ActionRateLimiterOptions.DefaultMaxAttempts;
        var window = _options.Window > TimeSpan.Zero ? _options.Window : ActionRateLimiterOptions.DefaultWindow;
        var now = DateTimeOffset.UtcNow;

        for (var i = 0; i < 2; i++) {
            var attempt = await _dbContext.UserRateCounters
                                          .SingleOrDefaultAsync(x => x.UserId == userId && x.ActionName == actionName, cancellationToken);
            if (attempt is null) {
                attempt = UserRateCounter.Create(userId, actionName, now, window);
                _dbContext.UserRateCounters.Add(attempt);
            }
            if (attempt.IsResetDue(now)) {
                attempt.Reset(now, window);
            }
            attempt.Increment(now);
            if (attempt.IsMaxedOut(maxAttempts)) {
                return false;
            }

            try {
                await _dbContext.SaveChangesAsync(cancellationToken);
                return true;
            } catch (DbUpdateConcurrencyException) when (i == 0) {
                _dbContext.ChangeTracker.Clear();
            } catch (DbUpdateException) when (i == 0) {
                _dbContext.ChangeTracker.Clear();
            }
        }
        //something went wrong with the concurrency, we will not allow the action to be performed
        return false;
    }
    public async Task<bool> ResetActionCounterAsync(string userId, CancellationToken cancellationToken = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        try {
            await _dbContext.UserRateCounters.Where(x => x.UserId == userId).ExecuteDeleteAsync(cancellationToken);
            return true;
        } catch (DbUpdateException) {
            return false;
        }
    }
}