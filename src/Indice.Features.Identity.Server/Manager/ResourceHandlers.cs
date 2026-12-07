using Duende.IdentityModel;
#if NET9_0_OR_GREATER
using Duende.IdentityServer;
using Duende.IdentityServer.EntityFramework.Entities;
#else
using IdentityServer4;
using IdentityServer4.EntityFramework.Entities;
#endif
using Indice.Events;
using Indice.Features.Identity.Core;
using Indice.Features.Identity.Core.Data;
using Indice.Features.Identity.Core.Events;
using Indice.Features.Identity.Server.Manager.Models;
using Indice.Types;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Indice.Features.Identity.Server.Manager;

internal static class ResourceHandlers
{
    internal static async Task<Ok<ResultSet<IdentityResourceInfo>>> GetIdentityResources(
        ExtendedConfigurationDbContext configurationDbContext,
        [AsParameters] ListOptions options) {
        var query = configurationDbContext.IdentityResources.AsNoTracking();
        if (!string.IsNullOrEmpty(options.Search)) {
            var searchTerm = options.Search.ToLower();
            query = query.Where(x => x.Name.ToLower().Contains(searchTerm) || x.Description.Contains(searchTerm));
        }
        var resources = await query.Select(resource => new IdentityResourceInfo {
            Id = resource.Id,
            Name = resource.Name,
            DisplayName = resource.DisplayName,
            Description = resource.Description,
            Enabled = resource.Enabled,
            Required = resource.Required,
            Emphasize = resource.Emphasize,
            NonEditable = resource.NonEditable,
            ShowInDiscoveryDocument = resource.ShowInDiscoveryDocument,
            AllowedClaims = resource.UserClaims.Select(claim => claim.Type)
        })
        .ToResultSetAsync(options);
        return TypedResults.Ok(resources);
    }

    internal static async Task<Results<Ok<IdentityResourceInfo>, NotFound>> GetIdentityResource(
        ExtendedConfigurationDbContext configurationDbContext,
        int resourceId) {
        var resource = await configurationDbContext.IdentityResources.Include(x => x.UserClaims).AsNoTracking().SingleOrDefaultAsync(x => x.Id == resourceId);
        if (resource == null) {
            return TypedResults.NotFound();
        }
        return TypedResults.Ok(new IdentityResourceInfo {
            Id = resource.Id,
            Name = resource.Name,
            DisplayName = resource.DisplayName,
            Description = resource.Description,
            Enabled = resource.Enabled,
            Required = resource.Required,
            Emphasize = resource.Emphasize,
            NonEditable = resource.NonEditable,
            ShowInDiscoveryDocument = resource.ShowInDiscoveryDocument,
            AllowedClaims = resource.UserClaims.Select(x => x.Type)
        });
    }

    internal static async Task<CreatedAtRoute<IdentityResourceInfo>> CreateIdentityResource(
        ExtendedConfigurationDbContext configurationDbContext,
        CreateResourceRequest request, IPlatformEventService platformEvents) {
        var resource = new IdentityResource {
            Name = request.Name.Trim(),
            DisplayName = request.DisplayName,
            Description = request.Description,
            Enabled = true,
            ShowInDiscoveryDocument = true,
            UserClaims = request.UserClaims.Select(x => new IdentityResourceClaim {
                Type = x
            })
            .ToList()
        };
        configurationDbContext.IdentityResources.Add(resource);
        await configurationDbContext.SaveChangesAsync();
        await platformEvents.Publish(new IdentityResourceCreatedEvent(resource.Id.ToString()));
        return TypedResults.CreatedAtRoute(new IdentityResourceInfo {
            Id = resource.Id,
            Name = resource.Name,
            DisplayName = resource.DisplayName,
            Description = resource.Description,
            Enabled = resource.Enabled,
            Required = resource.Required,
            Emphasize = resource.Emphasize,
            NonEditable = resource.NonEditable,
            ShowInDiscoveryDocument = resource.ShowInDiscoveryDocument,
            AllowedClaims = resource.UserClaims.Select(x => x.Type)
        }, nameof(GetIdentityResource), new { resourceId = resource.Id });
    }

    internal static async Task<Results<NoContent, NotFound>> UpdateIdentityResource(
        ExtendedConfigurationDbContext configurationDbContext,
        int resourceId, UpdateIdentityResourceRequest request, IPlatformEventService platformEvents) {
        var resource = await configurationDbContext.IdentityResources.SingleOrDefaultAsync(x => x.Id == resourceId);
        if (resource == null) {
            return TypedResults.NotFound();
        }
        resource.DisplayName = request.DisplayName;
        resource.Description = request.Description;
        resource.Enabled = request.Enabled;
        resource.Emphasize = request.Emphasize;
        resource.Required = request.Required;
        resource.ShowInDiscoveryDocument = request.ShowInDiscoveryDocument;
        await configurationDbContext.SaveChangesAsync();
        await platformEvents.Publish(new IdentityResourceUpdatedEvent(resourceId.ToString()));
        return TypedResults.NoContent();
    }

    internal static async Task<Results<NoContent, NotFound, ValidationProblem>> AddIdentityResourceClaims(
        ExtendedConfigurationDbContext configurationDbContext,
        int resourceId, string[] claims, IPlatformEventService platformEvents) {
        var resource = await configurationDbContext.IdentityResources.SingleOrDefaultAsync(x => x.Id == resourceId);
        if (resource == null) {
            return TypedResults.NotFound();
        }
        if (!(claims?.Length > 0)) {
            return TypedResults.ValidationProblem(ValidationErrors.AddError("claims", "A claims list is required"));
        }
        resource.UserClaims =
        [
            .. claims.Select(x => new IdentityResourceClaim {
                IdentityResourceId = resourceId,
                Type = x
            }),
        ];
        await configurationDbContext.SaveChangesAsync();
        await platformEvents.Publish(new IdentityResourceClaimAddedEvent(resourceId.ToString()));
        return TypedResults.NoContent();
    }

    internal static async Task<Results<NoContent, NotFound>> DeleteIdentityResourceClaim(
        ExtendedConfigurationDbContext configurationDbContext,
        int resourceId, string claim, IPlatformEventService platformEvents) {
        var resource = await configurationDbContext.IdentityResources.Include(x => x.UserClaims).SingleOrDefaultAsync(x => x.Id == resourceId);
        if (resource == null) {
            return TypedResults.NotFound();
        }
        resource.UserClaims ??= [];
        if (!resource.UserClaims.Any(x => x.Type == claim)) {
            return TypedResults.NotFound();
        }
        resource.UserClaims.RemoveAll(x => x.Type == claim);
        await configurationDbContext.SaveChangesAsync();
        await platformEvents.Publish(new IdentityResourceClaimDeletedEvent(resourceId.ToString()));
        return TypedResults.NoContent();
    }

    internal static async Task<Results<NoContent, NotFound, ValidationProblem>> DeleteIdentityResource(
        ExtendedConfigurationDbContext configurationDbContext,
        int resourceId,
        IPlatformEventService platformEvents
    ) {
        var resource = await configurationDbContext.IdentityResources.SingleOrDefaultAsync(x => x.Id == resourceId);
        if (resource == null) {
            return TypedResults.NotFound();
        }
        if (resource.NonEditable) {
            return TypedResults.ValidationProblem(ValidationErrors.AddError(nameof(resourceId).ToLower(), "Cannot delete a reserved identity resource."));
        }
        configurationDbContext.IdentityResources.Remove(resource);
        await configurationDbContext.SaveChangesAsync();
        await platformEvents.Publish(new IdentityResourceDeletedEvent(resourceId.ToString()));
        return TypedResults.NoContent();
    }

    internal static async Task<Ok<ResultSet<ApiResourceInfo>>> GetApiResources(
        ExtendedConfigurationDbContext configurationDbContext,
        [AsParameters] ListOptions options
    ) {
        var query = configurationDbContext.ApiResources.AsNoTracking();
        if (!string.IsNullOrEmpty(options.Search)) {
            var searchTerm = options.Search.ToLower();
            query = query.Where(x => x.Name.ToLower().Contains(searchTerm) || x.Description.ToLower().Contains(searchTerm));
        }
        var resources = await query.Select(x => new ApiResourceInfo {
            Id = x.Id,
            Name = x.Name,
            DisplayName = x.DisplayName,
            Description = x.Description,
            Enabled = x.Enabled,
            NonEditable = x.NonEditable,
            AllowedClaims = x.UserClaims.Select(x => x.Type)
        })
        .ToResultSetAsync(options);
        return TypedResults.Ok(resources);
    }

    internal static async Task<Ok<ResultSet<ApiScopeInfo>>> GetApiScopes(
        ExtendedConfigurationDbContext configurationDbContext,
        [AsParameters] ListOptions options
    ) {
        var query = configurationDbContext.ApiScopes.Include(x => x.Properties).AsNoTracking();
        if (!string.IsNullOrEmpty(options.Search)) {
            var searchTerm = options.Search.ToLower();
            query = query.Where(x => x.Name.ToLower().Contains(searchTerm) || x.Description.ToLower().Contains(searchTerm));
        }
        var scopes = await query.Select(apiScope => new ApiScopeInfo {
            Id = apiScope.Id,
            Name = apiScope.Name,
            Description = apiScope.Description,
            DisplayName = apiScope.DisplayName,
            Emphasize = apiScope.Emphasize,
#if NET9_0_OR_GREATER
            NonEditable = apiScope.NonEditable,
#else
            NonEditable = false,
#endif
            UserClaims = apiScope.UserClaims.Select(apiScopeClaim => apiScopeClaim.Type),
            ShowInDiscoveryDocument = apiScope.ShowInDiscoveryDocument,
            Translations = TranslationDictionary<ApiScopeTranslation>.FromJson(apiScope.Properties.Any(x => x.Key == ClientPropertyKeys.Translation)
                ? apiScope.Properties.Single(x => x.Key == ClientPropertyKeys.Translation).Value
                : string.Empty
            )
        })
        .ToResultSetAsync(options);
        return TypedResults.Ok(scopes);
    }

    internal static async Task<Results<Ok<ApiScopeInfo>, ValidationProblem>> CreateApiScope(
        ExtendedConfigurationDbContext configurationDbContext,
        CreateApiScopeRequest request,
        IPlatformEventService platformEvents
    ) {
        if (string.IsNullOrWhiteSpace(request.Name)) {
            return TypedResults.ValidationProblem(ValidationErrors.AddError(nameof(request.Name).ToLower(), "Name is required"));
        }
        var scope = request.Name.Trim();
        var apiScope = await configurationDbContext.ApiScopes.AsNoTracking().SingleOrDefaultAsync(apiScope => apiScope.Name == scope);
        if (apiScope != null) {
            return TypedResults.ValidationProblem(ValidationErrors.AddError(nameof(request.Name).ToLower(), $"There is already an API scope with name: {apiScope.Name}."));
        }
        var apiScopeToAdd = new ApiScope {
            Name = request.Name.Trim(),
            DisplayName = request.DisplayName,
            Description = request.Description,
            Enabled = true,
            Emphasize = request.Emphasize,
            ShowInDiscoveryDocument = request.ShowInDiscoveryDocument,
            Required = request.Required,
            UserClaims = request.UserClaims.Select(claim => new ApiScopeClaim { Type = claim }).ToList(),
            Properties = new List<ApiScopeProperty>()
        };
        if (request.Translations.Any()) {
            AddTranslationsToApiScope(apiScopeToAdd, request.Translations.ToJson());
        }
        configurationDbContext.ApiScopes.Add(apiScopeToAdd);
        await configurationDbContext.SaveChangesAsync();
        await platformEvents.Publish(new ApiScopeCreatedEvent(apiScopeToAdd.Name));
        return TypedResults.Ok(new ApiScopeInfo {
            Id = apiScopeToAdd.Id,
            Name = apiScopeToAdd.Name,
            DisplayName = apiScopeToAdd.DisplayName,
            Description = apiScopeToAdd.Description,
            UserClaims = apiScopeToAdd.UserClaims.Select(x => x.Type),
            Emphasize = apiScopeToAdd.Emphasize,
            ShowInDiscoveryDocument = apiScopeToAdd.ShowInDiscoveryDocument,
            Translations = TranslationDictionary<ApiScopeTranslation>.FromJson(apiScopeToAdd.Properties.Any(x => x.Key == ClientPropertyKeys.Translation)
                ? apiScopeToAdd.Properties.Single(x => x.Key == ClientPropertyKeys.Translation).Value
                : string.Empty
            )
        });
    }

    internal static async Task<Results<NoContent, NotFound, ValidationProblem>> DeleteApiScope(
        ExtendedConfigurationDbContext configurationDbContext,
        string scopeName,
        IPlatformEventService platformEvents
    ) {
        if (string.IsNullOrWhiteSpace(scopeName)) {
            return TypedResults.ValidationProblem(ValidationErrors.AddError(nameof(scopeName).ToLower(), "Name is required"));
        }
        scopeName = scopeName.Trim();
        var apiScope = await configurationDbContext.ApiScopes.AsNoTracking().SingleOrDefaultAsync(apiScope => apiScope.Name == scopeName);
        if (apiScope == null) {
            return TypedResults.NotFound();
        }
#if NET9_0_OR_GREATER
        if (apiScope.NonEditable) {
            return TypedResults.ValidationProblem(ValidationErrors.AddError(nameof(scopeName).ToLower(), "Cannot delete a reserved API scope."));
        }
#endif
        var isInUse = await configurationDbContext.ApiResources.AnyAsync(x => x.Scopes.Any(s => s.Scope == scopeName));
        if (isInUse) {
            return TypedResults.ValidationProblem(ValidationErrors.AddError(nameof(scopeName).ToLower(), "Cannot delete API scope as it is in use."));
        }

        configurationDbContext.ApiScopes.Remove(apiScope);
        await configurationDbContext.SaveChangesAsync();
        await platformEvents.Publish(new ApiScopeDeletedEvent(scopeName));
        return TypedResults.NoContent();
    }

    internal static async Task<Results<NoContent, ValidationProblem, NotFound>> UpdateApiScope(
        ExtendedConfigurationDbContext configurationDbContext,
        string scopeName,
        UpdateApiScopeRequest request,
        IPlatformEventService platformEvents
    ) {
        if (string.IsNullOrWhiteSpace(scopeName)) {
            return TypedResults.ValidationProblem(ValidationErrors.AddError(nameof(scopeName).ToLower(), "ScopeName is required"));
        }
        scopeName = scopeName.Trim();
        var apiScope = await configurationDbContext.ApiScopes.Include(x => x.Properties).Where(x => x.Name == scopeName).SingleOrDefaultAsync();
        if (apiScope is null) {
            return TypedResults.NotFound();
        }
        apiScope.DisplayName = request.DisplayName;
        apiScope.Description = request.Description;
        apiScope.Required = request.Required;
        apiScope.ShowInDiscoveryDocument = request.ShowInDiscoveryDocument;
        apiScope.Emphasize = request.Emphasize;
        var apiScopeTranslations = apiScope.Properties?.SingleOrDefault(x => x.Key == ClientPropertyKeys.Translation);
        if (apiScopeTranslations == null) {
            AddTranslationsToApiScope(apiScope, request.Translations.ToJson());
        } else {
            apiScopeTranslations.Value = request.Translations.ToJson() ?? string.Empty;
        }
        await configurationDbContext.SaveChangesAsync();
        await platformEvents.Publish(new ApiScopeUpdatedEvent(scopeName));
        return TypedResults.NoContent();
    }
    internal static async Task<Results<NoContent, NotFound, ValidationProblem>> AddApiScopeClaims(
        ExtendedConfigurationDbContext configurationDbContext,
        string scopeName,
        string[] claims,
        IPlatformEventService platformEvents
    ) {
        if (string.IsNullOrWhiteSpace(scopeName)) {
            return TypedResults.ValidationProblem(ValidationErrors.AddError(nameof(scopeName).ToLower(), "ScopeName is required"));
        }
        scopeName = scopeName.Trim();
        var apiScope = await configurationDbContext.ApiScopes.Include(x => x.UserClaims).SingleOrDefaultAsync(x => x.Name == scopeName);
        if (apiScope == null) {
            return TypedResults.NotFound();
        }
        if (claims is not [_, ..]) {
            return TypedResults.ValidationProblem(ValidationErrors.AddError("claims", "A claims list is required"));
        }
        apiScope.UserClaims =
        [
            .. claims.Select(x => new ApiScopeClaim {
                ScopeId = apiScope.Id,
                Type = x
            }),
        ];
        await configurationDbContext.SaveChangesAsync();
        await platformEvents.Publish(new ApiScopeClaimAddedEvent(scopeName));
        return TypedResults.NoContent();
    }

    internal static async Task<Results<NoContent, NotFound, ValidationProblem>> DeleteApiScopeClaim(
        ExtendedConfigurationDbContext configurationDbContext,
        string scopeName,
        string claim,
        IPlatformEventService platformEvents
    ) {
        if (string.IsNullOrWhiteSpace(scopeName)) {
            return TypedResults.ValidationProblem(ValidationErrors.AddError(nameof(scopeName).ToLower(), "ScopeName is required"));
        }
        if (string.IsNullOrWhiteSpace(claim)) {
            return TypedResults.ValidationProblem(ValidationErrors.AddError(nameof(claim).ToLower(), "Claim is required"));
        }
        scopeName = scopeName.Trim();
        claim = claim.Trim();
        var apiScope = await configurationDbContext.ApiScopes.Include(x => x.UserClaims).SingleOrDefaultAsync(x => x.Name == scopeName);
        if (apiScope == null) {
            return TypedResults.NotFound();
        }
        apiScope.UserClaims ??= [];
        if (!apiScope.UserClaims.Any(x => x.Type == claim)) {
            return TypedResults.NotFound();
        }
        apiScope.UserClaims.RemoveAll(x => x.Type == claim);
        await configurationDbContext.SaveChangesAsync();
        await platformEvents.Publish(new ApiScopeClaimDeletedEvent(scopeName));
        return TypedResults.NoContent();
    }

    internal static async Task<Results<Ok<ApiResourceInfo>, NotFound>> GetApiResource(
        ExtendedConfigurationDbContext configurationDbContext,
        int resourceId
    ) {
        var apiResource = await configurationDbContext.ApiResources
            .AsNoTracking()
            .Include(x => x.Properties)
            .Include(x => x.Scopes)
            .Select(x => new ApiResourceInfo {
                Id = x.Id,
                Name = x.Name,
                DisplayName = x.DisplayName,
                Description = x.Description,
                Enabled = x.Enabled,
                NonEditable = x.NonEditable,
                AllowedClaims = x.UserClaims.Select(x => x.Type),
                Scopes = x.Scopes.Any() ? x.Scopes.Join(
                    configurationDbContext.ApiScopes.Include(y => y.Properties),
                    apiResourceScope => apiResourceScope.Scope,
                    apiScope => apiScope.Name,
                    (apiResourceScope, apiScope) => new {
                        ApiResourceScope = apiResourceScope,
                        ApiScope = apiScope
                    }
                )
                .Select(result => new ApiScopeInfo {
                    Id = result.ApiResourceScope.Id,
                    Name = result.ApiScope.Name,
                    Description = result.ApiScope.Description,
                    DisplayName = result.ApiScope.DisplayName,
                    Emphasize = result.ApiScope.Emphasize,
#if NET9_0_OR_GREATER
                    NonEditable = result.ApiScope.NonEditable,
#else
                    NonEditable = false,
#endif
                    UserClaims = result.ApiScope.UserClaims.Select(apiScopeClaim => apiScopeClaim.Type),
                    ShowInDiscoveryDocument = result.ApiScope.ShowInDiscoveryDocument,
                    Translations = TranslationDictionary<ApiScopeTranslation>.FromJson(result.ApiScope.Properties.Any(x => x.Key == ClientPropertyKeys.Translation)
                        ? result.ApiScope.Properties.Single(x => x.Key == ClientPropertyKeys.Translation).Value
                        : string.Empty
                    )
                }) : default,
                Secrets = x.Secrets.Any() ? x.Secrets.Select(x => new ApiSecretInfo {
                    Id = x.Id,
                    Type = x.Type,
                    Value = "*****",
                    Description = x.Description,
                    Expiration = x.Expiration
                }) : default
            })
            .SingleOrDefaultAsync(x => x.Id == resourceId);
        if (apiResource == null) {
            return TypedResults.NotFound();
        }
        return TypedResults.Ok(apiResource);
    }

    internal static async Task<CreatedAtRoute<ApiResourceInfo>> CreateApiResource(
        ExtendedConfigurationDbContext configurationDbContext,
        CreateResourceRequest request,
        IPlatformEventService platformEvents
    ) {
        var apiResource = new ApiResource {
            Name = request.Name,
            DisplayName = request.DisplayName,
            Description = request.Description,
            Enabled = true,
            ShowInDiscoveryDocument = true,
            AllowedAccessTokenSigningAlgorithms = request.AllowedAccessTokenSigningAlgorithms,
            UserClaims = request.UserClaims.Select(claim => new ApiResourceClaim { Type = claim }).ToList(),
            Scopes = [new () { Scope = request.Name }]
        };
        configurationDbContext.ApiResources.Add(apiResource);
        var apiScope = new ApiScope {
            Name = request.Name,
            DisplayName = request.DisplayName,
            Description = request.Description,
            Enabled = true,
            ShowInDiscoveryDocument = true,
            UserClaims = request.UserClaims.Select(claim => new ApiScopeClaim { Type = claim }).ToList()
        };
        configurationDbContext.ApiScopes.Add(apiScope);
        await configurationDbContext.SaveChangesAsync();
        await platformEvents.Publish(new ApiResourceCreatedEvent(apiResource.Id.ToString()));
        return TypedResults.CreatedAtRoute(new ApiResourceInfo {
            Id = apiResource.Id,
            Name = apiResource.Name,
            DisplayName = apiResource.DisplayName,
            Description = apiResource.Description,
            Enabled = apiResource.Enabled,
            NonEditable = apiResource.NonEditable,
            AllowedClaims = apiResource.UserClaims.Select(x => x.Type),
            Scopes = apiResource.Scopes.Select(x => new ApiScopeInfo {
                Id = apiScope.Id,
                Name = apiScope.Name,
                DisplayName = apiScope.DisplayName,
                Description = apiScope.Description,
                ShowInDiscoveryDocument = apiScope.ShowInDiscoveryDocument,
                Emphasize = apiScope.Emphasize,
                UserClaims = apiScope.UserClaims.Select(x => x.Type)
            })
        }, nameof(GetApiResource), new { resourceId = apiResource.Id });
    }

    internal static async Task<Results<NoContent, NotFound>> UpdateApiResource(
        ExtendedConfigurationDbContext configurationDbContext,
        int resourceId, 
        UpdateApiResourceRequest request,
        IPlatformEventService platformEvents
    ) {
        var resource = await configurationDbContext.ApiResources.SingleOrDefaultAsync(x => x.Id == resourceId);
        if (resource == null) {
            return TypedResults.NotFound();
        }
        resource.DisplayName = request.DisplayName;
        resource.Description = request.Description;
        resource.Enabled = request.Enabled;
        await configurationDbContext.SaveChangesAsync();
        await platformEvents.Publish(new ApiResourceUpdatedEvent(resourceId.ToString()));
        return TypedResults.NoContent();
    }

    internal static async Task<Results<Ok<SecretInfo>, NotFound>> AddApiResourceSecret(
        ExtendedConfigurationDbContext configurationDbContext,
        int resourceId, 
        CreateSecretRequest request,
        IPlatformEventService platformEvents
    ) {
        var resource = await configurationDbContext.ApiResources.SingleOrDefaultAsync(x => x.Id == resourceId);
        if (resource == null) {
            return TypedResults.NotFound();
        }
        var secretToAdd = new ApiResourceSecret {
            Description = request.Description,
            Value = request.Value!.ToSha256(),
            Expiration = request.Expiration,
            Type = IdentityServerConstants.SecretTypes.SharedSecret
        };
        resource.Secrets = [secretToAdd];
        await configurationDbContext.SaveChangesAsync();
        await platformEvents.Publish(new ApiResourceSecretAddedEvent(resourceId.ToString()));
        return TypedResults.Ok(new SecretInfo {
            Id = secretToAdd.Id,
            Description = secretToAdd.Description,
            Expiration = secretToAdd.Expiration,
            Type = secretToAdd.Type,
            Value = "*****"
        });
    }

    internal static async Task<Results<NoContent, NotFound>> DeleteApiResourceSecret(
        ExtendedConfigurationDbContext configurationDbContext,
        int resourceId, 
        int secretId,
        IPlatformEventService platformEvents
    ) {
        var resource = await configurationDbContext.ApiResources.Include(x => x.Secrets).SingleOrDefaultAsync(x => x.Id == resourceId);
        if (resource == null) {
            return TypedResults.NotFound();
        }
        resource.Secrets ??= [];
        var secretToRemove = resource.Secrets.SingleOrDefault(x => x.Id == secretId);
        if (secretToRemove == null) {
            return TypedResults.NotFound();
        }
        resource.Secrets.Remove(secretToRemove);
        await configurationDbContext.SaveChangesAsync();
        await platformEvents.Publish(new ApiResourceSecretDeletedEvent(resourceId.ToString()));
        return TypedResults.NoContent();
    }

    internal static async Task<Results<NoContent, NotFound, ValidationProblem>> AddApiResourceClaims(
        ExtendedConfigurationDbContext configurationDbContext,
        int resourceId,
        string[] claims,
        IPlatformEventService platformEvents
    ) {
        var resource = await configurationDbContext.ApiResources.SingleOrDefaultAsync(x => x.Id == resourceId);
        if (resource == null) {
            return TypedResults.NotFound();
        }
        if (claims is not [_, ..]) {
            return TypedResults.ValidationProblem(ValidationErrors.AddError("claims", "A claims list is required"));
        }
        resource.UserClaims =
        [
            .. claims.Select(x => new ApiResourceClaim {
                ApiResourceId = resourceId,
                Type = x
            }),
        ];
        await configurationDbContext.SaveChangesAsync();
        await platformEvents.Publish(new ApiResourceClaimAddedEvent(resourceId.ToString()));
        return TypedResults.NoContent();
    }

    internal static async Task<Results<NoContent, NotFound>> DeleteApiResourceClaim(
        ExtendedConfigurationDbContext configurationDbContext,
        int resourceId,
        string claim,
        IPlatformEventService platformEvents
    ) {
        var resource = await configurationDbContext.ApiResources.Include(x => x.UserClaims).SingleOrDefaultAsync(x => x.Id == resourceId);
        if (resource == null) {
            return TypedResults.NotFound();
        }
        resource.UserClaims ??= [];
        if (!resource.UserClaims.Any(x => x.Type == claim)) {
            return TypedResults.NotFound();
        }
        resource.UserClaims.RemoveAll(x => x.Type == claim);
        await configurationDbContext.SaveChangesAsync();
        await platformEvents.Publish(new ApiResourceClaimDeletedEvent(resourceId.ToString()));
        return TypedResults.NoContent();
    }

    internal static async Task<Results<Ok<ApiScopeInfo>, NotFound, ValidationProblem>> AddApiResourceScope(
        ExtendedConfigurationDbContext configurationDbContext,
        int resourceId,
        CreateApiScopeRequest request,
        IPlatformEventService platformEvents
    ) {
        var resource = await configurationDbContext.ApiResources.Include(x => x.Scopes).SingleOrDefaultAsync(x => x.Id == resourceId);
        if (resource == null) {
            return TypedResults.NotFound();
        }
        if (string.IsNullOrWhiteSpace(request.Name)) {
            return TypedResults.ValidationProblem(ValidationErrors.AddError(nameof(request.Name).ToLower(), "Name is required"));
        }
        var scope = request.Name.Trim();
        var apiResourceScopeExists = resource.Scopes.Any(x => x.Scope == scope);
        if (apiResourceScopeExists) {
            return TypedResults.ValidationProblem(ValidationErrors.AddError(nameof(request.Name).ToLower(), $"There is already an API scope with name: {scope} associated with this resource."));
        }
        var apiScope = await configurationDbContext.ApiScopes
                                                   .Include(x => x.UserClaims)
                                                   .Include(x => x.Properties)
                                                   .AsNoTracking()
                                                   .SingleOrDefaultAsync(apiScope => apiScope.Name == scope);

        if (apiScope == null) {
            apiScope = new ApiScope {
                Name = scope,
                DisplayName = request.DisplayName,
                Description = request.Description,
                Enabled = true,
                Emphasize = request.Emphasize,
                ShowInDiscoveryDocument = request.ShowInDiscoveryDocument,
                Required = request.Required,
                UserClaims = request.UserClaims.Select(claim => new ApiScopeClaim { Type = claim }).ToList(),
                Properties = new List<ApiScopeProperty>()
            };
            if (request.Translations.Any()) {
                AddTranslationsToApiScope(apiScope, request.Translations.ToJson());
            }
            configurationDbContext.ApiScopes.Add(apiScope);
        }
        var apiResourceScope = new ApiResourceScope {
            Scope = scope,
            ApiResourceId = resource.Id
        };
        resource.Scopes.Add(apiResourceScope);

        await configurationDbContext.SaveChangesAsync();
        await platformEvents.Publish(new ApiResourceScopeAddedEvent(resourceId.ToString()));
        return TypedResults.Ok(new ApiScopeInfo {
            Id = apiResourceScope.Id,
            Name = apiScope.Name,
            DisplayName = apiScope.DisplayName,
            Description = apiScope.Description,
            UserClaims = apiScope.UserClaims.Select(x => x.Type),
            Emphasize = apiScope.Emphasize,
            ShowInDiscoveryDocument = apiScope.ShowInDiscoveryDocument,
            Translations = TranslationDictionary<ApiScopeTranslation>.FromJson(apiScope.Properties.Any(x => x.Key == ClientPropertyKeys.Translation)
                ? apiScope.Properties.Single(x => x.Key == ClientPropertyKeys.Translation).Value
                : string.Empty
            )
        });
    }

    internal static async Task<Results<NoContent, NotFound>> UpdateApiResourceScope(
        ExtendedConfigurationDbContext configurationDbContext,
        int resourceId,
        int scopeId,
        UpdateApiScopeRequest request,
        IPlatformEventService platformEvents
    ) {
        var apiResourceScope = await configurationDbContext.ApiResources.AsNoTracking().Where(x => x.Id == resourceId).SelectMany(x => x.Scopes).SingleOrDefaultAsync(x => x.Id == scopeId);
        if (apiResourceScope == null) {
            return TypedResults.NotFound();
        }
        var apiScope = await configurationDbContext.ApiScopes.Include(x => x.Properties).Where(x => x.Name == apiResourceScope.Scope).SingleOrDefaultAsync();
        if (apiScope is null) {
            return TypedResults.NotFound();
        }
        apiScope.DisplayName = request.DisplayName;
        apiScope.Description = request.Description;
        apiScope.Required = request.Required;
        apiScope.ShowInDiscoveryDocument = request.ShowInDiscoveryDocument;
        apiScope.Emphasize = request.Emphasize;
        var apiScoreTranslations = apiScope.Properties?.SingleOrDefault(x => x.Key == ClientPropertyKeys.Translation);
        if (apiScoreTranslations == null) {
            AddTranslationsToApiScope(apiScope, request.Translations.ToJson());
        } else {
            apiScoreTranslations.Value = request.Translations.ToJson() ?? string.Empty;
        }
        await configurationDbContext.SaveChangesAsync();
        await platformEvents.Publish(new ApiResourceScopeUpdatedEvent(resourceId.ToString()));
        return TypedResults.NoContent();
    }

    internal static async Task<Results<NoContent, NotFound, ValidationProblem>> DeleteApiResourceScope(
        ExtendedConfigurationDbContext configurationDbContext,
        int resourceId, int scopeId, IPlatformEventService platformEvents) {
        var apiResource = await configurationDbContext.ApiResources.Include(x => x.Scopes).SingleOrDefaultAsync(x => x.Id == resourceId);
        if (apiResource == null) {
            return TypedResults.NotFound();
        }
        var apiResourceScope = apiResource.Scopes?.SingleOrDefault(x => x.Id == scopeId);
        if (apiResourceScope == null) {
            return TypedResults.NotFound();
        }
        var apiScope = await configurationDbContext.ApiScopes.SingleOrDefaultAsync(x => x.Name == apiResourceScope.Scope);
        if (apiScope == null) {
            return TypedResults.NotFound();
        }
#if NET9_0_OR_GREATER
        if (apiScope.NonEditable) {
            return TypedResults.ValidationProblem(ValidationErrors.AddError(nameof(scopeId).ToLower(), "Cannot delete a reserved API scope."));
        }
#endif
        apiResource.Scopes!.Remove(apiResourceScope);
        configurationDbContext.ApiScopes.Remove(apiScope);
        await configurationDbContext.SaveChangesAsync();
        await platformEvents.Publish(new ApiResourceScopeDeletedEvent(resourceId.ToString()));
        return TypedResults.NoContent();
    }

    internal static async Task<Results<NoContent, NotFound, ValidationProblem>> AddApiResourceScopeClaims(
        ExtendedConfigurationDbContext configurationDbContext,
        int resourceId,
        int scopeId,
        string[] claims,
        IPlatformEventService platformEvents
    ) {
        var apiResourceScope = await configurationDbContext
            .ApiResources
            .AsNoTracking()
            .Where(apiResource => apiResource.Id == resourceId)
            .SelectMany(apiResource => apiResource.Scopes)
            .SingleOrDefaultAsync(apiResourceScope => apiResourceScope.Id == scopeId);
        if (apiResourceScope == null) {
            return TypedResults.NotFound();
        }
        if (!(claims?.Length > 0)) {
            return TypedResults.ValidationProblem(ValidationErrors.AddError("claims", "A claims list is required"));
        }
        var apiScope = await configurationDbContext.ApiScopes.Include(apiScope => apiScope.UserClaims).SingleOrDefaultAsync(apiScope => apiScope.Name == apiResourceScope.Scope);
        if (apiScope == null) {
            return TypedResults.NotFound();
        }
        apiScope.UserClaims.AddRange(claims.Select(claim => new ApiScopeClaim { ScopeId = apiScope.Id, Type = claim }));
        await configurationDbContext.SaveChangesAsync();
        await platformEvents.Publish(new ApiResourceScopeClaimAddedEvent(resourceId.ToString()));
        return TypedResults.NoContent();
    }

    internal static async Task<Results<NoContent, NotFound>> DeleteApiResourceScopeClaim(
        ExtendedConfigurationDbContext configurationDbContext,
        int resourceId,
        int scopeId,
        string claim,
        IPlatformEventService platformEvents
    ) {
        var apiResourceScope = await configurationDbContext
             .ApiResources
             .Where(apiResource => apiResource.Id == resourceId)
             .SelectMany(apiResource => apiResource.Scopes)
             .SingleOrDefaultAsync(apiResourceScope => apiResourceScope.Id == scopeId);
        if (apiResourceScope == null) {
            return TypedResults.NotFound();
        }
        var apiScope = await configurationDbContext.ApiScopes.Include(x => x.UserClaims).SingleOrDefaultAsync(apiScope => apiScope.Name == apiResourceScope.Scope);
        if (apiScope == null) {
            return TypedResults.NotFound();
        }
        var claimToRemove = apiScope.UserClaims.SingleOrDefault(apiScopeClaim => apiScopeClaim.Type == claim);
        if (claimToRemove == null) {
            return TypedResults.NotFound();
        }
        apiScope.UserClaims.Remove(claimToRemove);
        await configurationDbContext.SaveChangesAsync();
        await platformEvents.Publish(new ApiResourceScopeClaimDeletedEvent(resourceId.ToString()));
        return TypedResults.NoContent();
    }

    internal static async Task<Results<NoContent, NotFound, ValidationProblem>> DeleteApiResource(
        ExtendedConfigurationDbContext configurationDbContext,
        int resourceId, IPlatformEventService platformEvents) {
        var apiResource = await configurationDbContext.ApiResources.Include(x => x.Scopes).SingleOrDefaultAsync(x => x.Id == resourceId);
        if (apiResource == null) {
            return TypedResults.NotFound();
        }
        if (apiResource.NonEditable) {
            return TypedResults.ValidationProblem(ValidationErrors.AddError(nameof(resourceId).ToLower(), "Cannot delete a reserved API resource."));
        }
        configurationDbContext.ApiResources.Remove(apiResource);
        var apiScopes = await configurationDbContext.ApiScopes.Where(apiScope => apiResource.Scopes.Select(apiResourceScope => apiResourceScope.Scope).Contains(apiScope.Name)).ToListAsync();
        if (apiScopes.Any()) {
            configurationDbContext.ApiScopes.RemoveRange(apiScopes);
        }
        await configurationDbContext.SaveChangesAsync();
        await platformEvents.Publish(new ApiResourceDeletedEvent(resourceId.ToString()));
        return TypedResults.NoContent();
    }

    private static void AddTranslationsToApiScope(ApiScope apiScope, string? translations) {
        apiScope.Properties ??= [];
        apiScope.Properties.Add(new ApiScopeProperty {
            Key = ClientPropertyKeys.Translation,
            Value = translations ?? string.Empty,
            Scope = apiScope
        });
    }
}
