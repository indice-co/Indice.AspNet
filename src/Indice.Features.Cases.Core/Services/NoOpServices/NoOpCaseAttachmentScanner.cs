using Indice.Features.Cases.Core.Models;
using Indice.Features.Cases.Core.Services.Abstractions;

namespace Indice.Features.Cases.Core.Services.NoOpServices;

internal class NoOpCaseAttachmentScanner : ICaseAttachmentScanner
{
    public Task<CaseAttachmentScanResult> Scan(CaseAttachmentScanRequest request) =>
        Task.FromResult(new CaseAttachmentScanResult { Status = AttachmentScanStatus.Pending });
}
