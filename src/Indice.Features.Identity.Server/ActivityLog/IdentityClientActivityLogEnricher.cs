using System.Security.Claims;
#if NET9_0_OR_GREATER
using Duende.IdentityServer.Services;
using Duende.IdentityServer.Stores;
#else
using IdentityServer4.Services;
using IdentityServer4.Stores;
#endif
using Indice.Extensions;
using Indice.Features.ActivityLogs;
using Indice.Features.ActivityLogs.Models;
using Indice.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Indice.Features.Identity.Server.ActivityLog;

internal sealed class IdentityClientActivityLogEnricher(
    IHttpContextAccessor httpContextAccessor,
    IIdentityServerInteractionService interaction,
    IClientStore clientStore,
    IAuthenticationSchemeProvider schemeProvider) : IActivityLogEntryEnricher
{
    public int Order => 4;
    public ActivityLogEnricherRunType RunType => ActivityLogEnricherRunType.Synchronous;

    public async ValueTask EnrichAsync(ActivityLogEntry logEntry) {
        var context = httpContextAccessor.HttpContext;
        if (context is null) {
            return;
        }

        if (string.IsNullOrWhiteSpace(logEntry.ApplicationId)) {
            logEntry.ApplicationId = context.User.FindFirstValue(BasicClaimTypes.ClientId);
        }
        if (string.IsNullOrWhiteSpace(logEntry.ApplicationId) &&
            context.Request.Headers.ContainsKey("Authorization") &&
            await schemeProvider.GetSchemeAsync(IdentityEndpoints.AuthenticationScheme) is not null) {
            var authentication = await context.AuthenticateAsync(IdentityEndpoints.AuthenticationScheme);
            if (authentication.Succeeded) {
                logEntry.ApplicationId = authentication.Principal?.FindFirstValue(BasicClaimTypes.ClientId);
            }
        }
        if (string.IsNullOrWhiteSpace(logEntry.ApplicationId) && context.GetEndpoint()?.Metadata.GetMetadata<PageActionDescriptor>() is not null) {
            var returnUrl = context.Request.Query["returnUrl"].ToString();
            if (string.IsNullOrWhiteSpace(returnUrl) && context.Features.Get<IFormFeature>()?.Form is { } form) {
                returnUrl = form["Input.ReturnUrl"].ToString();
                if (string.IsNullOrWhiteSpace(returnUrl)) {
                    returnUrl = form["returnUrl"].ToString();
                }
            }
            if (!string.IsNullOrWhiteSpace(returnUrl)) {
                var authorization = await interaction.GetAuthorizationContextAsync(returnUrl);
                if (authorization?.Client is { } client) {
                    logEntry.ApplicationId = client.ClientId;
                    logEntry.ApplicationName ??= client.ClientName?.Truncate(128);
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(logEntry.ApplicationId) && string.IsNullOrWhiteSpace(logEntry.ApplicationName)) {
            var client = await clientStore.FindClientByIdAsync(logEntry.ApplicationId);
            logEntry.ApplicationName = client?.ClientName?.Truncate(128);
        }
    }
}
