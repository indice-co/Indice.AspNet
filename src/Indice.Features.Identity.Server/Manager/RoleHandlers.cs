using Humanizer;
using Indice.Events;
using Indice.Features.Identity.Core.Data.Models;
using Indice.Features.Identity.Core.Events;
using Indice.Features.Identity.Server.Manager.Models;
using Indice.Types;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Indice.Features.Identity.Server.Manager;
internal static class RoleHandlers
{
    internal static async Task<Ok<ResultSet<RoleInfo>>> GetRoles(RoleManager<Role> roleManager, [AsParameters]ListOptions options) {
        var query = roleManager.Roles.AsNoTracking();
        if (!string.IsNullOrEmpty(options.Search)) {
            var searchTerm = options.Search.ToLower();
            query = query.Where(x => x.Name!.ToLower().Contains(searchTerm) || x.Description!.Contains(searchTerm));
        }
        var roles = await query.Select(x => new RoleInfo {
            Id = x.Id,
            Name = x.Name,
            Description = x.Description
        })
        .ToResultSetAsync(options);
        return TypedResults.Ok(roles);
    }

    internal static async Task<Results<Ok<RoleInfo>, NotFound>> GetRole(RoleManager<Role> roleManager, string roleId) {
        var role = await roleManager.FindByIdAsync(roleId);
        if (role == null) {
            return TypedResults.NotFound();
        }
        return TypedResults.Ok(new RoleInfo {
            Id = role.Id,
            Name = role.Name,
            Description = role.Description
        });
    }

    internal static async Task<Results<CreatedAtRoute<RoleInfo>, ValidationProblem>> CreateRole(RoleManager<Role> roleManager, CreateRoleRequest request, IPlatformEventService platformEvents) {
        if (request is null) {
            return TypedResults.ValidationProblem(ValidationErrors.AddError("name", "'name' cannot be empty"), detail: "Request body cannot be null.");
        }
        var exists = await roleManager.RoleExistsAsync(request.Name!);
        if (exists) {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>() { [nameof(CreateRoleRequest.Name).Camelize()] = new[] { $"A claim type with name {request.Name} already exists." } });
        }
        var role = new Role {
            Id = $"{Guid.NewGuid()}",
            Name = request.Name,
            Description = request.Description
        };
        var result = await roleManager.CreateAsync(role);
        if (!result.Succeeded) {
            return TypedResults.ValidationProblem(result.Errors.ToDictionary(x => x.Code, x => new[] { x.Description }));
        }
        await platformEvents.Publish(new RoleCreatedEvent(role.Id, role.Name));
        return TypedResults.CreatedAtRoute(new RoleInfo {
            Id = role.Id,
            Name = role.Name,
            Description = role.Description
        }, nameof(GetRole), new { roleId = role.Id });
    }

    internal static async Task<Results<Ok<RoleInfo>, NotFound>> UpdateRole(RoleManager<Role> roleManager, string roleId, UpdateRoleRequest request, IPlatformEventService platformEvents) {
        var role = await roleManager.FindByIdAsync(roleId);
        if (role == null) {
            return TypedResults.NotFound();
        }
        role.Description = request.Description;
        var result = await roleManager.UpdateAsync(role);
        if (result.Succeeded) {
            await platformEvents.Publish(new RoleUpdatedEvent(role.Id, role.Name));
        }
        return TypedResults.Ok(new RoleInfo {
            Id = role.Id,
            Name = role.Name,
            Description = role.Description
        });
    }

    internal static async Task<Results<NoContent, NotFound>> DeleteRole(RoleManager<Role> roleManager, string roleId, IPlatformEventService platformEvents) {
        var role = await roleManager.FindByIdAsync(roleId);
        if (role == null) {
            return TypedResults.NotFound();
        }
        var result = await roleManager.DeleteAsync(role);
        if (result.Succeeded) {
            await platformEvents.Publish(new RoleDeletedEvent(role.Id, role.Name));
        }
        return TypedResults.NoContent();
    }
}
