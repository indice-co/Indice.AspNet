using System.Security.Claims;
using System.Text.Json.Nodes;
using Indice.Features.Cases.Core;
using Indice.Features.Cases.Core.Data;
using Indice.Features.Cases.Core.Data.Models;
using Indice.Features.Cases.Core.Models;

namespace Indice.Features.Cases.Tests;

internal static class CasesDbContextTestExtensions
{
    public static async Task SeedAsync(this CasesDbContext dbContext) {
        SeedInternal(dbContext);
        await dbContext.SaveChangesAsync();
    }

    public static void Seed(this CasesDbContext dbContext) {
        SeedInternal(dbContext);
        dbContext.SaveChanges();
    }

    /// <summary>The seeded cases belong to the customer that created them. Having created a case gives no access on its own.</summary>
    private static ContactMeta Owner() => new() { UserId = "ab9769f1-d532-4b7d-9922-3da003157ebd" };

    private static void SeedInternal(CasesDbContext dbContext) {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim("sub", "ab9769f1-d532-4b7d-9922-3da003157ebd"),
                new Claim("name", "tester"),
                new Claim("email", "tester@testakis.gr"),

            ], "test", "name", "role"));
        var casesOptions = new CasesOptions();
        
        // put seed logic here
        var caseType = new DbCaseType {
            Id = Guid.NewGuid(),
            Title = "Applications",
            Code = "APPL",
            DataSchema = "{}"
        };
        dbContext.CaseTypes.Add(caseType);
        dbContext.Cases.AddRange(new DbCase {
            CaseTypeId = caseType.Id,
            Channel = "web",
            CreatedBy = AuditMeta.Create(principal.UserToActor(casesOptions)),
            Owner = Owner(),
            Versions = new List<DbCaseData> {
                new DbCaseData {
                    CreatedBy = AuditMeta.Create(principal.UserToActor(casesOptions)),
                    Data = new { test = true, customerId = 123 }.ToJsonNode()
                }
            }
        },
        new DbCase {
            CaseTypeId = caseType.Id,
            Channel = "web",
            CreatedBy = AuditMeta.Create(principal.UserToActor(casesOptions)),
            Owner = Owner(),
            Versions = new List<DbCaseData> {
                new DbCaseData {
                    CreatedBy = AuditMeta.Create(principal.UserToActor(casesOptions)),
                    Data = new { test = true, customerId = 123 }.ToJsonNode()
                }
            }
        },

        new DbCase {
            CaseTypeId = caseType.Id,
            Channel = "web",
            CreatedBy = AuditMeta.Create(principal.UserToActor(casesOptions)),
            Owner = Owner(),
            Versions = new List<DbCaseData> {
                new DbCaseData {
                    CreatedBy = AuditMeta.Create(principal.UserToActor(casesOptions)),
                    Data = new { test = true, customerId = 555 }.ToJsonNode()
                }
            }
        },

        new DbCase {
            CaseTypeId = caseType.Id,
            Channel = "web",
            CreatedBy = AuditMeta.Create(principal.UserToActor(casesOptions)),
            Owner = Owner(),
            Versions = new List<DbCaseData> {
                new DbCaseData {
                    CreatedBy = AuditMeta.Create(principal.UserToActor(casesOptions)),
                    Data = new { test = true, customerId = 667 }.ToJsonNode()
                }
            }
        },

        new DbCase {
            CaseTypeId = caseType.Id,
            Channel = "mobile",
            CreatedBy = AuditMeta.Create(principal.UserToActor(casesOptions)),
            Versions = new List<DbCaseData> {
                new DbCaseData {
                    CreatedBy = AuditMeta.Create(principal.UserToActor(casesOptions)),
                    Data = new { test = true, customerId = 123 }.ToJsonNode()
                }
            }
        });
    }
}
