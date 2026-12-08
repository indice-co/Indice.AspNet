using FluentValidation;
using Indice.Features.Cases.Core.Models;

namespace Indice.Features.Cases.Server.Endpoints.Validators;

/// <summary>Validator for <see cref="CaseAttachmentScanResult"/>.</summary>
public class CaseAttachmentScanResultValidator : AbstractValidator<CaseAttachmentScanResult>
{
    /// <inheritdoc/>
    public CaseAttachmentScanResultValidator() {
        RuleFor(x => x.Status).IsInEnum();
        RuleFor(x => x.Description).MaximumLength(1024);
    }
}
