using Indice.Features.Cases.Core.Models;
using Indice.Features.Cases.Server.Endpoints.Validators;

namespace Indice.Features.Cases.Tests;

public class CreateMyDraftCaseRequestValidationTests
{
    [Theory]
    [InlineData("Managed")]
    [InlineData("Agent")]
    [InlineData("managed")]
    [InlineData("AGENT")]
    public void MyRequest_CannotSetTheManagedChannel(string channel) {
        var request = new CreateMyDraftCaseRequest { CaseTypeCode = "Vacation", Channel = channel };
        var result = new CreateMyDraftCaseRequestValidator().Validate(request);
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.PropertyName == nameof(CreateDraftCaseRequest.Channel));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("External")]
    [InlineData("Customer")]
    [InlineData("mobile")]
    public void MyRequest_CanSetAnyOtherChannel(string? channel) {
        var request = new CreateMyDraftCaseRequest { CaseTypeCode = "Vacation", Channel = channel };
        Assert.True(new CreateMyDraftCaseRequestValidator().Validate(request).IsValid);
    }

    [Fact]
    public void MyRequest_KeepsTheSharedRules() {
        var request = new CreateMyDraftCaseRequest { CaseTypeCode = "", Channel = "External" };
        var result = new CreateMyDraftCaseRequestValidator().Validate(request);
        Assert.Contains(result.Errors, error => error.PropertyName == nameof(CreateDraftCaseRequest.CaseTypeCode));
    }

    [Theory]
    [InlineData("Managed")]
    [InlineData("Agent")]
    public void ManageRequest_CanSetTheManagedChannel(string channel) {
        var request = new CreateDraftCaseRequest { CaseTypeCode = "Vacation", Channel = channel };
        Assert.True(new CreateDraftCaseRequestValidator().Validate(request).IsValid);
    }
}
