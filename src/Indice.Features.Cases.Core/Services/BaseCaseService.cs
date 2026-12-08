using System.Linq.Expressions;
using System.Text.Json;
using System.Text.Json.Nodes;
using Indice.Features.Cases.Core.Data;
using Indice.Features.Cases.Core.Data.Models;
using Indice.Features.Cases.Core.Exceptions;
using Indice.Features.Cases.Core.Models;
using Indice.Features.Cases.Core.Models.Responses;
using Indice.Features.Cases.Core.Services.Abstractions;
using Indice.Services;
using Indice.Types;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Indice.Features.Cases.Core.Services;

internal abstract class BaseCaseService
{
    protected CasesDbContext DbContext { get; }
    protected CasesOptions Options { get; }
    /// <summary>The optional file service used to store the attachment binary data. When null the data are stored in the database.</summary>
    protected IFileService? FileService { get; }
    protected ILogger Logger { get; }

    protected BaseCaseService(CasesDbContext dbContext, IOptions<CasesOptions> options, IFileService? fileService = null, ILogger? logger = null) {
        DbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        Options = options.Value;
        FileService = fileService;
        Logger = logger ?? NullLogger.Instance;
    }

    /// <summary>Gets the binary data of an attachment either from the database or from the configured file service.</summary>
    /// <param name="guid">The <see cref="DbAttachment.Guid"/>.</param>
    /// <param name="fileExtension">The <see cref="DbAttachment.FileExtension"/>.</param>
    /// <param name="data">The <see cref="DbAttachment.Data"/> as stored in the database.</param>
    protected async Task<byte[]?> GetAttachmentData(Guid guid, string? fileExtension, byte[]? data) {
        if (data is not null || FileService is null) {
            return data;
        }
        try {
            return await FileService.GetAsync(DbAttachment.GetPath(guid, fileExtension));
        } catch (FileNotFoundServiceException) {
            return null;
        }
    }

    /// <summary>Deletes a draft case the user may discard. Returns false when there is no such case for the user.</summary>
    /// <exception cref="BusinessException">The case is submitted.</exception>
    protected async Task<bool> DeleteDraftInternal(Guid caseId, UserActor user, bool requireCaseOwner) {
        ArgumentNullException.ThrowIfNull(user);
        var deletableDraft = await DbContext.Cases
                                            .AsNoTracking()
                                            .Include(x => x.CoOwners)
                                            .Include(x => x.Attachments)
                                            .SingleOrDefaultAsync(x => x.Id == caseId && x.Draft);
        if(deletableDraft is null) {
            return false;
        }
        // A customer discards a draft as its owner, or as a co-owner that was given the owner permission. A case of the Managed channel is out of reach.
        var canDelete = false;
        var canAccess = DbCase.OwnerAccessPredicate(user.Id, ContactPermission.Owner).Compile();
        var isCustomerChannel = DbCase.CustomerChannelPredicate().Compile();
        if (requireCaseOwner) {
            canDelete = canAccess(deletableDraft) && isCustomerChannel(deletableDraft);
        }
        else {
            canDelete = deletableDraft.CreatedBy.Id?.Equals(user.Id) ?? false;
        }
        if(!canDelete) {
            return false;
        }

        // Read before the cascade removes the attachment rows.
        var attachmentPaths = FileService is null
            ? []
            : deletableDraft.Attachments.Select(x => DbAttachment.GetPath(x.Guid, x.FileExtension)).ToList();

        var deleted = await DbContext.Cases.Where(x => x.Id == caseId && x.Draft).ExecuteDeleteAsync();

        if (deleted > 0) {
            foreach (var batch in attachmentPaths.Chunk(5)) {
                await Task.WhenAll(batch.Select(path => DeleteAttachmentFile(caseId, path)));
            }
        }
        return deleted > 0;
    }

    private async Task DeleteAttachmentFile(Guid caseId, string path) {
        try {
            await FileService!.DeleteAsync(path);
        } catch (FileNotFoundServiceException) {
        } catch (Exception exception) {
            Logger.LogWarning(exception, "Could not delete the file '{Path}' of the discarded draft '{CaseId}'. The file is orphaned.", path, caseId);
        }
    }

    protected async Task<CaseAttachment?> GetAttachmentInternal(Guid caseId, Guid attachmentId, Expression<Func<DbCase, bool>>? casePredicate = null) {
        var attachments = DbContext.Attachments.AsNoTracking().Where(x => x.CaseId == caseId && x.Id == attachmentId);
        if (casePredicate is not null) {
            // The case must match too, in the same query.
            var cases = DbContext.Cases.Where(casePredicate);
            attachments = attachments.Where(x => cases.Any(c => c.Id == x.CaseId));
        }
        var scanningEnabled = Options.AttachmentScanning.Enabled;
        var attachment = await attachments
            .Select(x => new {
                x.Id,
                x.Guid,
                x.Name,
                x.ContentType,
                x.FileExtension,
                x.ScanStatus,
                // The content of an attachment that is going to be refused is not read from the database.
                Data = !scanningEnabled || x.ScanStatus == AttachmentScanStatus.Safe ? x.Data : null
            })
            .SingleOrDefaultAsync();
        if (attachment is null) {
            return null;
        }
        EnsureAttachmentSafe(attachment.ScanStatus);
        var data = await GetAttachmentData(attachment.Guid, attachment.FileExtension, attachment.Data);
        if (data is null) {
            return null;
        }
        return new CaseAttachment {
            Id = attachment.Id,
            ContentType = attachment.ContentType,
            FileName = attachment.Name,
            FileExtension = attachment.FileExtension,
            ScanStatus = attachment.ScanStatus,
            Data = data
        };
    }

    protected void EnsureAttachmentSafe(AttachmentScanStatus status) {
        if (Options.AttachmentScanning.Enabled && status != AttachmentScanStatus.Safe) {
            throw new AttachmentNotSafeException();
        }
    }

    /// <summary>Throws when <paramref name="block"/> applies and the current data of the case reference an attachment that is not marked safe.</summary>
    /// <param name="caseId">The Id of the case.</param>
    /// <param name="block">The blocking option of the caller: <see cref="AttachmentScanningOptions.BlockSubmission"/> or <see cref="AttachmentScanningOptions.BlockActions"/>.</param>
    protected async Task EnsureDataAttachmentsSafe(Guid caseId, bool block) {
        if (!block || !Options.AttachmentScanning.Enabled) {
            return;
        }
        var notSafe = await DbContext.Attachments.AsNoTracking()
            .Where(x => x.CaseId == caseId && x.ScanStatus != AttachmentScanStatus.Safe)
            .Select(x => x.Id)
            .ToListAsync();
        if (notSafe.Count == 0) {
            return;
        }
        // A file that was replaced on the form stays on the case, so only the attachments the data still point to count.
        var data = await DbContext.Cases.AsNoTracking().Where(x => x.Id == caseId).Select(x => x.Data.Data).FirstOrDefaultAsync();
        var json = JsonSerializer.Serialize((object?)data);
        if (notSafe.Any(id => json.Contains(id.ToString(), StringComparison.OrdinalIgnoreCase))) {
            throw new AttachmentNotSafeException("The case has attachments that have not been marked safe.");
        }
    }

    /// <summary>Populates the binary data of the given attachments from the configured file service, for those not stored in the database.</summary>
    /// <param name="attachments">The attachments to populate.</param>
    protected async Task PopulateAttachmentData(IEnumerable<CaseAttachment>? attachments) {
        if (FileService is null || attachments is null) {
            return;
        }
        var missing = attachments.Where(x => x.Data is null && (!Options.AttachmentScanning.Enabled || x.ScanStatus == AttachmentScanStatus.Safe)).ToList();
        if (missing.Count == 0) {
            return;
        }
        var ids = missing.Select(x => x.Id).ToList();
        var guids = await DbContext.Attachments
            .AsNoTracking()
            .Where(x => ids.Contains(x.Id))
            .Select(x => new { x.Id, x.Guid })
            .ToDictionaryAsync(x => x.Id, x => x.Guid);
        var attachmentsWithGuid = missing
            .Select(attachment => new { attachment, found = guids.TryGetValue(attachment.Id, out var guid), guid })
            .Where(x => x.found);
        foreach (var item in attachmentsWithGuid) {
            item.attachment.Data = await GetAttachmentData(item.guid, item.attachment.FileExtension, null);
        }
    }

    protected async Task<DbCaseType?> GetCaseTypeInternal(string caseTypeCode) {
        return await DbContext.CaseTypes
             .AsNoTracking()
             .FirstOrDefaultAsync(t => t.Code == caseTypeCode);
    }

    /// <summary>
    /// receives a json and either returns the child of "selectorProperty"
    /// or the json itself 
    /// if no multiples are found
    /// </summary>
    /// <param name="selectorProperty"></param>
    /// <param name="json"></param>
    /// <returns>string schema</returns>
    protected static JsonNode? GetSingleOrMultiple(string? selectorProperty, JsonNode? json) {
        if (!string.IsNullOrEmpty(selectorProperty) &&
            json is not null &&
            json.GetValueKind() == JsonValueKind.Object &&
            json[selectorProperty!] is not null) {
            return json[selectorProperty!];
        }
        return json;
    }

    /// <summary>Create a IQueryable from a <see cref="DbCase"/> projected to a <see cref="Case"/>.</summary>
    /// <param name="fetchPublicData">Indicates if it should get private or public data</param>
    /// <param name="includeAttachmentData">Include the attachment binary data to the response.</param>
    /// <param name="schemaKey">The schemaKey for the case type JSON schema/layout. Can be "frontend", "backoffice" or null</param>
    protected IQueryable<Case> GetCasesInternal(bool fetchPublicData, bool includeAttachmentData = false, string? schemaKey = null) {
        var scanningEnabled = Options.AttachmentScanning.Enabled;
        var query =
            from c in DbContext.Cases.AsQueryable().AsNoTracking().Include(x => x.CoOwners)
            let publicData = !c.Draft && fetchPublicData // if fetchPublicData works only for non-draft cases
            select new Case {
                Id = c.Id,
                ReferenceNumber = c.ReferenceNumber,
                RelationKey = c.RelationKey,
                CheckpointType = new CheckpointType {
                    Id = publicData ? c.PublicCheckpoint.CheckpointType.Id : c.Checkpoint.CheckpointType.Id,
                    Status = publicData ? c.PublicCheckpoint.CheckpointType.Status : c.Checkpoint.CheckpointType.Status,
                    Code = publicData ? c.PublicCheckpoint.CheckpointType.Code : c.Checkpoint.CheckpointType.Code,
                    Title = publicData ? c.PublicCheckpoint.CheckpointType.Title : c.Checkpoint.CheckpointType.Title,
                    Description = publicData ? c.PublicCheckpoint.CheckpointType.Description : c.Checkpoint.CheckpointType.Description,
                    Translations =
                        publicData ? c.PublicCheckpoint.CheckpointType.Translations : c.Checkpoint.CheckpointType.Translations,
                },
                CreatedByWhen = c.CreatedBy.When,
                CreatedById = c.CreatedBy.Id,
                CreatedByEmail = c.CreatedBy.Email,
                CreatedByName = c.CreatedBy.Name,
                CaseType = new CaseTypePartial {
                    Code = c.CaseType.Code,
                    Title = c.CaseType.Title,
                    Id = c.CaseType.Id,
                    DataSchema = GetSingleOrMultiple(schemaKey, c.CaseType.DataSchema)!,
                    Layout = GetSingleOrMultiple(schemaKey, c.CaseType.Layout),
                    LayoutTranslations = c.CaseType.LayoutTranslations,
                    Translations = c.CaseType.Translations,
                    Tags = c.CaseType.Tags,
                    Config = GetSingleOrMultiple(schemaKey, c.CaseType.Config)
                },
                OwnerId = c.Owner.Reference,
                OwnerName = c.Owner.FullName,
                OwnerTin = c.Owner.Tin,
                UserId = c.Owner.UserId,
                GroupId = c.GroupId,
                Metadata = c.Metadata,
                Attachments = c.Attachments.Select(attachment => new CaseAttachment {
                    Id = attachment.Id,
                    FileName = attachment.Name,
                    ContentType = attachment.ContentType,
                    FileExtension = attachment.FileExtension,
                    ScanStatus = attachment.ScanStatus,
                    Data = includeAttachmentData && (!scanningEnabled || attachment.ScanStatus == AttachmentScanStatus.Safe) ? attachment.Data : null
                }).ToList(),
                Data = publicData ? c.PublicData.Data : c.Data.Data,
                AssignedToName = c.AssignedTo!.Name,
                Channel = c.Channel,
                Draft = c.Draft,
                Approvers = c.Approvals
                    .Where(p => p.Committed && p.Action == Approval.Approve)
                    .Select(p => p.CreatedBy)
                    .OrderBy(p => p.When)
                    .ToList(),
                CoOwners = c.CoOwners.Select(x => new CaseCoOwner {
                    UserId = x.UserId,
                    Reference = x.Reference,
                    FirstName = x.FirstName,
                    LastName = x.LastName,
                    Tin = x.Tin,
                    Permission = x.Permission,
                    AddedBy = new AuditMeta {
                        Id = x.AddedBy.Id,
                        Name = x.AddedBy.Name,
                        Email = x.AddedBy.Email,
                        When = x.AddedBy.When
                    }
                }).ToList()
            };
        return query;
    }

    /// <summary>Get the case as requested by a Customer. The customer must have at least the given permission on the case, as its owner or co-owner.</summary>
    /// <param name="caseId">The Id of the case.</param>
    /// <param name="customer">The customer that initiated the request.</param>
    /// <param name="minimumPermission">The minimum permission the customer needs on the case.</param>
    /// <returns></returns>
    /// <exception cref="Exception"></exception>
    protected async Task<DbCase> GetDbCaseForCustomer(Guid caseId, UserActor customer, ContactPermission minimumPermission) {
        var @case = await DbContext.Cases
            .Include(c => c.CaseType)
            .Where(p => p.Id == caseId)
            .Where(DbCase.OwnerAccessPredicate(customer.Id, minimumPermission))
            .Where(DbCase.CustomerChannelPredicate())
            .FirstOrDefaultAsync();
        if (@case == null) {
            throw new BusinessException("Case not found."); // todo  proper exception & handle from problemConfig (NotFound)
        }
        return @case;
    }

    /// <summary>
    /// Create a new case in draft mode. In draft mode we are creating a default checkpoint "Submitted" where the user is able to add attachments before the
    /// final case submission.
    /// </summary>
    /// <param name="caseMessageService">The message service of the caller.</param>
    /// <param name="user">The user that initiated the case.</param>
    /// <param name="caseType">The case type</param>
    /// <param name="groupId">The id to group the case (eg in banking business it can be the BranchId of the customer).</param>
    /// <param name="customer">The customer metadata that initiated the case.</param>
    /// <param name="metadata">The metadata the case might have.</param>
    /// <param name="channel">The channel the case was created from.</param>
    /// <param name="assignee">The assigned of the case (optional).</param>
    /// <param name="referenceNumber">The reference number of the case</param>
    /// <param name="relationKey">The key that correlates the case with other cases. Falls back to the <c>ExternalCorrelationKey</c> metadata entry.</param>
    /// <returns></returns>
    protected async Task<DbCase> CreateDraftInternal(
        ICaseMessageService caseMessageService,
        UserActor user,
        DbCaseType caseType,
        string? groupId,
        ContactMeta? customer,
        Dictionary<string, string> metadata,
        string channel,
        UserActor? assignee = null,
        string? referenceNumber = null,
        string? relationKey = null) {
        if (user is null) throw new ArgumentNullException(nameof(user));
        if (caseType == null) throw new ArgumentNullException(nameof(caseType));
        if (string.IsNullOrEmpty(channel)) throw new ArgumentNullException(nameof(channel));

        var userMeta = AuditMeta.Create(user);
        var entity = new DbCase {
            Id = Guid.NewGuid(),
            CaseType = caseType,
            CaseTypeId = caseType.Id,
            Priority = Priority.Normal,
            GroupId = groupId,
            // A new case always starts with a full owner, whatever the request carries. Only an administrator can lower the permission afterwards.
            Owner = new ContactMeta {
                UserId = customer?.UserId,
                Reference = customer?.Reference,
                FirstName = customer?.FirstName,
                LastName = customer?.LastName,
                Tin = customer?.Tin
            },
            CreatedBy = userMeta,
            Metadata = metadata,
            Draft = true,
            Channel = channel,
            AssignedTo = assignee == null ? null : AuditMeta.Create(assignee),
            ReferenceNumber = referenceNumber
        };
        SetRelationKey(entity, relationKey);

        // If enabled get a new reference number from the sequence.
        if (Options.ReferenceNumberEnabled && string.IsNullOrWhiteSpace(referenceNumber)) {
            entity.ReferenceNumber = (await DbContext.GetNextReferenceNumber()).ToString();
        }

        // Create entity
        await DbContext.AddAsync(entity);
        await DbContext.SaveChangesAsync();

        // The first checkpoint is always "Submitted" with Draft = true
        await caseMessageService.Send(entity.Id, user, new Message { CheckpointTypeName = "Submitted" });
        return entity;
    }

    /// <summary>
    /// Sets the relation key of the case and its <c>ExternalCorrelationKey</c> metadata entry to the same value.
    /// <paramref name="value"/> wins; when it is empty the metadata entry is used.
    /// </summary>
    /// <param name="case">The case to update.</param>
    /// <param name="value">The relation key.</param>
    protected static void SetRelationKey(DbCase @case, string? value) {
        const string key = CasesCoreConstants.MetadataKeys.ExternalCorrelationKey;
        if (string.IsNullOrWhiteSpace(value)) {
            value = @case.Metadata?.GetValueOrDefault(key);
        }
        @case.RelationKey = string.IsNullOrWhiteSpace(value) ? null : value;
        if (@case.RelationKey is not null) {
            @case.Metadata ??= [];
            @case.Metadata[key] = @case.RelationKey;
        }
    }

    /// <summary>
    /// Filters the cases on their metadata. The relation key column answers the <c>metadata.ExternalCorrelationKey</c> clauses,
    /// for the clients that still filter it as metadata.
    /// </summary>
    /// <param name="query">The cases.</param>
    /// <param name="metadata">The metadata clauses.</param>
    protected static IQueryable<DbCase> WhereMetadata(IQueryable<DbCase> query, FilterClause[]? metadata) {
        if (metadata is null || metadata.Length == 0) {
            return query;
        }
        var keyClauses = metadata.Where(IsRelationKeyClause).ToArray();
        return WhereRelationKey(query.Where(metadata.Where(clause => !IsRelationKeyClause(clause))), keyClauses);
    }

    /// <summary>Filters the cases on their relation key.</summary>
    /// <param name="query">The cases.</param>
    /// <param name="clauses">The clauses. Supports the <c>eq</c>, <c>neq</c> and <c>contains</c> operators.</param>
    protected static IQueryable<DbCase> WhereRelationKey(IQueryable<DbCase> query, FilterClause[]? clauses) {
        foreach (var clause in clauses ?? []) {
            var value = clause.Value;
            query = clause.Operator switch {
                FilterOperator.Eq => query.Where(c => c.RelationKey == value),
                FilterOperator.Neq => query.Where(c => c.RelationKey != value),
                FilterOperator.Contains => query.Where(c => c.RelationKey!.Contains(value)),
                _ => query
            };
        }
        return query;
    }

    private static bool IsRelationKeyClause(FilterClause clause) =>
        string.Equals(clause.Member, $"metadata.{CasesCoreConstants.MetadataKeys.ExternalCorrelationKey}", StringComparison.OrdinalIgnoreCase) &&
        clause.Operator is FilterOperator.Eq or FilterOperator.Neq or FilterOperator.Contains;
}