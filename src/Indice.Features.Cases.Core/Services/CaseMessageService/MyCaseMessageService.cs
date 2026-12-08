using Indice.Features.Cases.Core.Services.Abstractions;
using Microsoft.EntityFrameworkCore;
using Indice.Features.Cases.Core.Data;
using Indice.Features.Cases.Core.Models;
using Indice.Features.Cases.Core.Data.Models;
using Indice.Events;
using Indice.Services;
using Indice.Types;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Indice.Features.Cases.Core.Services.CaseMessageService;

/// <inheritdoc />
internal class MyCaseMessageService : BaseCaseMessageService, IMyCaseMessageService
{
    private readonly CasesOptions _options;

    public MyCaseMessageService(
        CasesDbContext dbContext,
        IPlatformEventService platformEventService,
        ISchemaValidator schemaValidator,
        IOptions<CasesOptions> options,
        ICaseAttachmentScanService scanService,
        [FromKeyedServices(CasesCoreConstants.FileServiceKey)] IFileService? fileService = null)
        : base(dbContext, platformEventService, schemaValidator, options, scanService, fileService) {
        _options = options.Value;
    }

    /// <inheritdoc />
    public async Task<Guid?> Send(Guid caseId, UserActor user, Message message, AuditMeta createdBy) {
        var @case = await GetMyCase(caseId, user);
        return await SendInternal(@case, message, createdBy, isPublic: true);
    }

    private async Task<DbCase> GetMyCase(Guid caseId, UserActor user) {
        if (caseId == Guid.Empty) {
            throw new ArgumentException(nameof(caseId));
        }
        var userId = user.Id;
        if (string.IsNullOrEmpty(userId)) {
            throw new ArgumentException(nameof(userId));
        }
        // Updating the data and uploading attachments need the contributor permission, as the owner or a co-owner of the case.
        var @case = await DbContext.Cases
            .Where(c => c.Id == caseId)
            .Where(DbCase.OwnerAccessPredicate(userId, ContactPermission.Contributor))
            .Where(DbCase.CustomerChannelPredicate())
            .FirstOrDefaultAsync();
        if (@case == null) {
            throw new BusinessException("Case not found.");
        }
        return @case;
    }
}