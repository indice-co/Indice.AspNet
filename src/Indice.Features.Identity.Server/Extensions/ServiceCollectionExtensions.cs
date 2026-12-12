using System.IdentityModel.Tokens.Jwt;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.Json.Serialization;
using FluentValidation;
using Duende.IdentityModel;
#if NET9_0_OR_GREATER
using Duende.IdentityServer.ResponseHandling;
using Duende.IdentityServer.Stores;
using Indice.Features.Identity.Core.Events;
#else
using IdentityServer4.EntityFramework.Services;
using IdentityServer4.ResponseHandling;
using IdentityServer4.Services;
using IndiceStores = Indice.IdentityServer.EntityFramework.Storage.Stores;
using Indice.Features.Identity.Core.TokenCreation;
#endif
using Indice.Configuration;
using Indice.Events;
using Indice.Features.Identity.Core;
using Indice.Features.Identity.Core.Data;
using Indice.Features.Identity.Core.Data.Models;
using Indice.Features.Identity.Core.ResponseHandling;
using Indice.Features.Identity.Server;
using Indice.Features.Identity.Server.ActivityLog;
using Indice.Features.Identity.Server.Options;
using Indice.Features.Identity.Server.Totp.Models;
using Indice.Features.Identity.Server.Totp.Validators;
using Indice.Security;
using Indice.Serialization;
using Indice.Services;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.FeatureManagement;
using Microsoft.IdentityModel.Logging;
using Indice.Features.Identity.Core.IdentityValidation;
using Indice.AspNetCore.Configuration;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>Extensions on the <see cref="IServiceCollection"/> that help setup Indice Identity system.</summary>
public static class IdentityServerEndpointServiceCollectionExtensions
{
    /// <summary>Adds an extended version of IdentityServer.</summary>
    /// <param name="services">Specifies the contract for a collection of service descriptors.</param>
    /// <param name="configuration">Represents a set of key/value application configuration properties.</param>
    /// <param name="environment">Provides information about the web hosting environment an application is running in.</param>
    /// <param name="setupAction">The setup action.</param>
    /// <returns>The <see cref="IExtendedIdentityServerBuilder"/>.</returns>
    public static IExtendedIdentityServerBuilder AddExtendedIdentityServer(
        this IServiceCollection services,
        IConfiguration configuration,
        IWebHostEnvironment environment,
        Action<ExtendedIdentityServerOptions>? setupAction = null
    ) {
        var options = new ExtendedIdentityServerOptions();
        setupAction?.Invoke(options);
        services.AddSingleton(options);
        services.TryAddEnumerable(ServiceDescriptor.Transient<Indice.Features.ActivityLogs.IActivityLogEntryEnricher, IdentityClientActivityLogEnricher>());
        services.TryAddTransient(serviceProvider => {
            var o = serviceProvider.GetRequiredService<ExtendedIdentityServerOptions>();
            return new ExtendedIdentityDbContextSeedOptions<User, Role> {
                InitialUsers = o.InitialUsers,
                CustomRoles = o.CustomRoles
            };
        });
        services.AddTransient(serviceProvider => new ExtendedConfigurationDbContextSeedOptions {
            CustomClaims = serviceProvider.GetRequiredService<ExtendedIdentityServerOptions>().CustomClaims
        });
        services.AddTotpServiceFactory(configuration);
        services.AddActionRateLimiter(configuration);
        var identityBuilder = services.AddIdentityDefaults(configuration);
        var identityServerBuilder = services.AddIdentityServerDefaults(configuration, environment, options.ConfigureConfigurationDbContext, options.ConfigurePersistedGrantDbContext,
                                                                       options.EnableServerSideSessions, options.EnforceSingleActiveSession);
        services.AddAuthenticationDefaults(configuration);
        options.ConfigureIdentityDbContext ??= dbBuilder => dbBuilder.UseSqlServer(configuration.GetConnectionString("IdentityDb"));
        services.AddDbContext<ExtendedIdentityDbContext<User, Role>>(options.ConfigureIdentityDbContext);
        return new ExtendedIdentityServerBuilder(identityServerBuilder, identityBuilder, configuration, environment);
    }

    private static IdentityBuilder AddIdentityDefaults(
        this IServiceCollection services,
        IConfiguration configuration
    ) {
        JwtSecurityTokenHandler.DefaultMapInboundClaims = false;
        services.Configure<IdentityOptions>(configuration.GetSection(nameof(IdentityOptions)));
        services.AddExternalProviderClaimsTransformation();
        services.Configure<CookieTempDataProviderOptions>(options => {
            options.Cookie.Expiration = TimeSpan.FromMinutes(30);
            options.Cookie.Name = ExtendedIdentityConstants.TempDataCookieName;
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        });
        services.TryAddScoped<IdentityMessageDescriber>();
        services.TryAddScoped<CallingCodesProvider>();
        services.TryAddScoped<IUserRequirementProvider<User>, DefaultUserRequirementProvider<User>>();
        services.AddScoped<IIdentityValidationActivity, RequiresTermsAcceptanceActivity>();
        services.AddScoped<IIdentityValidationActivity, RequiresMfaOnboardingActivity>();
        services.AddScoped<IIdentityValidationActivity, RequiresEmailVerificationActivity>();
        services.AddScoped<IIdentityValidationActivity, RequiresPhoneNumberVerificationActivity>();
        services.AddScoped<IIdentityValidationActivity, RequiresPasswordChangeActivity>();
        return services.AddIdentity<User, Role>()
                       .AddEntityFrameworkStores<ExtendedIdentityDbContext<User, Role>>()
                       .AddExtendedUserManager()
                       .AddExtendedSignInManager<User>()
                       .AddDefaultPasswordValidators()
                       .AddEmailDomainBlacklistValidator(configuration)
                       .AddPhoneNumberBlacklistValidator(configuration)
                       .AddClaimsPrincipalFactory<ExtendedUserClaimsPrincipalFactory<User, Role>>()
                       .AddDefaultTokenProviders()
                       .AddExtendedPhoneNumberTokenProvider(configuration)
                       .AddExtendedEmailTokenProvider(configuration)
                       .AddExtendedErrorDescriber()
                       .AddIdentityMessageDescriber();
    }

    private static IIdentityServerBuilder AddIdentityServerDefaults(
        this IServiceCollection services,
        IConfiguration configuration,
        IWebHostEnvironment webHostEnvironment,
        Action<DbContextOptionsBuilder>? configureConfigurationDbContext,
        Action<DbContextOptionsBuilder>? configurePersistedGrantDbContext,
        bool enableServerSideSessions,
        bool enforceSingleActiveSession
    ) {
        services.AddTransient<ITokenResponseGenerator, ExtendedTokenResponseGenerator>();
#if !NET9_0_OR_GREATER
        services.AddTransient<ITokenCreationService, ExtendedTokenCreationService>();
#endif

        var identityServerBuilder = services.AddIdentityServer(options => {
            options.IssuerUri = configuration.GetHost();
            options.Events.RaiseErrorEvents = true;
            options.Events.RaiseInformationEvents = true;
            options.Events.RaiseFailureEvents = true;
            options.Events.RaiseSuccessEvents = true;
            options.UserInteraction.LoginUrl = "/login";
            options.UserInteraction.LogoutUrl = "/logout";
            options.UserInteraction.ErrorUrl = "/error";
            options.UserInteraction.ErrorIdParameter = "errorId";
            options.EmitScopesAsSpaceDelimitedStringInJwt = true;
#if NET9_0_OR_GREATER
            options.KeyManagement.Enabled = false;
            options.Endpoints.EnablePushedAuthorizationEndpoint = false;
            var licenseKey = configuration.GetIdentityOption<string?>(ExtendedIdentityServerOptions.Name, "DuendeLicenseKey");
            if (!string.IsNullOrEmpty(licenseKey))
                options.LicenseKey = licenseKey;
#endif

        })
        .AddConfigurationStore<ExtendedConfigurationDbContext>(options => {
            options.SetupTables();
            options.ConfigureDbContext = configureConfigurationDbContext ??= dbBuilder => dbBuilder.UseSqlServer(configuration.GetConnectionString("ConfigurationDb"));
        })
        .AddOperationalStore(options => {
            options.SetupTables();
            options.EnableTokenCleanup = true;
            options.TokenCleanupInterval = (int)TimeSpan.FromHours(1).TotalSeconds;
            options.TokenCleanupBatchSize = 1000;
            options.ConfigureDbContext = configurePersistedGrantDbContext ??= dbBuilder => dbBuilder.UseSqlServer(configuration.GetConnectionString("OperationalDb"));
        })
        .AddJwtBearerClientAuthentication()
        .AddAspNetIdentity<User>()
        .AddAppAuthRedirectUriValidator()
        .AddOtpAuthenticateGrantValidator()
        .AddDelegationGrantValidator()
        .AddDeviceAuthentication(options => options.AddUserDeviceStoreEntityFrameworkCore())
        .AddExtendedResourceOwnerPasswordValidator()
#if NET9_0_OR_GREATER
        .AddConfigurationStoreCache()
#else
        .AddDotnet7CompatibleStores()
        // Add store decorators for caching after calling AddDotnet7CompatibleStores.
        .AddInMemoryCaching()
        .AddClientStoreCache<IndiceStores.ClientStore>()
        .AddResourceStoreCache<IndiceStores.ResourceStore>()
        .AddCorsPolicyCache<CorsPolicyService>()
#endif
        .AddClientStoreCacheInvalidation()
        ;
        if (webHostEnvironment.IsDevelopment()) {
            IdentityModelEventSource.ShowPII = true;
            identityServerBuilder.AddDeveloperSigningCredential();
        } else {
            identityServerBuilder.AddSigningCredential(LoadSigningCertificate(configuration, webHostEnvironment));
        }

#if NET9_0_OR_GREATER
        if (enableServerSideSessions) {
            identityServerBuilder.AddServerSideSessions();
            if (enforceSingleActiveSession) {
                services.AddPlatformEventHandler<UserLoginEvent, SingleSessionLoginEventHandler>();
            }
        }
#endif
        return identityServerBuilder;
    }

    // The returned certificate is owned by the IdentityServer signing credential store for the lifetime of the application.
    private static X509Certificate2 LoadSigningCertificate(IConfiguration configuration, IWebHostEnvironment webHostEnvironment) {
        var signingPfxFile = configuration["IdentityServer:SigningPfxFile"] ?? string.Empty;
        var path = Path.IsPathRooted(signingPfxFile)
            ? signingPfxFile
            : Path.Combine(webHostEnvironment.ContentRootPath, signingPfxFile);
#if NET9_0_OR_GREATER
        return X509CertificateLoader.LoadPkcs12FromFile(path, configuration["IdentityServer:SigningPfxPass"], X509KeyStorageFlags.MachineKeySet);
#else
        return new X509Certificate2(path, configuration["IdentityServer:SigningPfxPass"], X509KeyStorageFlags.MachineKeySet);
#endif
    }

    private static AuthenticationBuilder AddAuthenticationDefaults(this IServiceCollection services, IConfiguration configuration) {
        var authBuilder = services.AddAuthentication();
        static Action<CookieAuthenticationOptions> AuthCookie(string cookieName) => options => {
            options.LoginPath = new PathString("/login");
            options.LogoutPath = new PathString("/logout");
            options.AccessDeniedPath = new PathString("/403");
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.None;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.Name = cookieName;
        };
        services.ConfigureApplicationCookie(AuthCookie(ExtendedIdentityConstants.ApplicationCookieName));
        services.ConfigureExtendedValidationCookie(AuthCookie(ExtendedIdentityConstants.ExtendedValidationCookieName));
        services.ConfigureExternalCookie(AuthCookie(ExtendedIdentityConstants.ExternalCookieName));

        services.Configure<CookieAuthenticationOptions>(IdentityConstants.TwoFactorUserIdScheme, options => {
            options.Cookie.Name = ExtendedIdentityConstants.TwoFactorCookieName;
            options.ExpireTimeSpan = TimeSpan.FromMinutes(15);
            options.LoginPath = new PathString("/login");
            options.LogoutPath = new PathString("/logout");
            options.AccessDeniedPath = new PathString("/403");
        });
        services.Configure<CookieAuthenticationOptions>(IdentityConstants.TwoFactorRememberMeScheme, options => {
            options.Cookie.Name = ExtendedIdentityConstants.TwoFactorRememberMeCookieName;
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.ExpireTimeSpan = TimeSpan.FromDays(configuration.GetIdentityOption<int?>($"{nameof(IdentityOptions.SignIn)}:Mfa", "RememberDurationInDays") ?? ExtendedSignInManager<User>.DEFAULT_MFA_REMEMBER_DURATION_IN_DAYS);
        });
        services.AddAntiforgery(options => options.Cookie.Name = ExtendedIdentityConstants.AntiforgeryCookieName);
        return authBuilder;
    }

    /// <summary>Adds Identity server management endpoints dependencies. </summary>
    /// <param name="builder">Builder for configuring the Indice Identity Server.</param>
    /// <param name="configureAction"></param>
    public static IExtendedIdentityServerBuilder AddExtendedEndpoints(this IExtendedIdentityServerBuilder builder, Action<ExtendedEndpointOptions>? configureAction = null) {
        builder.Services.Configure<AntiforgeryOptions>(options => {
            options.HeaderName = CustomHeaderNames.AntiforgeryHeaderName;
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        }); // Configure anti-forgery token options.
        builder.Services.Configure<ExtendedEndpointOptions>(options => builder.Configuration.GetSection(ExtendedEndpointOptions.Name).Bind(options));
        builder.Services.PostConfigure<ExtendedEndpointOptions>(options => configureAction?.Invoke(options));
        builder.Services.ConfigureHttpJsonOptions(options => {
            options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
            options.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
            options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
            options.SerializerOptions.Converters.Add(new JsonStringDecimalConverter());
            options.SerializerOptions.Converters.Add(new JsonStringDoubleConverter());
            options.SerializerOptions.Converters.Add(new JsonStringInt32Converter());
            options.SerializerOptions.Converters.Add(new JsonStringBooleanConverter());
            options.SerializerOptions.Converters.Add(new JsonAnyStringConverter());
            options.SerializerOptions.Converters.Add(new TypeConverterJsonAdapterFactory());
        });
        // The following is unfortunately required in order to have consistent swagger generator.
        builder.Services.Configure<JsonOptions>(options => {
            options.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
            options.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
            options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
        });
        builder.Services.AddProblemDetails(options => {
            options.CustomizeProblemDetails = ctx => {
                if (ctx.HttpContext.Response.StatusCode == 429) {
                    ctx.ProblemDetails.Title = "Too many requests.";
                    ctx.ProblemDetails.Detail = "Please try again later.";
                    if (ctx.HttpContext.Items.TryGetValue("retry-after", out var retryAfter)) {
                        ctx.ProblemDetails.Detail = $"Please try again after {retryAfter} second(s).";
                    }
                }
            };
        });
        builder.Services.AddOutputCache();
        builder.Services.AddDistributedMemoryCache();
        // Client side translations of the IAM UI served as a JSON graph from the embedded resx files.
        var endpointOptions = new ExtendedEndpointOptions();
        builder.Configuration.GetSection(ExtendedEndpointOptions.Name).Bind(endpointOptions);
        configureAction?.Invoke(endpointOptions);
        if (endpointOptions.MapTranslations) {
            var apiPrefix = endpointOptions.ApiPrefix.Value?.TrimEnd('/') ?? string.Empty;
            builder.Services.AddTranslationGraph(options => {
                options.DefaultTranslationsBaseName = IdentityEndpoints.TranslationsBaseName;
                options.DefaultTranslationsLocation = typeof(ExtendedEndpointOptions).Assembly.GetName().Name!;
                options.DefaultEndpointRoutePattern = apiPrefix + "/iam-i18n.{lang:culture}.json";
                options.AvailableLanguagesRoutePattern = apiPrefix + "/languages";
                if (!endpointOptions.DisableCache) {
                    options.ConfigureCachePolicy = policy => policy.Expire(TimeSpan.FromHours(24)).SetAuthorized().SetAutoTag();
                }
            });
        }
        builder.Services.AddIdentityRateLimiter(builder.Configuration);
        builder.Services.AddFeatureManagement(builder.Configuration.GetSection("IdentityServer:Features"));
        builder.Services.AddPushNotificationServiceNoop();
        // Invoke action provided by developer to override default options.
        builder.Services.AddDefaultPlatformEventService();
        builder.Services.AddClientThemingService();
        // Add authorization policies that are used by the IdentityServer API.
        builder.Services.AddAuthorization(authOptions => {
            authOptions.AddPolicy(IdentityEndpoints.Scope, policy => {
                policy.AddAuthenticationSchemes(IdentityEndpoints.AuthenticationScheme)
                      .RequireAuthenticatedUser()
                      .RequireAssertion(x => x.User.HasScope(IdentityEndpoints.Scope) || x.User.IsAdmin() || x.User.IsSystemClient());
            });
            authOptions.AddPolicy(IdentityEndpoints.Policies.BeUsersReader, policy => {
                policy.AddAuthenticationSchemes(IdentityEndpoints.AuthenticationScheme)
                      .RequireAuthenticatedUser()
                      .RequireAssertion(x => (x.User.HasScope(IdentityEndpoints.SubScopes.Users) && x.User.CanReadUsers()) || (x.User.HasScope(IdentityEndpoints.SubScopes.UsersRead) && x.User.IsMachine()));
            });
            authOptions.AddPolicy(IdentityEndpoints.Policies.BeUsersWriter, policy => {
                policy.AddAuthenticationSchemes(IdentityEndpoints.AuthenticationScheme)
                      .RequireAuthenticatedUser()
                      .RequireAssertion(x => x.User.HasScope(IdentityEndpoints.SubScopes.Users) && x.User.CanWriteUsers());
            });
            authOptions.AddPolicy(IdentityEndpoints.Policies.BeUsersReader, policy => {
                policy.AddAuthenticationSchemes(IdentityEndpoints.AuthenticationScheme)
                      .RequireAuthenticatedUser()
                      .RequireAssertion(x => x.User.HasScope(IdentityEndpoints.SubScopes.Users) && x.User.CanReadUsers());
            });
            authOptions.AddPolicy(IdentityEndpoints.Policies.BeUsersWriter, policy => {
                policy.AddAuthenticationSchemes(IdentityEndpoints.AuthenticationScheme)
                      .RequireAuthenticatedUser()
                      .RequireAssertion(x => x.User.HasScope(IdentityEndpoints.SubScopes.Users) && x.User.CanWriteUsers());
            });
            authOptions.AddPolicy(IdentityEndpoints.Policies.BeClientsReader, policy => {
                policy.AddAuthenticationSchemes(IdentityEndpoints.AuthenticationScheme)
                      .RequireAuthenticatedUser()
                      .RequireAssertion(x => x.User.HasScope(IdentityEndpoints.SubScopes.Clients) && x.User.CanReadClients());
            });
            authOptions.AddPolicy(IdentityEndpoints.Policies.BeClientsWriter, policy => {
                policy.AddAuthenticationSchemes(IdentityEndpoints.AuthenticationScheme)
                      .RequireAuthenticatedUser()
                      .RequireAssertion(x => x.User.HasScope(IdentityEndpoints.SubScopes.Clients) && x.User.CanWriteClients());
            });
            authOptions.AddPolicy(IdentityEndpoints.Policies.BeUsersOrClientsReader, policy => {
                policy.AddAuthenticationSchemes(IdentityEndpoints.AuthenticationScheme)
                      .RequireAuthenticatedUser()
                      .RequireAssertion(x => x.User.HasScope(IdentityEndpoints.SubScopes.Users) && (x.User.CanReadUsers() || x.User.CanReadClients()));
            });
            authOptions.AddPolicy(IdentityEndpoints.Policies.BeAdmin, policy => {
                policy.AddAuthenticationSchemes(IdentityEndpoints.AuthenticationScheme)
                      .RequireAuthenticatedUser()
                      .RequireAssertion(x => x.User.HasScope(IdentityEndpoints.Scope) && (x.User.HasRoleClaim(BasicRoleNames.Administrator) || x.User.HasRoleClaim(BasicRoleNames.AdminUIAdministrator) || x.User.IsAdmin() || x.User.IsSystemClient()));
            });
            authOptions.AddPolicy(IdentityEndpoints.Policies.BeLogsReader, policy => {
                policy.AddAuthenticationSchemes(IdentityEndpoints.AuthenticationScheme)
                      .RequireAuthenticatedUser()
                      .RequireAssertion(x => (x.User.HasScope(IdentityEndpoints.SubScopes.Logs) && x.User.CanReadUsers()) || (x.User.HasScope(IdentityEndpoints.SubScopes.Logs) && x.User.IsMachine()));
            });
            authOptions.AddPolicy(IdentityEndpoints.Policies.BeLogsWriter, policy => {
                policy.AddAuthenticationSchemes(IdentityEndpoints.AuthenticationScheme)
                      .RequireAuthenticatedUser()
                      .RequireAssertion(x => x.User.HasScope(IdentityEndpoints.SubScopes.Logs) && x.User.CanWriteUsers());
            });
            authOptions.AddPolicy(IdentityEndpoints.Policies.BeDeviceAuthenticated, policy => {
                policy.AddAuthenticationSchemes(IdentityEndpoints.AuthenticationScheme)
                      .RequireAuthenticatedUser()
                      .RequireAssertion(context => context.User.HasScope(IdentityEndpoints.Scope) && (context.User.HasClaim(JwtClaimTypes.AuthenticationMethod, CustomGrantTypes.DeviceAuthentication) || context.User.IsAdmin()));
            });
            authOptions.AddPolicy(IdentityEndpoints.Policies.BeUserDeviceSecretReader, policy => {
                policy.AddAuthenticationSchemes(IdentityEndpoints.AuthenticationScheme)
                      .RequireAuthenticatedUser()
                      .RequireAssertion(x => x.User.HasScope(IdentityEndpoints.SubScopes.UserDeviceSecret) || (x.User.HasScope(IdentityEndpoints.SubScopes.Users) && x.User.CanReadUsers()));
            });
        });
        // Register the authentication handler, using a custom scheme name, for local APIs.
        builder.Services
               .AddAuthentication()
               .AddLocalApi(IdentityEndpoints.AuthenticationScheme, options => {
                   options.ExpectedScope = IdentityEndpoints.Scope;
               });
        //Add output cache
        builder.Services.AddOutputCache();
        return builder;
    }

    /// <summary>Adds all required services for <b>Devices</b> feature.</summary>
    /// <param name="builder">Builder for configuring the Indice Identity Server.</param>
    /// <param name="configureAction">Configuration used for <b>Devices</b> feature.</param>
    public static IExtendedIdentityServerBuilder AddDeviceEndpoints(this IExtendedIdentityServerBuilder builder, Action<DeviceOptions>? configureAction = null) {
        var services = builder.Services;
        var options = new DeviceOptions {
            Services = services
        };
        configureAction?.Invoke(options);
        options.Services = null!;
        services.Configure<DeviceOptions>(deviceOptions => {
            deviceOptions.DefaultTotpDeliveryChannel = options.DefaultTotpDeliveryChannel;
        });
        services.AddPushNotificationServiceNoop();
        services.TryAddTransient<IPlatformEventService, DefaultPlatformEventService>();
        return builder;
    }

    /// <summary>Adds the required services for the <b>TOTP API</b> features.</summary>
    /// <param name="builder">Builder for configuring the Indice Identity Server.</param>
    public static IExtendedIdentityServerBuilder AddTotpEndpoints(this IExtendedIdentityServerBuilder builder) {
        builder.Services.AddTransient<IValidator<TotpRequest>, TotpRequestValidator>();
        return builder;
    }
#if NET9_0_OR_GREATER
    /// <summary>Adds the certificate using for IIS and Windows were the new registration failes.</summary>
    /// <param name="builder">Builder for configuring the Indice Identity Server.</param>
    /// <remarks>This is a polyfill for running under IIS on .NET 9 on windows where the new registration fails.</remarks>
    public static IExtendedIdentityServerBuilder AddCertificateIIS(this IExtendedIdentityServerBuilder builder) {
        builder.Services.Remove<ISigningCredentialStore>();
        builder.Services.Remove<IValidationKeysStore>();
        //suppression happens becauese this method is polyfill for running under IIS on .NET 9 on windows where the new registration fails.
#pragma warning disable SYSLIB0057 // Type or member is obsolete 
        var cert = new X509Certificate2(
            Path.Combine(builder.Environment.ContentRootPath, builder.Configuration["IdentityServer:SigningPfxFile"] ?? string.Empty),
            builder.Configuration["IdentityServer:SigningPfxPass"],
            X509KeyStorageFlags.MachineKeySet | X509KeyStorageFlags.PersistKeySet | X509KeyStorageFlags.Exportable);
#pragma warning restore SYSLIB0057 // Type or member is obsolete
        builder.AddSigningCredential(cert);
        return builder;
    }
#endif
    /// <summary>Adds all required services for <b>Database Settings</b> feature.</summary>
    /// <param name="builder">Builder for configuring the Indice Identity Server.</param>
    /// <param name="configureAction">Configuration used for <b>Database Settings</b> feature.</param>
    public static IExtendedIdentityServerBuilder AddDatabaseSettingEndpoints(this IExtendedIdentityServerBuilder builder, Action<SettingsApiOptions>? configureAction = null) {
        var settingsApiOptions = new SettingsApiOptions {
            Services = builder.Services
        };
        configureAction?.Invoke(settingsApiOptions);
        settingsApiOptions.Services = null;
        builder.Services.Configure<SettingsApiOptions>(options => {
            options.ApiPrefix = settingsApiOptions.ApiPrefix;
            options.ApiScope = settingsApiOptions.ApiScope;
        });
        return builder;
    }

    private static IServiceCollection AddIdentityRateLimiter(this IServiceCollection services, IConfiguration configuration) {
        services.AddRateLimiting(configuration, options => {
            options.AllRateLimiterPolicies = RateLimiterPolicies.All;
            options.CustomPolicyFactory = (policyName) => policyName switch {
                "secure-page" => new() { PermitLimit = 5, Window = TimeSpan.FromSeconds(1), HttpMethod = "POST" },
                "forgot-password" => new() { PermitLimit = 1, Window = TimeSpan.FromMinutes(1), HttpMethod = "POST" },
                "account/forgot-password" => new() { PermitLimit = 5, Window = TimeSpan.FromMinutes(1), HttpMethod = "POST" },
                "login" => new() { PermitLimit = 5, Window = TimeSpan.FromSeconds(1), HttpMethod = "POST" },
                "register" => new() { PermitLimit = 5, Window = TimeSpan.FromSeconds(1), HttpMethod = "POST" },
                "login/add-email" => new() { PermitLimit = 5, Window = TimeSpan.FromMinutes(1), HttpMethod = "POST" },
                "login/add-phone" => new() { PermitLimit = 5, Window = TimeSpan.FromMinutes(1), HttpMethod = "POST" },
                "login/verify-phone" => new() { PermitLimit = 3, Window = TimeSpan.FromMinutes(1), HttpMethod = "POST" },
                "login/mfa/onboarding/add-email" => new() { PermitLimit = 1, Window = TimeSpan.FromMinutes(1), HttpMethod = "POST" },
                "login/mfa/onboarding/add-phone" => new() { PermitLimit = 1, Window = TimeSpan.FromMinutes(1), HttpMethod = "POST" },
                "login/mfa/onboarding/setup-authenticator" => new() { PermitLimit = 5, Window = TimeSpan.FromMinutes(1), HttpMethod = "POST" },
                "manage/profile" => new() { PermitLimit = 2, Window = TimeSpan.FromSeconds(3), HttpMethod = "POST" },
                _ => new RateLimiterEndpointRule()
            };
        }, "IdentityServer:RateLimiter");
        return services;
    }
}

/// <summary>Extension methods on <see cref="DeviceOptions"/> type.</summary>
public static class DeviceOptionsExtensions
{
    /// <summary>Adds an Azure specific implementation of <see cref="IPushNotificationService"/> for sending push notifications.</summary>
    /// <param name="deviceOptions">Options used to configure <b>Devices</b> feature.</param>
    /// <param name="configure">Configure the available options for push notifications. Null to use defaults.</param>
    public static void UsePushNotificationsServiceAzure(this DeviceOptions deviceOptions, Action<IServiceProvider, PushNotificationAzureOptions>? configure = null) =>
        deviceOptions.Services.AddPushNotificationServiceAzure(configure);
}
