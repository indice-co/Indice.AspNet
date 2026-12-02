using Indice.Features.Identity.Core.Data;
using Indice.Features.Identity.Core.Data.Models;
using Indice.Features.Identity.Core.Guards;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Indice.Features.Identity.Tests;

public class UserActionGuardTests
{
    [Fact]
    public async Task TryRecordAttemptAsync_Configured_Max_Attempt_1_Limit() {
        var services = CreateServiceCollection(new Dictionary<string, string?> {
            [$"{ActionRateLimiterOptions.Name}:{nameof(ActionRateLimiterOptions.MaxAttempts)}"] = "1",
            [$"{ActionRateLimiterOptions.Name}:{nameof(ActionRateLimiterOptions.Window)}"] = "1.00:00:00",
            [$"{ActionRateLimiterOptions.Name}:{nameof(ActionRateLimiterOptions.Enabled)}"] = "true"
        });

        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ExtendedIdentityDbContext<User, Role>>();
        var guard = scope.ServiceProvider.GetRequiredService<IActionRateLimiter>();

        var user = new User("alice@example.com") {
            Email = "alice@example.com",
            CreateDate = DateTimeOffset.UtcNow,
            SecurityStamp = Guid.NewGuid().ToString()
        };
        db.Users.Add(user);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var keyA = "Sms:ChangePhoneNumber";

        Assert.True(await guard.CheckAndAdvanceAsync(user.Id, keyA, TestContext.Current.CancellationToken));
        Assert.False(await guard.CheckAndAdvanceAsync(user.Id, keyA, TestContext.Current.CancellationToken));
    }
    [Fact]
    public async Task TryRecordAttemptAsync_Is_Purpose_Scoped_And_Blocks_By_Configured_Limit() {
        var services = CreateServiceCollection(new Dictionary<string, string?> {
            [$"{ActionRateLimiterOptions.Name}:{nameof(ActionRateLimiterOptions.MaxAttempts)}"] = "3",
            [$"{ActionRateLimiterOptions.Name}:{nameof(ActionRateLimiterOptions.Window)}"] = "1.00:00:00",
            [$"{ActionRateLimiterOptions.Name}:{nameof(ActionRateLimiterOptions.Enabled)}"] = "true"
        });

        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ExtendedIdentityDbContext<User, Role>>();
        var guard = scope.ServiceProvider.GetRequiredService<IActionRateLimiter>();

        var user = new User("alice@example.com") {
            Email = "alice@example.com",
            CreateDate = DateTimeOffset.UtcNow,
            SecurityStamp = Guid.NewGuid().ToString()
        };
        db.Users.Add(user);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var keyA = "Sms:ChangePhoneNumber";
        var keyB = "Sms:StrongCustomerAuthentication";

        Assert.True(await guard.CheckAndAdvanceAsync(user.Id, keyA, TestContext.Current.CancellationToken));
        Assert.True(await guard.CheckAndAdvanceAsync(user.Id, keyA, TestContext.Current.CancellationToken));
        Assert.True(await guard.CheckAndAdvanceAsync(user.Id, keyA, TestContext.Current.CancellationToken));
        Assert.True(await guard.CheckAndAdvanceAsync(user.Id, keyB, TestContext.Current.CancellationToken));
        Assert.False(await guard.CheckAndAdvanceAsync(user.Id, keyA, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RecordAttemptAsync_Not_Enabled() {
        var services = CreateServiceCollection(new Dictionary<string, string?> {
            [$"{ActionRateLimiterOptions.Name}:{nameof(ActionRateLimiterOptions.MaxAttempts)}"] = "3",
            [$"{ActionRateLimiterOptions.Name}:{nameof(ActionRateLimiterOptions.Window)}"] = "1.00:00:00",
            [$"{ActionRateLimiterOptions.Name}:{nameof(ActionRateLimiterOptions.Enabled)}"] = "false"
        });

        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ExtendedIdentityDbContext<User, Role>>();
        var guard = scope.ServiceProvider.GetRequiredService<IActionRateLimiter>();

        var user = new User("alice@example.com") {
            Email = "alice@example.com",
            CreateDate = DateTimeOffset.UtcNow,
            SecurityStamp = Guid.NewGuid().ToString()
        };
        db.Users.Add(user);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var keyA = "Sms:ChangePhoneNumber";

        Assert.True(await guard.CheckAndAdvanceAsync(user.Id, keyA, TestContext.Current.CancellationToken));
        Assert.True(await guard.CheckAndAdvanceAsync(user.Id, keyA, TestContext.Current.CancellationToken));
        Assert.True(await guard.CheckAndAdvanceAsync(user.Id, keyA, TestContext.Current.CancellationToken));
        Assert.True(await guard.CheckAndAdvanceAsync(user.Id, keyA, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RecordAttemptAsync_Resets_Count_When_ResetDate_Has_Expired() {
        var services = CreateServiceCollection(new Dictionary<string, string?> {
            [$"{ActionRateLimiterOptions.Name}:{nameof(ActionRateLimiterOptions.MaxAttempts)}"] = "5",
            [$"{ActionRateLimiterOptions.Name}:{nameof(ActionRateLimiterOptions.Window)}"] = "1.00:00:00",
            [$"{ActionRateLimiterOptions.Name}:{nameof(ActionRateLimiterOptions.Enabled)}"] = "true"
        });

        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ExtendedIdentityDbContext<User, Role>>();
        var guard = scope.ServiceProvider.GetRequiredService<IActionRateLimiter>();

        var user = new User("bob@example.com") {
            Email = "bob@example.com",
            CreateDate = DateTimeOffset.UtcNow,
            SecurityStamp = Guid.NewGuid().ToString()
        };
        db.Users.Add(user);
        db.UserRateCounters.Add(new UserRateCounter {
            UserId = user.Id,
            ActionName = "Sms:ChangePhoneNumber",
            Count = 4,
            ResetDate = DateTimeOffset.UtcNow.AddMinutes(-1),
            LastUpdate = DateTimeOffset.UtcNow.AddHours(-1)
        });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var allowed = await guard.CheckAndAdvanceAsync(user.Id, "Sms:ChangePhoneNumber", TestContext.Current.CancellationToken);
        Assert.True(allowed);
        var row = await db.UserRateCounters.SingleAsync(x => x.UserId == user.Id && x.ActionName == "Sms:ChangePhoneNumber", TestContext.Current.CancellationToken);
        Assert.Equal(1, row.Count);
        Assert.True(row.ResetDate > DateTimeOffset.UtcNow);
    }

    [Fact]
    public async Task RecordAttemptAsync_Allows_Again_After_Window_Expires() {
        var services = CreateServiceCollection(new Dictionary<string, string?> {
            [$"{ActionRateLimiterOptions.Name}:{nameof(ActionRateLimiterOptions.MaxAttempts)}"] = "2",
            [$"{ActionRateLimiterOptions.Name}:{nameof(ActionRateLimiterOptions.Window)}"] = "00:00:02",
            [$"{ActionRateLimiterOptions.Name}:{nameof(ActionRateLimiterOptions.Enabled)}"] = "true"
        });

        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ExtendedIdentityDbContext<User, Role>>();
        var guard = scope.ServiceProvider.GetRequiredService<IActionRateLimiter>();

        var user = new User("charlie@example.com") {
            Email = "charlie@example.com",
            CreateDate = DateTimeOffset.UtcNow,
            SecurityStamp = Guid.NewGuid().ToString()
        };
        db.Users.Add(user);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var actionName = "Sms:ChangePhoneNumber";

        Assert.True(await guard.CheckAndAdvanceAsync(user.Id, actionName, TestContext.Current.CancellationToken));
        Assert.True(await guard.CheckAndAdvanceAsync(user.Id, actionName, TestContext.Current.CancellationToken));
        Assert.False(await guard.CheckAndAdvanceAsync(user.Id, actionName, TestContext.Current.CancellationToken));

        await Task.Delay(TimeSpan.FromMilliseconds(2100), TestContext.Current.CancellationToken);

        Assert.True(await guard.CheckAndAdvanceAsync(user.Id, actionName, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task CheckAndAdvanceAsync_Without_User_Counts_Per_Identifier() {
        var services = CreateServiceCollection(new Dictionary<string, string?> {
            [$"{ActionRateLimiterOptions.Name}:{nameof(ActionRateLimiterOptions.MaxAttempts)}"] = "2",
            [$"{ActionRateLimiterOptions.Name}:{nameof(ActionRateLimiterOptions.Window)}"] = "1.00:00:00",
            [$"{ActionRateLimiterOptions.Name}:{nameof(ActionRateLimiterOptions.Enabled)}"] = "true"
        });

        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ExtendedIdentityDbContext<User, Role>>();
        var guard = scope.ServiceProvider.GetRequiredService<IActionRateLimiter>();

        var dave = ActionRateLimiterActionNames.ForIdentifier(ActionRateLimiterActionNames.ForgotPassword, "Dave@Example.com ");
        var daveOtherCase = ActionRateLimiterActionNames.ForIdentifier(ActionRateLimiterActionNames.ForgotPassword, "dave@example.com");
        var erin = ActionRateLimiterActionNames.ForIdentifier(ActionRateLimiterActionNames.ForgotPassword, "erin@example.com");

        Assert.True(await guard.CheckAndAdvanceAsync(null, dave, TestContext.Current.CancellationToken));
        Assert.True(await guard.CheckAndAdvanceAsync(null, daveOtherCase, TestContext.Current.CancellationToken));
        Assert.False(await guard.CheckAndAdvanceAsync(null, dave, TestContext.Current.CancellationToken));
        Assert.True(await guard.CheckAndAdvanceAsync(null, erin, TestContext.Current.CancellationToken));

        var row = await db.UserRateCounters.AsNoTracking().SingleAsync(x => x.UserId == null && x.ActionName == dave, TestContext.Current.CancellationToken);
        Assert.NotEqual(Guid.Empty, row.Id);
        Assert.Equal(2, await db.UserRateCounters.CountAsync(x => x.UserId == null, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void ForIdentifier_Fits_Column_And_Does_Not_Contain_Identifier() {
        var identifier = new string('a', 500) + "@example.com";

        var actionName = ActionRateLimiterActionNames.ForIdentifier(ActionRateLimiterActionNames.Login, identifier);

        Assert.StartsWith($"{ActionRateLimiterActionNames.Login}:", actionName);
        Assert.DoesNotContain("example.com", actionName);
        Assert.True(actionName.Length <= 256);
    }

    private static ServiceCollection CreateServiceCollection(Dictionary<string, string?> settings) {
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settings)
            .Build();

        services.AddSingleton<IConfiguration>(configuration);
        services.AddDbContext<ExtendedIdentityDbContext<User, Role>>(options => options.UseInMemoryDatabase(Guid.NewGuid().ToString()));
        services.AddActionRateLimiter(configuration);
        return services;
    }
}