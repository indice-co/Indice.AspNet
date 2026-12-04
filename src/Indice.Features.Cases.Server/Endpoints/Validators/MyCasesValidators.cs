using FluentValidation;
using Indice.Features.Cases.Core;
using Indice.Features.Cases.Core.Models;
using Microsoft.Extensions.Options;

namespace Indice.Features.Cases.Server.Endpoints.Validators;

    

/// <summary>
/// Validator for My Create Draft Case Request
/// </summary>
public class CreateDraftCaseRequestValidator : AbstractValidator<CreateDraftCaseRequest>
{
    /// <inheritdoc/>
    public CreateDraftCaseRequestValidator() {
        RuleFor(x => x.CaseTypeCode).NotEmpty();
        RuleFor(x=> x.ReferenceNumber).MaximumLength(128);
        RuleFor(x => x.Channel).MaximumLength(128);
        RuleFor(x => x.RelationKey).MaximumLength(CaseMetadataValidator.RelationKeyMaxLength);
        RuleFor(x => x.Metadata).SetValidator(x => new CaseMetadataValidator())
            .When(x => string.IsNullOrWhiteSpace(x.RelationKey));
    }
}


/// <summary>
/// Validator for My Update Case Request
/// </summary>
public class UpdateCaseRequestValidator : AbstractValidator<UpdateCaseRequest>
{
    /// <inheritdoc/>
    public UpdateCaseRequestValidator() {
        RuleFor(x => x.Data).NotNull();
    }
}

/// <summary>
/// Validator for <see cref="CustomerCommentRequest"/>.
/// </summary>
/// <remarks>The state of the case, the comment being replied to and the attachment are checked by the message service, since they require database access.</remarks>
public class CustomerCommentRequestValidator : AbstractValidator<CustomerCommentRequest>
{
    /// <inheritdoc/>
    public CustomerCommentRequestValidator(IOptions<CasesOptions> options) {
        RuleFor(x => x.Comment).NotEmpty().MaximumLength(options.Value.CustomerCommentMaxLength);
    }
}