using Indice.Events;
using Indice.Services;
using Microsoft.Extensions.DependencyInjection;
using Indice.Features.Cases.Core.Data;
using Indice.Features.Cases.Core.Data.Models;
using Indice.Features.Cases.Core.Models;
using Indice.Features.Cases.Core.Services.Abstractions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Indice.Features.Cases.Core.Services.CaseMessageService;

internal class AdminCaseMessageService : BaseCaseMessageService, IAdminCaseMessageService
{

    public AdminCaseMessageService(
        CasesDbContext dbContext,
        IPlatformEventService platformEventService,
        ISchemaValidator schemaValidator,
        IOptions<CasesOptions> options,
        ICaseAttachmentScanService scanService,
        ICaseAttachmentScanner? scanner = null,
        [FromKeyedServices(CasesCoreConstants.FileServiceKey)] IFileService? fileService = null)
        : base(dbContext, platformEventService, schemaValidator, options, scanService, scanner, fileService) {
    }

    // todo: remove actor
    public async Task<Guid?> Send(Guid caseId, UserActor user, Message message, AuditMeta createdBy) {
        var @case = await GetAdminCase(caseId);
        return await SendInternal(@case, message, createdBy);
    }

    private async Task<DbCase> GetAdminCase(Guid caseId) {
        if (caseId == Guid.Empty) {
            throw new ArgumentException(nameof(caseId));
        }

        if (await DbContext.Cases
                .Include(x => x.Checkpoint)
                .FirstOrDefaultAsync(x => x.Id == caseId) is not { } @case) {
            throw new ArgumentNullException(nameof(caseId), "Case not found");
        }

        return @case;
    }
}