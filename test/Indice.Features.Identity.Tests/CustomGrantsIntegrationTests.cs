using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Duende.IdentityModel;
using Duende.IdentityModel.Client;

#if NET9_0_OR_GREATER
using Duende.IdentityServer;
using Duende.IdentityServer.Models;
using Duende.IdentityServer.ResponseHandling;
using Duende.IdentityServer.Services;
using Duende.IdentityServer.Stores;
using Duende.IdentityServer.Events;
#else
using IdentityServer4;
using IdentityServer4.Models;
using IdentityServer4.ResponseHandling;
using IdentityServer4.Services;
using Indice.Features.Identity.Core.TokenCreation;
using IdentityServer4.Events;
#endif
using Indice.Features.Identity.Core.Events;
using Indice.Features.Identity.Core;
using Indice.Features.Identity.Core.Data;
using Indice.Features.Identity.Core.Data.Models;
using Indice.Features.Identity.Core.Data.Stores;
using Indice.Features.Identity.Core.Grants;
using Indice.Features.Identity.Core.ImpossibleTravel;
using Indice.Features.Identity.Core.ResponseHandling;
using Indice.Features.Identity.Tests.Models;
using Indice.Security;
using Indice.Serialization;
using Indice.Services;
using Indice.Types;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using TokenResponse = Duende.IdentityModel.Client.TokenResponse;

namespace Indice.Features.Identity.Tests;

public class CustomGrantsIntegrationTests : IAsyncLifetime
{
    #region Keys
    // https://www.scottbrady91.com/OpenSSL/Creating-RSA-Keys-using-OpenSSL
    private const string PRIVATE_KEY =
        @"-----BEGIN RSA PRIVATE KEY-----
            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
            -----END RSA PRIVATE KEY-----
            ";
    private const string CERTIFICATE_PUBLIC_KEY =
        @"-----BEGIN CERTIFICATE-----
            MIIGKTCCBBGgAwIBAgIUZyswHWk9UYHXjUDuFIlTD0+BGpwwDQYJKoZIhvcNAQEL
            BQAwgaMxCzAJBgNVBAYTAkdSMQ8wDQYDVQQIDAZBdHRpY2ExDzANBgNVBAcMBkF0
            aGVuczEUMBIGA1UECgwLSW5kaWNlIEx0ZC4xJjAkBgNVBAsMHVNvZnR3YXJlIERl
            dmVsb3BtZW50IFNlcnZpY2VzMRIwEAYDVQQDDAlpbmRpY2UuZ3IxIDAeBgkqhkiG
            9w0BCQEWEWNvbXBhbnlAaW5kaWNlLmdyMB4XDTIxMDYyNTA5NDM0OVoXDTIyMDYy
            MDA5NDM0OVowgaMxCzAJBgNVBAYTAkdSMQ8wDQYDVQQIDAZBdHRpY2ExDzANBgNV
            BAcMBkF0aGVuczEUMBIGA1UECgwLSW5kaWNlIEx0ZC4xJjAkBgNVBAsMHVNvZnR3
            YXJlIERldmVsb3BtZW50IFNlcnZpY2VzMRIwEAYDVQQDDAlpbmRpY2UuZ3IxIDAe
            BgkqhkiG9w0BCQEWEWNvbXBhbnlAaW5kaWNlLmdyMIICIjANBgkqhkiG9w0BAQEF
            AAOCAg8AMIICCgKCAgEA49JI4i5PBbl02coZnWaojBa5ToQTZEXthKBMmuSXCpDh
            aNZEBnkbmF0J0xOTZ9BOQlen2TVAdC8inK8DqZC5GH+TuIjVnZf92XqIXxjCP4Lm
            NaAQtolmW5VnYUYuJ4XDunand2cney0YiQ3uDpEWOWDzg3NiMgMDcdvdy7lFFQ9a
            jD1HtX+11EVvyafK5yZD0evwJ83T91seSHgpEWM/5riD5KxsrVW4Jwjz4XDge5GK
            uS7B12I7OpLl/pW2cRUtsQa9T7j3vrr3S2GJU52wypKymT1r2VafxNpXFzSC3n2M
            RVh6ubmyZGpbCux6h/4GmvYcU6nE9jL1g23kU/Vigcn1jyf7m+5oNnmaWw0MgT57
            /QbSf+RnLn/TN+y+Isdm+gGydedLKvZ01IgZe02f/X0cFMjSb+whhoXGPz2bOZtr
            ai2IJmHnLzbVHrz4CnCzbMws6fJhJJC88DNvLd548v6foGI2ZjizLEdBYlJEi03e
            aiVCf0I6J8hUyhXCiLHTBL/kYg0PbUaMlRJE2fnyKYDBiQa6Iin7HbpccSi3834h
            jvpe4XyZYp6HEH6uBccydQov54LquhjA9XJJKAr/419p1S/ycxFJtTIMCdZHs/6/
            Tc3AEw9qho4bqeNrzon7Ooq2LY05AkfI8J95u/eoRtVSF5JEQj+t+21jPrv0W9cC
            AwEAAaNTMFEwHQYDVR0OBBYEFMRInYEFqNlxmNv1iKHJCwD2Er+IMB8GA1UdIwQY
            MBaAFMRInYEFqNlxmNv1iKHJCwD2Er+IMA8GA1UdEwEB/wQFMAMBAf8wDQYJKoZI
            hvcNAQELBQADggIBAHK/PhggI3N0I/AJaM8dJAyDgYXTw8GC2u1p/mr7bJWfYVhT
            sLkUnal2AKxtbqtczqtGx/syLZaiGOKotUxfPqSz36xFpj/NYk1oRdGahkMKNDtl
            CtlIxBELdhMKwhahKLQGGybwbxy33YH9oYHQODCQIbWiJuojZaGknAfOq4JGb/bb
            YGtHfgBMho4cMFwCCtnRZiUf98LTOk7SQLCjbDrS5uAGIegkVv4Wms0xLEmfwMz3
            6AUOYio+/uSI/ncdxslMK2OdWxNr+7iHVm0RXsCvVTmQlZDpWCWPQuwKkYEsODLf
            k3XVpVtynyaQwZWbkpr63kZFKqxl8PcGemRjOI7trBRir7h8AN1GWNthnxs7fbRt
            RXt89F/sw51/BPR5VAbE0ONp6p+QvlTvMK99D8W94rblZBbOeab/q6rbo7YOxyTw
            GecMkTnl+aGnk1ggFW/HA/gnavbisLNlzWDW6gzhfKL2IhzV7CUNih16ypgbFq8Y
            rVfWdOS3+Eot4U18MIsQzoq2bTKgSim5xKqLGMq9oSHh5soeTc6RKnAzHIbqmbZN
            OqSZHKXUVXn1025Y+t5izNd/gt23ZzNc3nTf0A7FgVhsVbROEMfSecK4rLVO5IK2
            7Aj8HTznsehUEIWv/giczL5nbz/iN4R6NJ+S4bJTcFMMfoapYM00pj/fjRc+
            -----END CERTIFICATE-----
            ";
    private const string RSA_PUBLIC_KEY =
        @"-----BEGIN PUBLIC KEY-----
            MIICIjANBgkqhkiG9w0BAQEFAAOCAg8AMIICCgKCAgEA49JI4i5PBbl02coZnWao
            jBa5ToQTZEXthKBMmuSXCpDhaNZEBnkbmF0J0xOTZ9BOQlen2TVAdC8inK8DqZC5
            GH+TuIjVnZf92XqIXxjCP4LmNaAQtolmW5VnYUYuJ4XDunand2cney0YiQ3uDpEW
            OWDzg3NiMgMDcdvdy7lFFQ9ajD1HtX+11EVvyafK5yZD0evwJ83T91seSHgpEWM/
            5riD5KxsrVW4Jwjz4XDge5GKuS7B12I7OpLl/pW2cRUtsQa9T7j3vrr3S2GJU52w
            ypKymT1r2VafxNpXFzSC3n2MRVh6ubmyZGpbCux6h/4GmvYcU6nE9jL1g23kU/Vi
            gcn1jyf7m+5oNnmaWw0MgT57/QbSf+RnLn/TN+y+Isdm+gGydedLKvZ01IgZe02f
            /X0cFMjSb+whhoXGPz2bOZtrai2IJmHnLzbVHrz4CnCzbMws6fJhJJC88DNvLd54
            8v6foGI2ZjizLEdBYlJEi03eaiVCf0I6J8hUyhXCiLHTBL/kYg0PbUaMlRJE2fny
            KYDBiQa6Iin7HbpccSi3834hjvpe4XyZYp6HEH6uBccydQov54LquhjA9XJJKAr/
            419p1S/ycxFJtTIMCdZHs/6/Tc3AEw9qho4bqeNrzon7Ooq2LY05AkfI8J95u/eo
            RtVSF5JEQj+t+21jPrv0W9cCAwEAAQ==
            -----END PUBLIC KEY-----
            ";
    #endregion
    // Constants
    private const string BASE_URL = "https://server";
    private const string CLIENT_ID = "ppk-client";
    private const string CLIENT_SECRET = "JUEKX2XugFv5XrX3";
    private const string DEVICE_PIN = "4412";
    private const string DEVICE_REGISTRATION_INITIATION_URL = $"{BASE_URL}/my/devices/register/init";
    private const string DEVICE_REGISTRATION_COMPLETE_URL = $"{BASE_URL}/my/devices/register/complete";
    private const string DEVICE_AUTHORIZATION_URL = $"{BASE_URL}/my/devices/connect/authorize";
    private const string AUTHORIZATION_DETAILS_PAYLOAD = """
        [
           {
              "type": "payment_initiation",
              "actions": [
                 "initiate",
                 "status",
                 "cancel"
              ],
              "locations": [
                 "https://example.com/payments"
              ],
              "instructedAmount": {
                 "currency": "EUR",
                 "amount": "123.50"
              },
              "creditorName": "Merchant A",
              "creditorAccount": {
                 "iban": "DE02100100109307118603"
              },
              "remittanceInformationUnstructured": "Ref Number Merchant"
           }
        ]
        """;
    private const string AUTHORIZATION_DETAILS_PAYLOAD_OTHER = """
        [
            {
              "type": "medical_record",
              "sens": [ "HIV", "ETH", "MART" ],
              "actions": [ "read" ],
              "datatypes": [ "Patient", "Observation", "Appointment" ],
              "identifier": "patient-541235",
              "locations": [ "https://records.example.com/" ]
             }
        ]
        """;
    private const string AUTHORIZATION_DETAILS_PAYLOAD_OBJECT = """
        {
          "type": "medical_record",
          "sens": [ "HIV", "ETH", "MART" ],
          "actions": [ "read" ],
          "datatypes": [ "Patient", "Observation", "Appointment" ],
          "identifier": "patient-541235",
          "locations": [ "https://records.example.com/" ]
         }
        """;
    // Private fields
    private readonly HttpClient _httpClient;
    private readonly IHost _host;
    private readonly ITestOutputHelper _output;
    private IServiceProvider _serviceProvider;
    private string _identityDatabaseName = $"IdentityDb.Test_{Environment.Version.Major}_{Guid.NewGuid()}";
    private string _signInLogDatabaseName = $"SignInLogDb.Test_{Environment.Version.Major}_{Guid.NewGuid()}";
    private readonly List<Event> _raisedEvents = [];

    public CustomGrantsIntegrationTests(ITestOutputHelper output) {
        _output = output;
        _host = new HostBuilder().ConfigureWebHost(builder => {
        builder.UseTestServer();
        builder.ConfigureAppConfiguration(builder => {
            builder.AddInMemoryCollection(new Dictionary<string, string?> {
                ["IdentityOptions:User:Devices:DefaultAllowedRegisteredDevices"] = "20",
                ["IdentityOptions:User:Devices:MaxAllowedRegisteredDevices"] = "40",
                ["IdentityOptions:User:Devices:RequirePasswordAfterUserUpdate"] = "true",
                ["IdentityOptions:ActionRateLimiter:MaxAttempts"] = "2",
                ["Totp:EnableDeveloperTotp"] = "true"
            });
        });
        builder.ConfigureServices((ctx, services) => {
            services.AddTotpServiceFactory(ctx.Configuration)
                    .AddSmsServiceNoop()
                    .AddPushNotificationServiceNoop()
                    .AddLocalization()
                    .AddActionRateLimiter(ctx.Configuration)
                    .AddDbContext<ExtendedIdentityDbContext<User, Role>>(builder => builder.UseInMemoryDatabase(_identityDatabaseName));
            services.AddTransient<IUserRequirementProvider<User>, UserRequirementProviderNoOp>();
            services.AddIdentity<User, Role>()
                    .AddExtendedUserManager()
                    .AddUserStore<ExtendedUserStore<ExtendedIdentityDbContext<User, Role>, User, Role>>()
                    .AddExtendedSignInManager()
                    .AddEntityFrameworkStores<ExtendedIdentityDbContext<User, Role>>()
                    .AddExtendedPhoneNumberTokenProvider(ctx.Configuration);
            services.AddIdentityServer(options => {
                options.EmitStaticAudienceClaim = true;
                options.Events.RaiseErrorEvents = true;
                options.Events.RaiseInformationEvents = true;
                options.Events.RaiseFailureEvents = true;
                options.Events.RaiseSuccessEvents = true;
            })
            .AddInMemoryIdentityResources(GetIdentityResources())
            .AddInMemoryApiScopes(GetApiScopes())
            .AddInMemoryApiResources(GetApiResources())
            .AddInMemoryClients(GetClients())
            .AddAspNetIdentity<User>()
            .AddInMemoryPersistedGrants()
            .AddExtendedResourceOwnerPasswordValidator()
.AddDeviceAuthentication(options => options.AddUserDeviceStoreEntityFrameworkCore())
.AddDelegationGrantValidator()
.AddExtensionGrantValidator<TotpGrantValidator>()
.AddOtpAuthenticateGrantValidator()
            .AddDeveloperSigningCredential(persistKey: false)
            .AddSignInLogs(options => {
                options.UseEntityFrameworkCoreStore(dbBuilder => dbBuilder.UseInMemoryDatabase(_signInLogDatabaseName));
                options.Enable = true;
                options.ImpossibleTravel.Guard = true;
                options.ImpossibleTravel.AcceptableSpeed = 90d;
                options.ImpossibleTravel.FlowType = ImpossibleTravelFlowType.PromptMfa;
                options.DequeueBatchSize = 1; // this will force immediate processing of event from the channel
            });
            // Replace the default event sink with a composite one that captures events for testing purposes.
            var sinkDescriptor = services.Last(d => d.ServiceType == typeof(IEventSink));
            services.Remove(sinkDescriptor);
            services.Add(new ServiceDescriptor(typeof(IEventSink), sp => {
                var inner = (IEventSink)ActivatorUtilities.CreateInstance(sp, sinkDescriptor.ImplementationType!);
                return new CompositeEventSink(inner, _raisedEvents);
            }, sinkDescriptor.Lifetime));
            services.AddTransient<ITokenResponseGenerator, ExtendedTokenResponseGenerator>();
#if !NET9_0_OR_GREATER
            services.AddTransient<ITokenCreationService, ExtendedTokenCreationService>();
#endif
        });
        builder.Configure(app => {
            app.UseForwardedHeaders(new() {
                ForwardedHeaders = ForwardedHeaders.XForwardedFor
            });
            app.UseIdentityServer();
            app.IdentityStoreSetup();
        });
        }).Start();
        var server = _host.GetTestServer();
        var handler = server.CreateHandler();
        _serviceProvider = server.Services;
        _httpClient = new HttpClient(handler) {
            BaseAddress = new Uri(BASE_URL)
        };
    }

    public User TestUser { get; set; } = null!;

    public async ValueTask InitializeAsync() {
        TestUser = await InitTestUserAsync();
    }

    public async ValueTask DisposeAsync() {
        _httpClient.Dispose();
        try {
            await _host.StopAsync();
        } finally {
            _host.Dispose();
        }
    }

    #region Device Authentication Tests
    [Fact]
    public async Task Can_Register_New_Device_Using_Biometric() {
        var deviceId = Guid.NewGuid().ToString();
        var response = await RegisterDeviceUsingBiometric(deviceId);
        var responseJson = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        if (!response.IsSuccessStatusCode) {
            _output.WriteLine(responseJson);
        }
        var responseDto = JsonSerializer.Deserialize<TrustedDeviceCompleteRegistrationResultDto>(responseJson);
        Assert.True(response.IsSuccessStatusCode);
        Assert.IsType<Guid>(responseDto?.RegistrationId);
    }

    [Fact]
    public Task Can_Register_Device_Using_Pin_When_Already_Supports_Fingerprint_Test() => RegisterDeviceUsingPinWhenAlreadySupportsBiometric();

    [Fact]
    public Task Can_Register_New_Device_Using_Pin_Test() => RegisterNewDeviceUsingPin();

    [Fact]
    public Task Can_Register_Device_Using_Fingerprint_When_Already_Supports_Pin_Test() => RegisterDeviceUsingFingerprintWhenAlreadySupportsPin();

    #region Session Id Tests

    [Fact]
    public async Task Password_Grant_Issues_New_SessionId() {
        var tokenResponse = await LoginWithPasswordGrant(userName: "someone@indice.gr", password: "xxxxxxx");
        var sessionId = GetSessionId(tokenResponse);
        Assert.False(string.IsNullOrWhiteSpace(sessionId));
        Assert.Contains(_raisedEvents.OfType<ExtendedUserLoginSuccessEvent>(), loginEvent => loginEvent.SessionId == sessionId);
    }

    [Fact]
    public async Task Password_Grant_Issues_Different_SessionId_Per_Login() {
        var firstLogin = await LoginWithPasswordGrant(userName: "someone@indice.gr", password: "xxxxxxx");
        var secondLogin = await LoginWithPasswordGrant(userName: "someone@indice.gr", password: "xxxxxxx");
        Assert.NotEqual(GetSessionId(firstLogin), GetSessionId(secondLogin));
        Assert.Contains(_raisedEvents.OfType<ExtendedUserLoginSuccessEvent>(), loginEvent => loginEvent.SessionId == GetSessionId(firstLogin));
        Assert.Contains(_raisedEvents.OfType<ExtendedUserLoginSuccessEvent>(), loginEvent => loginEvent.SessionId == GetSessionId(secondLogin));
    }

    [Fact]
    public async Task Password_Grant_Issues_Token_For_Unexpired_Temporary_Password() {
        // Password grant clients read password_expired and run their change password flow with this token. Refusing it is a breaking change.
        var userManager = _serviceProvider.GetRequiredService<ExtendedUserManager<User>>();
        var result = await userManager.MarkPasswordAsTemporaryAsync(TestUser, TestContext.Current.CancellationToken);
        Assert.True(result.Succeeded);
        Assert.False(TestUser.HasExpiredTemporaryPassword());

        var tokenResponse = await LoginWithPasswordGrant(userName: TestUser.UserName!, password: "xxxxxxx");

        Assert.False(tokenResponse.IsError, tokenResponse.ErrorDescription);
        Assert.False(string.IsNullOrWhiteSpace(tokenResponse.AccessToken));
    }

    [Fact]
    public async Task Password_Grant_For_Unknown_UserName_Is_Locked_Out_After_Limit() {
        var userName = $"{Guid.NewGuid()}@indice.gr";

        var first = await LoginWithPasswordGrant(userName: userName, password: "xxxxxxx");
        var second = await LoginWithPasswordGrant(userName: userName.ToUpperInvariant(), password: "xxxxxxx");
        var third = await LoginWithPasswordGrant(userName: userName, password: "xxxxxxx");
        var otherUserName = await LoginWithPasswordGrant(userName: $"{Guid.NewGuid()}@indice.gr", password: "xxxxxxx");
        var knownUser = await LoginWithPasswordGrant(userName: TestUser.UserName!, password: "xxxxxxx");

        Assert.Equal("107", first.ErrorDescription);
        Assert.Equal("107", second.ErrorDescription);
        Assert.Equal("104", third.ErrorDescription);
        Assert.Equal("invalid_grant", third.Error);
        Assert.Equal("107", otherUserName.ErrorDescription);
        Assert.False(knownUser.IsError, knownUser.ErrorDescription);
        Assert.Equal(3, _raisedEvents.OfType<ExtendedUserLoginFailureEvent>().Count(x => string.Equals(x.Username, userName, StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public async Task DeviceAuthentication_Pin_Issues_New_SessionId() {
        var registrationResult = await RegisterDeviceUsingPinWhenAlreadySupportsBiometric();
        var tokenResponse = await LoginWithDevicePin(registrationResult.RegistrationId);
        var sessionId = GetSessionId(tokenResponse);
        Assert.False(string.IsNullOrWhiteSpace(sessionId));
        Assert.Contains(_raisedEvents.OfType<ExtendedUserLoginSuccessEvent>(), loginEvent => loginEvent.SessionId == sessionId);
    }

    [Fact]
    public async Task DeviceAuthentication_Fingerprint_Issues_New_SessionId() {
        var registrationResult = await RegisterDeviceUsingFingerprintWhenAlreadySupportsPin();
        var codeVerifier = GenerateCodeVerifier();
        var challenge = await InitiateDeviceAuthenticationUsingFingerprint(codeVerifier, registrationResult.RegistrationId);
        var discoveryDocument = await _httpClient.GetDiscoveryDocumentAsync(cancellationToken: TestContext.Current.CancellationToken);
        var signature = SignMessage(challenge, GetX509SigningCredentials());
        using var tokenRequest = new TokenRequest {
            Address = discoveryDocument.TokenEndpoint,
            ClientId = CLIENT_ID,
            ClientSecret = CLIENT_SECRET,
            GrantType = CustomGrantTypes.DeviceAuthentication,
            Parameters = {
                { "code", challenge },
                { "code_signature", signature },
                { "code_verifier", codeVerifier },
                { "registration_id", registrationResult.RegistrationId.ToString() },
                { "public_key", CERTIFICATE_PUBLIC_KEY },
                { "scope", $"{IdentityServerConstants.StandardScopes.OpenId} {IdentityServerConstants.StandardScopes.Phone} scope1" }
            }
        };
        var tokenResponse = await _httpClient.RequestTokenAsync(tokenRequest, cancellationToken: TestContext.Current.CancellationToken);
        var sessionId = GetSessionId(tokenResponse);
        Assert.False(string.IsNullOrWhiteSpace(sessionId));
        Assert.Contains(_raisedEvents.OfType<ExtendedUserLoginSuccessEvent>(), loginEvent => loginEvent.SessionId == sessionId);
    }

    [Fact]
    public async Task Refresh_Token_Preserves_SessionId() {
        var loginResponse = await LoginWithPasswordGrant(userName: "someone@indice.gr", password: "xxxxxxx", requestOfflineAccess: true);
        var loginSessionId = GetSessionId(loginResponse);
        
        var discoveryDocument = await _httpClient.GetDiscoveryDocumentAsync(cancellationToken: TestContext.Current.CancellationToken);
        using var firstRefreshRequest = new RefreshTokenRequest {
            Address = discoveryDocument.TokenEndpoint,
            ClientId = CLIENT_ID,
            ClientSecret = CLIENT_SECRET,
            RefreshToken = loginResponse.RefreshToken!
        };
        var firstRefresh = await _httpClient.RequestRefreshTokenAsync(firstRefreshRequest, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(loginSessionId, GetSessionId(firstRefresh));
        
        // refresh again
        using var secondRefreshRequest = new RefreshTokenRequest {
            Address = discoveryDocument.TokenEndpoint,
            ClientId = CLIENT_ID,
            ClientSecret = CLIENT_SECRET,
            RefreshToken = firstRefresh.RefreshToken ?? loginResponse.RefreshToken!
        };
        var secondRefresh = await _httpClient.RequestRefreshTokenAsync(secondRefreshRequest, cancellationToken: TestContext.Current.CancellationToken);
        
        Assert.Equal(loginSessionId, GetSessionId(secondRefresh));
        Assert.Contains(_raisedEvents.OfType<ExtendedUserLoginSuccessEvent>(), loginEvent => loginEvent.SessionId == loginSessionId);
    }
    
    [Fact(Skip = "Known discrepancy between IS4 and Duende on handling of UpdateAccessTokenClaimsOnRefresh with SessionId.")]
    public async Task Refresh_Token_Preserves_SessionId_When_Client_Updates_Claims_On_Refresh() {
        var loginResponse = await LoginWithPasswordGrant(userName: "someone@indice.gr", password: "xxxxxxx", requestOfflineAccess: true, clientId: "ppk-client-update-claims");
        var loginSessionId = GetSessionId(loginResponse);
        
        var discoveryDocument = await _httpClient.GetDiscoveryDocumentAsync(cancellationToken: TestContext.Current.CancellationToken);
        using var refreshTokenRequest = new RefreshTokenRequest {
            Address = discoveryDocument.TokenEndpoint,
            ClientId = "ppk-client-update-claims",
            ClientSecret = CLIENT_SECRET,
            RefreshToken = loginResponse.RefreshToken!
        };
        var refreshResponse = await _httpClient.RequestRefreshTokenAsync(refreshTokenRequest, cancellationToken: TestContext.Current.CancellationToken);
        
        Assert.Equal(loginSessionId, GetSessionId(refreshResponse));
    }

    [Fact]
    public async Task Delegation_Grant_Preserves_SessionId_From_Password_Login() {
        var loginResponse = await LoginWithPasswordGrant(userName: "someone@indice.gr", password: "xxxxxxx");
        var loginSessionId = GetSessionId(loginResponse);
        
        var delegationResponse = await RequestDelegationToken(loginResponse.AccessToken!);
        
        AssertSidClaimExists(delegationResponse);
        Assert.StartsWith($"{SessionIdPrefixes.Password}.", loginSessionId);
        Assert.Equal(loginSessionId, GetSessionId(delegationResponse));
    }

    [Fact]
    public async Task Delegation_Grant_Preserves_SessionId_And_DeviceId_From_Device_Login() {
        var registrationResult = await RegisterDeviceUsingPinWhenAlreadySupportsBiometric();
        var loginResponse = await LoginWithDevicePin(registrationResult.RegistrationId);
        var loginSessionId = GetSessionId(loginResponse);
        var loginDeviceId = GetDeviceId(loginResponse);
        Assert.False(string.IsNullOrWhiteSpace(loginDeviceId));

        var delegationResponse = await RequestDelegationToken(loginResponse.AccessToken!);
        
        AssertSidClaimExists(delegationResponse);
        Assert.StartsWith($"{SessionIdPrefixes.DeviceAuthentication}.", loginSessionId);
        Assert.Equal(loginSessionId, GetSessionId(delegationResponse));
        Assert.Equal(loginDeviceId, GetDeviceId(delegationResponse));
    }

    [Fact]
    public async Task Delegation_Grant_Refresh_Preserves_SessionId_And_DeviceId() {
        var registrationResult = await RegisterDeviceUsingPinWhenAlreadySupportsBiometric();
        var loginResponse = await LoginWithDevicePin(registrationResult.RegistrationId);
        var loginSessionId = GetSessionId(loginResponse);
        var loginDeviceId = GetDeviceId(loginResponse);
        Assert.False(string.IsNullOrWhiteSpace(loginDeviceId));

        var delegationResponse = await RequestDelegationToken(loginResponse.AccessToken!, requestOfflineAccess: true);
        Assert.False(string.IsNullOrWhiteSpace(delegationResponse.RefreshToken));

        var discoveryDocument = await _httpClient.GetDiscoveryDocumentAsync(cancellationToken: TestContext.Current.CancellationToken);
        using var refreshRequest = new RefreshTokenRequest {
            Address = discoveryDocument.TokenEndpoint,
            ClientId = CLIENT_ID,
            ClientSecret = CLIENT_SECRET,
            RefreshToken = delegationResponse.RefreshToken!
        };
        var refreshResponse = await _httpClient.RequestRefreshTokenAsync(refreshRequest, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(loginSessionId, GetSessionId(refreshResponse));
        Assert.Equal(loginDeviceId, GetDeviceId(refreshResponse));
    }

    #endregion

    private async Task<TokenResponse> RequestDelegationToken(string token, bool requestOfflineAccess = false) {
        var discoveryDocument = await _httpClient.GetDiscoveryDocumentAsync();
        var scope = $"{IdentityServerConstants.StandardScopes.OpenId} {IdentityServerConstants.StandardScopes.Phone} scope1";
        if (requestOfflineAccess) {
            scope = $"{scope} {IdentityServerConstants.StandardScopes.OfflineAccess}";
        }
        using var tokenRequest = new TokenRequest {
            Address = discoveryDocument.TokenEndpoint,
            ClientId = CLIENT_ID,
            ClientSecret = CLIENT_SECRET,
            GrantType = CustomGrantTypes.Delegation,
            Parameters = {
                { "token", token },
                { "scope", scope }
            }
        };
        return await _httpClient.RequestTokenAsync(tokenRequest);
    }

    private static string? GetSessionId(TokenResponse tokenResponse) {
        Assert.False(tokenResponse.IsError, tokenResponse.ErrorDescription ?? tokenResponse.Error);
        var accessToken = new Microsoft.IdentityModel.JsonWebTokens.JsonWebToken(tokenResponse.AccessToken);
        return accessToken.TryGetClaim(BasicClaimTypes.SessionId, out var sessionId) ? sessionId.Value : null;
    }

    private static string? GetDeviceId(TokenResponse tokenResponse) {
        Assert.False(tokenResponse.IsError, tokenResponse.ErrorDescription ?? tokenResponse.Error);
        var accessToken = new Microsoft.IdentityModel.JsonWebTokens.JsonWebToken(tokenResponse.AccessToken);
        return accessToken.TryGetClaim(BasicClaimTypes.DeviceId, out var deviceId) ? deviceId.Value : null;
    }

    private async Task<TokenResponse> LoginWithDevicePin(Guid registrationId) {
        var discoveryDocument = await _httpClient.GetDiscoveryDocumentAsync();
        using var tokenRequest = new TokenRequest {
            Address = discoveryDocument.TokenEndpoint,
            ClientId = CLIENT_ID,
            ClientSecret = CLIENT_SECRET,
            GrantType = CustomGrantTypes.DeviceAuthentication,
            Parameters = {
                { "registration_id", registrationId.ToString() },
                { "pin", DEVICE_PIN },
                { "scope", $"{IdentityServerConstants.StandardScopes.OpenId} {IdentityServerConstants.StandardScopes.Phone} scope1" }
            }
        };
        return await _httpClient.RequestTokenAsync(tokenRequest);
    }

    [Fact]
    public async Task Can_Authenticate_Existing_Device_Using_Fingerprint() {
        var registrationResult = await RegisterDeviceUsingFingerprintWhenAlreadySupportsPin();
        var codeVerifier = GenerateCodeVerifier();
        var challenge = await InitiateDeviceAuthenticationUsingFingerprint(codeVerifier, registrationResult.RegistrationId);
        var discoveryDocument = await _httpClient.GetDiscoveryDocumentAsync(cancellationToken: TestContext.Current.CancellationToken);
        var x509SigningCredentials = GetX509SigningCredentials();
        var signature = SignMessage(challenge, x509SigningCredentials);
        var tokenResponse = await _httpClient.RequestTokenAsync(new TokenRequest {
            Address = discoveryDocument.TokenEndpoint,
            ClientId = CLIENT_ID,
            ClientSecret = CLIENT_SECRET,
            GrantType = CustomGrantTypes.DeviceAuthentication,
            Parameters = {
                { "code", challenge },
                { "code_signature", signature },
                { "code_verifier", codeVerifier },
                { "registration_id", registrationResult.RegistrationId.ToString() },
                { "public_key", CERTIFICATE_PUBLIC_KEY },
                { "scope", $"{IdentityServerConstants.StandardScopes.OpenId} {IdentityServerConstants.StandardScopes.Phone} scope1" }
            }
        }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(tokenResponse.IsError);
        AssertSidClaimExists(tokenResponse);
    }

private static void AssertSidClaimExists(TokenResponse tokenResponse) {
    Assert.False(string.IsNullOrWhiteSpace(tokenResponse.AccessToken));
    Assert.False(string.IsNullOrWhiteSpace(tokenResponse.IdentityToken));

    var handler = new JwtSecurityTokenHandler();
    var accessJwt = handler.ReadJwtToken(tokenResponse.AccessToken);
    var idJwt = handler.ReadJwtToken(tokenResponse.IdentityToken);

    Assert.Contains(accessJwt.Claims, c => c.Type == BasicClaimTypes.SessionId);
    Assert.Contains(idJwt.Claims, c => c.Type == BasicClaimTypes.SessionId);
}

    [Fact]
    public async Task Can_Authenticate_Existing_Device_Using_Pin() {
        var registrationResult = await RegisterDeviceUsingPinWhenAlreadySupportsBiometric();
        var discoveryDocument = await _httpClient.GetDiscoveryDocumentAsync(cancellationToken: TestContext.Current.CancellationToken);
        var tokenResponse = await _httpClient.RequestTokenAsync(new TokenRequest {
            Address = discoveryDocument.TokenEndpoint,
            ClientId = CLIENT_ID,
            ClientSecret = CLIENT_SECRET,
            GrantType = CustomGrantTypes.DeviceAuthentication,
            Parameters = {
                { "registration_id", registrationResult.RegistrationId.ToString() },
                { "pin", DEVICE_PIN },
                { "scope", $"{IdentityServerConstants.StandardScopes.OpenId} {IdentityServerConstants.StandardScopes.Phone} scope1" }
            }
        }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(tokenResponse.IsError);
        AssertSidClaimExists(tokenResponse);
    }

    [Fact(Skip = "Needs configuration change")]
    public async Task Register_More_Devices_Than_Allowed_Fails() {
        var hasAnyError = false;
        for (var i = 0; i < 5; i++) {
            var deviceId = Guid.NewGuid().ToString();
            var response = await RegisterDeviceUsingBiometric(deviceId);
            if (!response.IsSuccessStatusCode) {
                hasAnyError = true;
                var responseJson = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
                _output.WriteLine(responseJson);
                var validation = JsonSerializer.Deserialize<ValidationProblemDetails>(responseJson, JsonSerializerOptionDefaults.GetDefaultSettings())!;
                Assert.Collection(validation.Errors.Keys, errorCode => errorCode.Contains("MaxNumberOfDevices"));
                break;
            }
        }
        if (!hasAnyError) {
            Assert.Fail("We should have a validation error by the end of the loop.");
        }
    }

    [Fact]
    public async Task Changing_Password_Blocks_Device() {
        var userManager = _serviceProvider.GetRequiredService<ExtendedUserManager<User>>();
        // 2. Register a new device using biometric login.
        var deviceId = Guid.NewGuid().ToString();
        var response = await RegisterDeviceUsingBiometric(deviceId, userName: "someone@indice.gr");
        if (!response.IsSuccessStatusCode) {
            Assert.Fail("Device could not be created.");
        }
        var dbContext = _serviceProvider.GetRequiredService<ExtendedIdentityDbContext<User, Role>>();
        await dbContext.Entry(TestUser).ReloadAsync(TestContext.Current.CancellationToken);
        // 3. Change username. 
        var result = await userManager.SetUserNameAsync(TestUser, "someone_new@indice.gr");
        if (!result.Succeeded) {
            var error = result.Errors.FirstOrDefault();
            Assert.Fail($"Failed to set new username. ErrorCode: {error?.Code}, ErrorDescription: {error?.Description}");
        }
        var device = await userManager.GetDeviceByIdAsync(TestUser, deviceId, TestContext.Current.CancellationToken);
        if (device is null) {
            Assert.Fail("User device could not be found.");
        }
        // 4. At that point all devices should require username and password in the next login.
        Assert.True(device.RequiresPassword);
        var responseJson = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var responseDto = JsonSerializer.Deserialize<TrustedDeviceCompleteRegistrationResultDto>(responseJson);
        Assert.IsType<Guid>(responseDto?.RegistrationId);

        async Task<TokenResponse> LoginWithFingerprint(Guid registrationId) {
            var codeVerifier = GenerateCodeVerifier();
            var challenge = await InitiateDeviceAuthenticationUsingFingerprint(codeVerifier, registrationId);
            var discoveryDocument = await _httpClient.GetDiscoveryDocumentAsync();
            var x509SigningCredentials = GetX509SigningCredentials();
            var signature = SignMessage(challenge, x509SigningCredentials);
            return await _httpClient.RequestTokenAsync(new TokenRequest {
                Address = discoveryDocument.TokenEndpoint,
                ClientId = CLIENT_ID,
                ClientSecret = CLIENT_SECRET,
                GrantType = CustomGrantTypes.DeviceAuthentication,
                Parameters = {
                    { "code", challenge },
                    { "code_signature", signature },
                    { "code_verifier", codeVerifier },
                    { "registration_id", registrationId.ToString() },
                    { "public_key", CERTIFICATE_PUBLIC_KEY },
                    { "scope", $"{IdentityServerConstants.StandardScopes.OpenId} {IdentityServerConstants.StandardScopes.Phone} scope1" }
                }
            });
        }

        // 5. Login with fingerprint. This is expected to fail.
        var tokenResponse = await LoginWithFingerprint(responseDto.RegistrationId);
        Assert.True(tokenResponse.IsError);
        Assert.True(tokenResponse.ErrorDescription == "requires_password");
        // 6. Now we login with username and password using the resource owner password grant. This should make the device usable again.
        await LoginWithPasswordGrant("someone_new@indice.gr", "xxxxxxx", deviceId);
        // 7. Login again with fingerprint. This is expected to succeed.
        tokenResponse = await LoginWithFingerprint(responseDto.RegistrationId);
        Assert.False(tokenResponse.IsError);
        AssertSidClaimExists(tokenResponse);
    }
    #endregion

    #region Authorization Details Tests https://datatracker.ietf.org/doc/html/rfc9396

    [Fact]
    public async Task CreateAuthorizationDetails_JsonArray_Using4Pin() {
        var registrationResult = await RegisterDeviceUsingPinWhenAlreadySupportsBiometric();
        var discoveryDocument = await _httpClient.GetDiscoveryDocumentAsync(cancellationToken: TestContext.Current.CancellationToken);
        var tokenResponse = await _httpClient.RequestTokenAsync(new TokenRequest {
            Address = discoveryDocument.TokenEndpoint,
            ClientId = CLIENT_ID,
            ClientSecret = CLIENT_SECRET,
            GrantType = CustomGrantTypes.DeviceAuthentication,
            Parameters = {
                { "registration_id", registrationResult.RegistrationId.ToString() },
                { "pin", DEVICE_PIN },
                { "scope", $"{IdentityServerConstants.StandardScopes.OpenId} {IdentityServerConstants.StandardScopes.Phone} scope1" },
                { "authorization_details", AUTHORIZATION_DETAILS_PAYLOAD }
            }
        }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(tokenResponse.IsError);
        AssertSidClaimExists(tokenResponse);
    }

    [Fact]
    public async Task CreateAuthorizationDetails_JsonObject_Using4Pin() {
        var registrationResult = await RegisterDeviceUsingPinWhenAlreadySupportsBiometric();
        var discoveryDocument = await _httpClient.GetDiscoveryDocumentAsync(cancellationToken: TestContext.Current.CancellationToken);
        var tokenResponse = await _httpClient.RequestTokenAsync(new TokenRequest {
            Address = discoveryDocument.TokenEndpoint,
            ClientId = CLIENT_ID,
            ClientSecret = CLIENT_SECRET,
            GrantType = CustomGrantTypes.DeviceAuthentication,
            Parameters = {
                { "registration_id", registrationResult.RegistrationId.ToString() },
                { "pin", DEVICE_PIN },
                { "scope", $"{IdentityServerConstants.StandardScopes.OpenId} {IdentityServerConstants.StandardScopes.Phone} scope1" },
                { "authorization_details", AUTHORIZATION_DETAILS_PAYLOAD_OBJECT }
            }
        }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(tokenResponse.IsError);
        AssertSidClaimExists(tokenResponse);
    }

    [Fact]
    public async Task CreateAuthorizationDetails_InvalidPayload_Using4Pin() {
        var registrationResult = await RegisterDeviceUsingPinWhenAlreadySupportsBiometric();
        var discoveryDocument = await _httpClient.GetDiscoveryDocumentAsync(cancellationToken: TestContext.Current.CancellationToken);
        var tokenResponse = await _httpClient.RequestTokenAsync(new TokenRequest {
            Address = discoveryDocument.TokenEndpoint,
            ClientId = CLIENT_ID,
            ClientSecret = CLIENT_SECRET,
            GrantType = CustomGrantTypes.DeviceAuthentication,
            Parameters = {
                { "registration_id", registrationResult.RegistrationId.ToString() },
                { "pin", DEVICE_PIN },
                { "scope", $"{IdentityServerConstants.StandardScopes.OpenId} {IdentityServerConstants.StandardScopes.Phone} scope1" },
                { "authorization_details", """{ "something": 123 }""" }
            }
        }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(tokenResponse.IsError);
        Assert.Equal("invalid_authorization_details", tokenResponse.Error);
    }

    [Fact]
    public async Task CreateAuthorizationDetails_InvalidArrayPayload_Using4Pin() {
        var registrationResult = await RegisterDeviceUsingPinWhenAlreadySupportsBiometric();
        var discoveryDocument = await _httpClient.GetDiscoveryDocumentAsync(cancellationToken: TestContext.Current.CancellationToken);
        var tokenResponse = await _httpClient.RequestTokenAsync(new TokenRequest {
            Address = discoveryDocument.TokenEndpoint,
            ClientId = CLIENT_ID,
            ClientSecret = CLIENT_SECRET,
            GrantType = CustomGrantTypes.DeviceAuthentication,
            Parameters = {
                { "registration_id", registrationResult.RegistrationId.ToString() },
                { "pin", DEVICE_PIN },
                { "scope", $"{IdentityServerConstants.StandardScopes.OpenId} {IdentityServerConstants.StandardScopes.Phone} scope1" },
                { "authorization_details", """[{"type": "payment_initiation"},{ "something": 123 }]""" }
            }
        }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(tokenResponse.IsError);
        Assert.Equal("invalid_authorization_details", tokenResponse.Error);
    }

    [Fact]
    public async Task CreateAuthorizationDetails_UsingBiometrics() {
        var registrationResult = await RegisterDeviceUsingFingerprintWhenAlreadySupportsPin();
        var codeVerifier = GenerateCodeVerifier();
        var challenge = await InitiateDeviceAuthenticationUsingFingerprint(codeVerifier, registrationResult.RegistrationId);
        var discoveryDocument = await _httpClient.GetDiscoveryDocumentAsync(cancellationToken: TestContext.Current.CancellationToken);
        var x509SigningCredentials = GetX509SigningCredentials();
        var signature = SignMessage(challenge, x509SigningCredentials);
        var tokenResponse = await _httpClient.RequestTokenAsync(new TokenRequest {
            Address = discoveryDocument.TokenEndpoint,
            ClientId = CLIENT_ID,
            ClientSecret = CLIENT_SECRET,
            GrantType = CustomGrantTypes.DeviceAuthentication,
            Parameters = {
                { "code", challenge },
                { "code_signature", signature },
                { "code_verifier", codeVerifier },
                { "registration_id", registrationResult.RegistrationId.ToString() },
                { "public_key", CERTIFICATE_PUBLIC_KEY },
                { "scope", $"{IdentityServerConstants.StandardScopes.OpenId} {IdentityServerConstants.StandardScopes.Phone} scope1" },
                { "authorization_details", AUTHORIZATION_DETAILS_PAYLOAD }
            }
        }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(tokenResponse.IsError);
        var access_token_base64 = tokenResponse.AccessToken;
        var access_token = new Microsoft.IdentityModel.JsonWebTokens.JsonWebToken(access_token_base64);
        var iat = access_token.IssuedAt;
        Assert.NotEqual(default(DateTime), iat);
        AssertSidClaimExists(tokenResponse);
    }

    [Fact]
    public void JwtPayload_Serialize_ComplexPayload_Succeeds() {
        var payload = new JwtPayload(
            "my.identity.gr",
            null,
            null,
            DateTime.UtcNow,
            DateTime.UtcNow.AddSeconds(300));

        List<Claim> jsonClaims = [
            new("sub", Guid.NewGuid().ToString()),
            new(BasicClaimTypes.AuthorizationDetails, AUTHORIZATION_DETAILS_PAYLOAD, IdentityServerConstants.ClaimValueTypes.Json),
            new(BasicClaimTypes.AuthorizationDetails, AUTHORIZATION_DETAILS_PAYLOAD_OTHER, IdentityServerConstants.ClaimValueTypes.Json),
            new ("address", """ { "street": "Gkazi" } """, IdentityServerConstants.ClaimValueTypes.Json),
            new ("address", """ { "street": "Iakxou" } """, IdentityServerConstants.ClaimValueTypes.Json),
            new ("person", """ { "id": "123", "age": 20 } """, IdentityServerConstants.ClaimValueTypes.Json),
        ];

        // the following code have been taken from "TokenCreationServiceExtended.cs"
        var jsonTokens = jsonClaims
            .Where(x => x.ValueType is IdentityServerConstants.ClaimValueTypes.Json)
            .Select(x => new { x.Type, JsonValue = JsonDocument.Parse(x.Value).RootElement })
            .ToArray();

        var jsonObjects = jsonTokens.Where(x => x.JsonValue.ValueKind == JsonValueKind.Object).ToArray();
        var jsonObjectGroups = jsonObjects.GroupBy(x => x.Type).ToArray();
        foreach (var group in jsonObjectGroups) {
            if (payload.ContainsKey(group.Key)) {
                throw new Exception($"Can't add two claims where one is a JSON object and the other is not a JSON object ({group.Key})");
            }

            if (group.Skip(1).Any()) {
                // add as array
                payload.Add(group.Key, group.Select(x => x.JsonValue).ToArray());
            } else {
                // add just one
                payload.Add(group.Key, group.First().JsonValue);
            }
        }

        var jsonArrays = jsonTokens.Where(x => x.JsonValue.ValueKind == JsonValueKind.Array).ToArray();
        var jsonArrayGroups = jsonArrays.GroupBy(x => x.Type).ToArray();

        /*
         * Old implementation - burned [start]
         */

        //foreach (var group in jsonArrayGroups) {
        //    if (payload.ContainsKey(group.Key)) {
        //        throw new Exception(
        //            $"Can't add two claims where one is a JSON array and the other is not a JSON array ({group.Key})");
        //    }

        //    var newArr = new JsonArray();
        //    foreach (var item in group.SelectMany(x => x.JsonValue.EnumerateArray())) {
        //        newArr.Add(item);
        //    }

        //    // add just one array for the group/key/claim type
        //    payload.Add(group.Key, JsonSerializer.SerializeToElement(newArr));
        //}

        /*
         * Old implementation - burned [end]
         */

        foreach (var group in jsonArrayGroups) {
            if (payload.ContainsKey(group.Key)) {
                throw new Exception(
                    $"Can't add two claims where one is a JSON array and the other is not a JSON array ({group.Key})");
            }

            payload.Add(group.Key, group.SelectMany(x => x.JsonValue.EnumerateArray()).ToArray());
        }

        var json = payload.SerializeToJson();
        Assert.NotNull(json);
    }

    #endregion

    #region Resource Owner Password Grant Tests

    [Fact]
    public async Task Impossible_Travel_Detected_For_Existing_Device() {
        // Create new device.
        var deviceId = Guid.NewGuid().ToString();
        await RegisterDeviceUsingBiometric(deviceId);
        // Login with password grant from a specified IP address.
        _ = await LoginWithPasswordGrant("someone@indice.gr", "xxxxxxx", deviceId, "22.40.56.11");
        await Task.Delay(500, TestContext.Current.CancellationToken);
        var tokenResponse = await LoginWithPasswordGrant("someone@indice.gr", "xxxxxxx", deviceId, "67.168.97.200");
        // We rely on options.DequeueBatchSize = 1 so this will force immediate processing of event from the channel and into the database (inmemory dbcontext)
        // thus failing the second login attempt because the impossible travel guard will detect the impossible travel and block the login attempt.
        Assert.Equal(HttpStatusCode.BadRequest, tokenResponse.HttpStatusCode);
        Assert.True(tokenResponse.AccessToken is null);
    }
    #endregion

    #region Helper Methods
    private async Task<User> InitTestUserAsync(string email = "someone@indice.gr", string password = "xxxxxxx", string developerOtp = "123456", bool isAdmin = false) {
        var userManager = _serviceProvider.GetRequiredService<ExtendedUserManager<User>>();
        var user = new User {
            CreateDate = DateTimeOffset.UtcNow,
            Email = email,
            NormalizedEmail = email.ToUpperInvariant(),
            EmailConfirmed = true,
            Id = Guid.NewGuid().ToString(),
            PhoneNumber = "69XXXXXXXX",
            PhoneNumberConfirmed = true,
            UserName = email,
            NormalizedUserName = email.ToUpperInvariant(),
            Admin = isAdmin,
        };
        // 1. Create a new user.
        var result = await userManager.CreateAsync(user, password: password, validatePassword: false);
        if (!result.Succeeded) {
            Assert.Fail("User could not be created.");
        }
        await userManager.AddToRoleAsync(user, BasicRoleNames.Developer);
        await userManager.AddClaimAsync(user, new Claim(BasicClaimTypes.DeveloperTotp, developerOtp));
        return user;
    }

    private async Task<TrustedDeviceCompleteRegistrationResultDto> RegisterDeviceUsingPinWhenAlreadySupportsBiometric() {
        var tokenResponse = await LoginWithPasswordGrant(userName: "someone@indice.gr", password: "xxxxxxx");
        var codeVerifier = GenerateCodeVerifier();
        var deviceId = Guid.NewGuid().ToString();
        var challenge = await InitiateDeviceRegistrationUsingBiometric(tokenResponse.AccessToken!, codeVerifier, deviceId);
        var response = await CompleteDeviceRegistrationUsingBiometric(tokenResponse.AccessToken!, codeVerifier, deviceId, challenge);
        var responseJson = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode) {
            _output.WriteLine(responseJson);
        }
        var responseDto = JsonSerializer.Deserialize<TrustedDeviceCompleteRegistrationResultDto>(responseJson);
        Assert.True(response.IsSuccessStatusCode);
        Assert.IsType<Guid>(responseDto?.RegistrationId);
        codeVerifier = GenerateCodeVerifier();
        challenge = await InitiateDeviceRegistrationUsingPin(tokenResponse.AccessToken!, codeVerifier, deviceId);
        response = await CompleteDeviceRegistrationUsingPin(tokenResponse.AccessToken!, codeVerifier, deviceId, challenge);
        responseJson = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode) {
            _output.WriteLine(responseJson);
        }
        responseDto = JsonSerializer.Deserialize<TrustedDeviceCompleteRegistrationResultDto>(responseJson);
        Assert.True(response.IsSuccessStatusCode);
        Assert.IsType<Guid>(responseDto?.RegistrationId);
        responseDto.DeviceId = deviceId;
        return responseDto;
    }

    private async Task<string> RegisterNewDeviceUsingPin() {
        var tokenResponse = await LoginWithPasswordGrant(userName: "someone@indice.gr", password: "xxxxxxx");
        var codeVerifier = GenerateCodeVerifier();
        var deviceId = Guid.NewGuid().ToString();
        var challenge = await InitiateDeviceRegistrationUsingPin(tokenResponse.AccessToken!, codeVerifier, deviceId);
        var response = await CompleteDeviceRegistrationUsingPin(tokenResponse.AccessToken!, codeVerifier, deviceId, challenge);
        if (!response.IsSuccessStatusCode) {
            var responseJson = await response.Content.ReadAsStringAsync();
            _output.WriteLine(responseJson);
        }
        Assert.True(response.IsSuccessStatusCode);
        return deviceId;
    }

    private async Task<TrustedDeviceCompleteRegistrationResultDto> RegisterDeviceUsingFingerprintWhenAlreadySupportsPin() {
        var tokenResponse = await LoginWithPasswordGrant(userName: "someone@indice.gr", password: "xxxxxxx");
        var codeVerifier = GenerateCodeVerifier();
        var deviceId = Guid.NewGuid().ToString();
        var challenge = await InitiateDeviceRegistrationUsingPin(tokenResponse.AccessToken!, codeVerifier, deviceId);
        var response = await CompleteDeviceRegistrationUsingPin(tokenResponse.AccessToken!, codeVerifier, deviceId, challenge);
        var responseJson = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode) {
            _output.WriteLine(responseJson);
        }
        var responseDto = JsonSerializer.Deserialize<TrustedDeviceCompleteRegistrationResultDto>(responseJson);
        Assert.True(response.IsSuccessStatusCode);
        Assert.IsType<Guid>(responseDto?.RegistrationId);
        var pinRegistrationId = responseDto.RegistrationId;
        codeVerifier = GenerateCodeVerifier();
        challenge = await InitiateDeviceRegistrationUsingBiometric(tokenResponse.AccessToken!, codeVerifier, deviceId);
        response = await CompleteDeviceRegistrationUsingBiometric(tokenResponse.AccessToken!, codeVerifier, deviceId, challenge);
        responseJson = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode) {
            _output.WriteLine(responseJson);
        }
        responseDto = JsonSerializer.Deserialize<TrustedDeviceCompleteRegistrationResultDto>(responseJson);
        Assert.True(response.IsSuccessStatusCode);
        Assert.IsType<Guid>(responseDto?.RegistrationId);
        var fingerprintRegistrationId = responseDto.RegistrationId;
        Assert.Equal(pinRegistrationId, fingerprintRegistrationId);
        responseDto.DeviceId = deviceId;
        return responseDto;
    }

    private async Task<HttpResponseMessage> RegisterDeviceUsingBiometric(string deviceId, string userName = "someone@indice.gr") {
        var tokenResponse = await LoginWithPasswordGrant(userName, password: "xxxxxxx");
        var codeVerifier = GenerateCodeVerifier();
        var challenge = await InitiateDeviceRegistrationUsingBiometric(tokenResponse.AccessToken!, codeVerifier, deviceId);
        var response = await CompleteDeviceRegistrationUsingBiometric(tokenResponse.AccessToken!, codeVerifier, deviceId, challenge);
        return response;
    }

    private async Task<string> InitiateDeviceAuthenticationUsingFingerprint(string codeVerifier, Guid registrationId) {
        var codeChallenge = GenerateCodeChallenge(codeVerifier);
        var data = new Dictionary<string, string> {
            ["client_id"] = CLIENT_ID,
            ["code_challenge"] = codeChallenge,
            ["registration_id"] = registrationId.ToString(),
            ["scope"] = $"{IdentityServerConstants.StandardScopes.OpenId} {IdentityServerConstants.StandardScopes.Phone} scope1"
        };
        var form = new FormUrlEncodedContent(data);
        var response = await _httpClient.PostAsync(DEVICE_AUTHORIZATION_URL, form);
        var responseJson = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode) {
            _output.WriteLine(responseJson);
            throw new HttpRequestException();
        }
        var result = JsonSerializer.Deserialize<TrustedDeviceAuthorizationResultDto>(responseJson)!;
        return result.Challenge;
    }

    private async Task<TokenResponse> LoginWithPasswordGrant(string userName, string password, string? deviceId = null, string? ipAddress = null, bool requestOfflineAccess = false, string clientId = CLIENT_ID) {
        var discoveryDocument = await _httpClient.GetDiscoveryDocumentAsync();
        var scope = $"{IdentityServerConstants.StandardScopes.OpenId} {IdentityServerConstants.StandardScopes.Phone} scope1";
        if (requestOfflineAccess) {
            scope = $"{scope} {IdentityServerConstants.StandardScopes.OfflineAccess}";
        }
        var request = new PasswordTokenRequest {
            Address = discoveryDocument.TokenEndpoint,
            ClientId = clientId,
            ClientSecret = CLIENT_SECRET,
            Scope = scope,
            UserName = userName,
            Password = password
        };
        if (!string.IsNullOrWhiteSpace(deviceId)) {
            request.Parameters.Add("device_id", deviceId);
        }
        if (!string.IsNullOrWhiteSpace(ipAddress)) {
            request.Headers.Add("X-Forwarded-For", ipAddress);
        }
        return await _httpClient.RequestPasswordTokenAsync(request);
    }

    private Task<string> InitiateDeviceRegistrationUsingBiometric(string accessToken, string codeVerifier, string deviceId) => InitiateDeviceRegistration(accessToken, codeVerifier, deviceId, "fingerprint");

    private Task<string> InitiateDeviceRegistrationUsingPin(string accessToken, string codeVerifier, string deviceId) => InitiateDeviceRegistration(accessToken, codeVerifier, deviceId, "pin");

    private async Task<string> InitiateDeviceRegistration(string accessToken, string codeVerifier, string deviceId, string mode) {
        var codeChallenge = GenerateCodeChallenge(codeVerifier);
        var data = new Dictionary<string, string> {
            { "code_challenge", codeChallenge },
            { "device_id", deviceId },
            { "mode", mode },
            { "channel", TotpDeliveryChannel.Viber.ToString() }
        };
        var form = new FormUrlEncodedContent(data);
        _httpClient.SetBearerToken(accessToken);
        var response = await _httpClient.PostAsync(DEVICE_REGISTRATION_INITIATION_URL, form);
        var responseJson = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode) {
            _output.WriteLine(responseJson);
            throw new HttpRequestException();
        }
        var result = JsonSerializer.Deserialize<TrustedDeviceAuthorizationResultDto>(responseJson)!;
        return result.Challenge;
    }

    private Task<HttpResponseMessage> CompleteDeviceRegistrationUsingBiometric(string accessToken, string codeVerifier, string deviceId, string challenge) => CompleteDeviceRegistration(accessToken, codeVerifier, deviceId, challenge, "fingerprint");

    private Task<HttpResponseMessage> CompleteDeviceRegistrationUsingPin(string accessToken, string codeVerifier, string deviceId, string challenge) => CompleteDeviceRegistration(accessToken, codeVerifier, deviceId, challenge, "pin");

    private async Task<HttpResponseMessage> CompleteDeviceRegistration(string accessToken, string codeVerifier, string deviceId, string challenge, string mode) {
        var x509SigningCredentials = GetX509SigningCredentials();
        var signature = SignMessage(challenge, x509SigningCredentials);
        var data = new Dictionary<string, string> {
            ["code"] = challenge,
            ["code_signature"] = signature,
            ["code_verifier"] = codeVerifier,
            ["device_id"] = deviceId,
            ["device_name"] = "George OnePlus 7 Pro",
            ["device_platform"] = $"{DevicePlatform.Android}",
            ["otp"] = "123456"
        };
        if (mode == "fingerprint") {
            data.Add("public_key", RSA_PUBLIC_KEY);
        }
        if (mode == "pin") {
            data.Add("pin", DEVICE_PIN);
        }
        var form = new FormUrlEncodedContent(data);
        _httpClient.SetBearerToken(accessToken);
        return await _httpClient.PostAsync(DEVICE_REGISTRATION_COMPLETE_URL, form);
    }

    private static string GenerateCodeVerifier() => CryptoRandom.CreateUniqueId(32);

    private static string GenerateCodeChallenge(string codeVerifier) {
        string codeChallenge;
        using (var sha256 = SHA256.Create()) {
            var challengeBytes = sha256.ComputeHash(Encoding.UTF8.GetBytes(codeVerifier));
            codeChallenge = Base64UrlEncoder.Encode(challengeBytes);
        }
        return codeChallenge;
    }

    private static X509SigningCredentials GetX509SigningCredentials() {
        var certificate = X509Certificate2.CreateFromPem(CERTIFICATE_PUBLIC_KEY, PRIVATE_KEY);
        var signingCredentials = new X509SigningCredentials(certificate, SecurityAlgorithms.RsaSha256Signature);
        return signingCredentials;
    }

    private static SigningCredentials GetSigningCredentials() {
        var privateKey = Convert.FromBase64String(PRIVATE_KEY);
        using (var rsa = RSA.Create()) {
            rsa.ImportRSAPrivateKey(privateKey, out _);
            var signingCredentials = new SigningCredentials(new RsaSecurityKey(rsa), SecurityAlgorithms.RsaSha256) {
                CryptoProviderFactory = new CryptoProviderFactory {
                    CacheSignatureProviders = false
                }
            };
            return signingCredentials;
        }
    }

    private static string SignMessage(byte[] message, X509SigningCredentials x509SigningCredentials) {
        using var key = x509SigningCredentials.Certificate.GetRSAPrivateKey();
        var signedMessage = Convert.ToBase64String(key?.SignData(message, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1) ?? Array.Empty<byte>());
        return signedMessage;
    }

    private static string SignMessage(string message, X509SigningCredentials x509SigningCredentials) {
        var messageBytes = Encoding.UTF8.GetBytes(message);
        return SignMessage(messageBytes, x509SigningCredentials);
    }

    private static string SignMessage(string message) {
        // Create a UnicodeEncoder to convert between byte array and string.
        var byteConverter = new ASCIIEncoding();
        // Create byte arrays to hold original, encrypted, and decrypted data.
        var originalData = byteConverter.GetBytes(message);
        byte[]? signedData;
        // Create a new instance of the RSACryptoServiceProvider class and automatically create a new key-pair.
        using (var rsaCryptoServiceProvider = new RSACryptoServiceProvider()) {
            rsaCryptoServiceProvider.ImportRSAPrivateKey(Convert.FromBase64String(PRIVATE_KEY.Replace("-----BEGIN RSA PRIVATE KEY-----", string.Empty).Replace("-----END RSA PRIVATE KEY-----", string.Empty)), out _);
            // Export the key information to an RSAParameters object. You must pass true to export the private key for signing. However, you do not need to export the private key for verification.
            var rsaParameters = rsaCryptoServiceProvider.ExportParameters(true);
            // Hash and sign the data.
            signedData = HashAndSignBytes(originalData, rsaParameters, HashAlgorithmName.SHA256);
            return Convert.ToBase64String(signedData!);
        }
    }

    private static byte[]? HashAndSignBytes(byte[] dataToSign, RSAParameters rsaParameters, HashAlgorithmName hashAlgorithm) {
        // Create a new instance of RSACryptoServiceProvider using the key from RSAParameters.  
        using (var rsaCryptoServiceProvider = new RSACryptoServiceProvider()) {
            try {
                rsaCryptoServiceProvider.ImportParameters(rsaParameters);
                // Hash and sign the data. Pass a new instance of SHA1CryptoServiceProvider to specify the use of SHA1 for hashing.
                return rsaCryptoServiceProvider.SignData(dataToSign, hashAlgorithm, RSASignaturePadding.Pkcs1);
            } catch (CryptographicException) {
                return null;
            } finally {
                // Set the key container to be cleared when RSA is garbage collected.
                rsaCryptoServiceProvider.PersistKeyInCsp = false;
            }
        }
    }
    #endregion

    #region IdentityServer Configuration
    private static List<Client> GetClients() => new() {
        new Client {
            ClientId = CLIENT_ID,
            ClientName = "Public/Private key client",
            AccessTokenType = AccessTokenType.Jwt,
            AllowAccessTokensViaBrowser = false,
            AllowedGrantTypes = {
                CustomGrantTypes.DeviceAuthentication,
                GrantType.ClientCredentials,
                GrantType.ResourceOwnerPassword,
                CustomGrantTypes.Mfa,
                CustomGrantTypes.Delegation,
                TotpConstants.GrantType.Totp
            },
            ClientSecrets = {
                new Secret(CLIENT_SECRET.ToSha256())
            },
            AllowedScopes = {
                IdentityServerConstants.StandardScopes.OpenId,
                IdentityServerConstants.StandardScopes.Phone,
                "scope1"
            },
            RequireConsent = false,
            RequirePkce = false,
            RequireClientSecret = true,
            AllowOfflineAccess = true,
            AlwaysSendClientClaims = true,
            Claims = {
                new ClientClaim(BasicClaimTypes.TrustedDevice, "true", ClaimValueTypes.Boolean),
                new ClientClaim(BasicClaimTypes.MobileClient, "true", ClaimValueTypes.Boolean)
            }
        },
        new Client {
            ClientId = "ppk-client-update-claims",
            ClientName = "Public/Private key client (updates access token claims on refresh)",
            AccessTokenType = AccessTokenType.Jwt,
            AllowAccessTokensViaBrowser = false,
            AllowedGrantTypes = {
                GrantType.ResourceOwnerPassword
            },
            ClientSecrets = {
                new Secret(CLIENT_SECRET.ToSha256())
            },
            AllowedScopes = {
                IdentityServerConstants.StandardScopes.OpenId,
                IdentityServerConstants.StandardScopes.Phone,
                "scope1"
            },
            RequireConsent = false,
            RequirePkce = false,
            RequireClientSecret = true,
            AllowOfflineAccess = true,
            AlwaysSendClientClaims = true,
            Claims = {
                new ClientClaim(BasicClaimTypes.TrustedDevice, "true", ClaimValueTypes.Boolean),
                new ClientClaim(BasicClaimTypes.MobileClient, "true", ClaimValueTypes.Boolean)
            },
            UpdateAccessTokenClaimsOnRefresh = true
        }
    };

    private static List<IdentityResource> GetIdentityResources() => new() {
        new IdentityResources.OpenId(),
        new IdentityResources.Phone(),
        new IdentityResources.Email(),
        new IdentityResources.Profile(),
        new IdentityResources.Address()
    };

    private static List<ApiScope> GetApiScopes() => new() {
        new ApiScope(name: "scope1", displayName: "Scope No. 1", userClaims: new string[] {
            JwtClaimTypes.Email,
            JwtClaimTypes.EmailVerified,
            JwtClaimTypes.FamilyName,
            JwtClaimTypes.GivenName,
            JwtClaimTypes.PhoneNumber,
            JwtClaimTypes.PhoneNumberVerified,
            JwtClaimTypes.Subject
        }),
        new ApiScope(name: "scope2", displayName: "Scope No. 2", userClaims: new string[] {
            JwtClaimTypes.Email,
            JwtClaimTypes.PhoneNumber,
            JwtClaimTypes.Subject
        })
    };

    private static List<ApiResource> GetApiResources() => new() {
        new ApiResource(name: "api1", displayName: "API No. 1") {
            Scopes = { "scope1", "scope2" }
        }
    };
    #endregion

    #region Helper Classes
    public class TrustedDeviceCompleteRegistrationResultDto
    {
        public string DeviceId { get; set; } = null!;
        [JsonPropertyName("registrationId")]
        public Guid RegistrationId { get; set; }
    }
    
    private sealed class CompositeEventSink(IEventSink inner, List<Event> captured) : IEventSink
    {
        public async Task PersistAsync(Event @event) {
            captured.Add(@event);
            await inner.PersistAsync(@event);
        }
    }
    #endregion
}
