using FluentValidation;
using Indice.Features.Cases.Core;
using Indice.Features.Cases.Core.Models;
using Microsoft.Extensions.Options;

namespace Indice.Features.Cases.Server.Endpoints.Validators;

    

/// <summary>
/// Validator for <see cref="CreateDraftCaseRequest"/>, the rules that the manage and the my API share.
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
/// Validator for <see cref="CreateMyDraftCaseRequest"/>.
/// </summary>
/// <remarks>A customer cannot see the cases of the managed channel, so a customer cannot create one either.</remarks>
public class CreateMyDraftCaseRequestValidator : AbstractValidator<CreateMyDraftCaseRequest>
{
    /// <inheritdoc/>
    public CreateMyDraftCaseRequestValidator() {
        Include(new CreateDraftCaseRequestValidator());
        RuleFor(x => x.Channel)
            .Must(channel => !CasesCoreConstants.Channels.StoredValues(CasesCoreConstants.Channels.Managed).Contains(channel, StringComparer.OrdinalIgnoreCase))
            .WithMessage("The channel '{PropertyValue}' is reserved for the cases created through the manage API.");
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