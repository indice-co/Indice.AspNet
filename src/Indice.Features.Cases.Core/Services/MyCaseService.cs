using System.Globalization;
using System.Linq.Expressions;
using System.Text.Json;
using Indice.Events;
using Indice.Features.Cases.Core.Data;
using Indice.Features.Cases.Core.Data.Models;
using Indice.Features.Cases.Core.Events;
using Indice.Features.Cases.Core.Localization;
using Indice.Features.Cases.Core.Models;
using Indice.Features.Cases.Core.Models.Responses;
using Indice.Features.Cases.Core.Services.Abstractions;
using Indice.Services;
using Indice.Types;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Indice.Features.Cases.Core.Services;

internal class MyCaseService : BaseCaseService, IMyCaseService
{
    private const string SchemaSelector = "frontend";
    private readonly IPlatformEventService _platformEventService;
    private readonly IMyCaseMessageService _caseMessageService;
    private readonly IJsonTranslationService _jsonTranslationService;
    private readonly CaseSharedResourceService _caseSharedResourceService;

    public MyCaseService(
        CasesDbContext dbContext,
        IOptions<CasesOptions> options,
        IPlatformEventService platformEventService,
        IMyCaseMessageService caseMessageService,
        IJsonTranslationService jsonTranslationService,
        CaseSharedResourceService caseSharedResourceService,
        [FromKeyedServices(CasesCoreConstants.FileServiceKey)] IFileService? fileService = null,
        Microsoft.Extensions.Logging.ILogger<MyCaseService>? logger = null) : base(dbContext, options, fileService, logger) {
        _platformEventService = platformEventService ?? throw new ArgumentNullException(nameof(platformEventService));
        _caseMessageService = caseMessageService ?? throw new ArgumentNullException(nameof(caseMessageService));
        _jsonTranslationService = jsonTranslationService ?? throw new ArgumentNullException(nameof(jsonTranslationService));
        _caseSharedResourceService = caseSharedResourceService;
    }

    public async Task<CreateCaseResponse> CreateDraft(UserActor user,
        string caseTypeCode,
        string? groupId,
        ContactMeta? customer,
        Dictionary<string, string> metadata,
        string? channel,
        string? referenceNumber = null,
        string? relationKey = null) {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(caseTypeCode);
        // A customer always creates a case for themselves: the request describes the owner, it does not choose who it is.
        customer ??= new ContactMeta();
        customer.UserId = user.Id;

        var caseType = await DbContext.CaseTypes.Where(x => x.Code == caseTypeCode).SingleAsync();
        var entity = await CreateDraftInternal(_caseMessageService, user, caseType, groupId, customer, metadata,
            string.IsNullOrEmpty(channel) ? CasesCoreConstants.Channels.External : channel,
            referenceNumber: referenceNumber,
            relationKey: relationKey);

        return new CreateCaseResponse {
            Id = entity.Id,
            Created = entity.CreatedBy.When!.Value
        };
    }

    public async Task UpdateData(UserActor user, Guid caseId, dynamic data) {
        if (user == null) throw new ArgumentNullException(nameof(user));
        if (caseId == default) throw new ArgumentNullException(nameof(caseId));
        if (data is null) throw new ArgumentNullException(nameof(data));
        await _caseMessageService.Send(caseId, user, new Message { Data = data });
    }

    public async Task<bool> DeleteDraft(UserActor user, Guid caseId) {
        if (!await DeleteDraftInternal(caseId, user, requireCaseOwner: true)) {
            return false;
        }
        await _platformEventService.Publish(new CaseDeletedEvent { CaseId = caseId, DeletedBy = AuditMeta.Create(user) });
        return true;
    }

    public async Task Submit(UserActor user, Guid caseId) {
        if (caseId == default) throw new ArgumentNullException(nameof(caseId));

        var @case = await GetDbCaseForCustomer(caseId, user, ContactPermission.Contributor);
        if (!@case.Draft) {
            throw new BusinessException("Case status is not draft."); // todo proper exception (BadRequest)
        }

        @case.Draft = false;
        // Add the public data Id to the case so the owner can retrieve her data
        if (@case is { DataId: not null, PublicDataId: null }) {
            @case.PublicDataId = @case.DataId;
        }
        await DbContext.SaveChangesAsync();
        // TODO: check mapping for event payload
        await _platformEventService.Publish(new CaseSubmittedEvent(
            new Case { Id = @case.Id },
            @case.CaseType.Code,
            new UserActor {
                Id = @case.CreatedBy.Id!,
                Reference = @case.Owner.Reference,
                GroupId = user.GroupId,
                Name = @case.CreatedBy.Name,
                Tin = user.Tin,
                Email = @case.CreatedBy.Email,
                CurrentCulture = CultureInfo.CurrentCulture.TwoLetterISOLanguageName
            }));
    }

    public Task<Case?> GetCaseById(Guid caseId) => GetCaseById(caseId, includeAttachmentData: true);

    public async Task<Case?> GetCaseById(Guid caseId, bool includeAttachmentData) {
        var query =
            from c in GetCasesInternal(fetchPublicData: true, includeAttachmentData: includeAttachmentData, SchemaSelector)
            where c.Id == caseId 
            select c;

        var @case = await query.FirstOrDefaultAsync();
        if (@case == null) {
            return null;
        }

        // the customer should be able to see only cases that have been created from him/herself!
        if (CasesCoreConstants.Channels.Normalize(@case.Channel) == CasesCoreConstants.Channels.Managed) {
            throw new BusinessException("Case not found.");
        }

        if (includeAttachmentData) {
            await PopulateAttachmentData(@case.Attachments);
        }

        // A customer sees of the co-owners what the co-owners endpoint shows. The tax number, the reference and who added each one are for the back-office.
        @case.CoOwners = @case.CoOwners?
            .Select(x => new CaseCoOwner { UserId = x.UserId, FirstName = x.FirstName, LastName = x.LastName, Permission = x.Permission })
            .ToList();

        @case.CaseType = TranslateCaseType(@case.CaseType, CultureInfo.CurrentCulture.TwoLetterISOLanguageName, true);
        @case.CheckpointType = @case.CheckpointType?.Translate(CultureInfo.CurrentCulture.TwoLetterISOLanguageName, true)!;
        return @case;
    }

    public Task<CaseAttachment?> GetAttachment(Guid caseId, Guid attachmentId) =>
        GetAttachmentInternal(caseId, attachmentId, DbCase.CustomerChannelPredicate());

    /// <inheritdoc/>
    public async Task<ResultSet<CaseAttachment>> GetAttachments(Guid caseId) {
        var cases = DbContext.Cases.Where(DbCase.CustomerChannelPredicate());
        var attachments = await DbContext.Attachments
            .AsNoTracking()
            .Where(x => x.CaseId == caseId && cases.Any(c => c.Id == x.CaseId))
            .Select(x => new CaseAttachment {
                Id = x.Id,
                ContentType = x.ContentType,
                FileName = x.Name,
                FileExtension = x.FileExtension,
                ScanStatus = x.ScanStatus
            })
            .ToListAsync();
        return attachments.ToResultSet();
    }

    /// <inheritdoc/>
    public async Task<bool> DeleteAttachment(Guid caseId, Guid attachmentId) {
        var cases = DbContext.Cases.Where(DbCase.CustomerChannelPredicate());
        var attachment = await DbContext.Attachments
            .AsNoTracking()
            .Where(x => x.CaseId == caseId && x.Id == attachmentId && cases.Any(c => c.Id == x.CaseId))
            .Select(x => new {
                x.Guid,
                x.FileExtension,
                // The comment that every upload writes is the only record of who uploaded the file.
                UploadedByCustomer = DbContext.Comments.Any(c => c.AttachmentId == x.Id && c.IsCustomer),
                PublicData = (object?)x.Case.PublicData.Data
            })
            .SingleOrDefaultAsync();
        if (attachment is null) {
            return false;
        }
        if (!attachment.UploadedByCustomer) {
            throw new BusinessException("The attachment was not uploaded by the customer.");
        }
        if (attachment.PublicData is not null && JsonSerializer.Serialize(attachment.PublicData).Contains(attachmentId.ToString(), StringComparison.OrdinalIgnoreCase)) {
            throw new BusinessException("The attachment is used by the published data of the case.");
        }
        // The comment of the upload points to the attachment, so it goes first.
        await DbContext.Comments.Where(x => x.CaseId == caseId && x.AttachmentId == attachmentId).ExecuteDeleteAsync();
        var deleted = await DbContext.Attachments.Where(x => x.CaseId == caseId && x.Id == attachmentId).ExecuteDeleteAsync();
        if (deleted > 0 && FileService is not null) {
            await DeleteAttachmentFile(caseId, DbAttachment.GetPath(attachment.Guid, attachment.FileExtension));
        }
        return deleted > 0;
    }

    public async Task<List<MyTimelineEntry>?> GetTimeline(Guid caseId, UserActor user, TimelineFilter filter = TimelineFilter.All) {
        ArgumentNullException.ThrowIfNull(user);
        if (!Enum.IsDefined(filter)) {
            throw new ArgumentOutOfRangeException(nameof(filter));
        }
        var draft = await DbContext.Cases.AsNoTracking()
            .Where(c => c.Id == caseId)
            .Where(DbCase.CustomerChannelPredicate())
            .Select(c => (bool?)c.Draft)
            .FirstOrDefaultAsync();
        if (draft is null) {
            return null;
        }
        if (draft.Value) {
            return [];
        }

        var comments = await DbContext.Comments.AsNoTracking()
            .Where(c => c.CaseId == caseId && !c.Private)
            .Select(c => new {
                c.Id, c.Text, c.IsCustomer, c.Private, c.ReplyToCommentId, c.CreatedBy,
                Attachment = c.Attachment != null && c.Attachment.CaseId == caseId ? new CasesAttachmentLink {
                    Id = c.Attachment.Id,
                    FileGuid = c.Attachment.Guid,
                    Label = c.Attachment.Name,
                    ContentType = c.Attachment.ContentType,
                    Size = c.Attachment.ContentLength,
                    ScanStatus = c.Attachment.ScanStatus
                } : null
            })
            .ToListAsync();
        var checkpoints = await DbContext.Checkpoints.AsNoTracking()
            .Where(c => c.CaseId == caseId && !c.CheckpointType.Private)
            .Select(c => new {
                c.CreatedBy, c.CompletedDate, c.DueDate,
                Type = new CheckpointType {
                    Title = c.CheckpointType.Title,
                    Description = c.CheckpointType.Description,
                    Translations = c.CheckpointType.Translations
                }
            })
            .ToListAsync();

        var commentsById = comments.ToDictionary(c => c.Id);
        Comment MapComment(Guid id) {
            var comment = commentsById[id];
            return new Comment {
                Id = comment.Id,
                Text = comment.Text!,
                IsCustomer = comment.IsCustomer,
                Private = comment.Private,
                Attachment = comment.Attachment
            };
        }

        var timeline = comments.Select(c => {
            var comment = MapComment(c.Id);
            if (c.ReplyToCommentId is Guid replyId && commentsById.ContainsKey(replyId)) {
                comment.ReplyToComment = MapComment(replyId);
            }
            return new MyTimelineEntry {
                Timestamp = c.CreatedBy.When!.Value,
                CreatedBy = MaskTimelineAuthor(c.CreatedBy, user, c.IsCustomer),
                Comment = comment
            };
        }).Concat(checkpoints.Select(c => {
            var type = c.Type.Translate(CultureInfo.CurrentCulture.TwoLetterISOLanguageName, true);
            return new MyTimelineEntry {
                Timestamp = c.CreatedBy.When!.Value,
                CreatedBy = MaskTimelineAuthor(c.CreatedBy, user, false),
                Checkpoint = new MyTimelineCheckpoint {
                    CompletedDate = c.CompletedDate,
                    DueDate = c.DueDate,
                    CheckpointType = new MyTimelineCheckpointType {
                        Title = type.Title,
                        Description = type.Description,
                        Translations = type.Translations
                    }
                }
            };
        })).Where(c => filter == TimelineFilter.All || c.IsCheckpoint == (filter == TimelineFilter.Checkpoints))
          .OrderByDescending(c => c.Timestamp).ThenBy(c => c.IsCheckpoint).ToList();
        return timeline;
    }

    private AuditMeta MaskTimelineAuthor(AuditMeta author, UserActor user, bool isCustomer) {
        if (isCustomer || (!string.IsNullOrEmpty(user.Id) && author.Id == user.Id)) {
            return author;
        }
        // The display name is also the name of a resource, so that a host can translate it. Without such a resource the name itself is shown.
        return new AuditMeta { Name = _caseSharedResourceService.GetLocalizedHtmlString(Options.CustomerTimelineStaffDisplayName), When = author.When };
    }

    /// <summary>We do not return draft cases as a default behaviour either when</summary>
    /// <remarks>Change this constant to true if you want to include draft cases by default</remarks>
    private const bool DEFAULT_INCLUDE_DRAFTS = false; // We do not return draft cases as a default behaviour;

    public async Task<ResultSet<MyCasePartial>> GetCases(UserActor user, ListOptions<GetMyCasesListFilter> options) {

        var filter = options.Filter;
        var includeData = filter is not null && filter.IncludeData == true;
        var dbCaseQueryable = DbContext.Cases
            .AsQueryable()
            // the cases the user owns, co-owns at any permission, or created
            .Where(DbCase.OwnerAccessPredicate(user.Id, ContactPermission.Reader))
            // the customer does not reach a case of the Managed channel, as in GetCaseById
            .Where(DbCase.CustomerChannelPredicate())
            .Where(p => p.PublicCheckpoint.CheckpointType.Status != CaseStatus.Deleted);
        dbCaseQueryable = WhereMetadata(dbCaseQueryable, filter?.Metadata);

        // IncludeDrafts does not have value or IncludeDrafts is false.
        // If IncludeDrafts is true we return both draft and non draft cases

        bool includeDrafts = DEFAULT_INCLUDE_DRAFTS; // Start with the default behaviour;
        if (filter?.IncludeDrafts is bool includeDraftsFilter) {
            includeDrafts = includeDraftsFilter; // override the default behaviour if IncludeDrafts has value
        }
        if (!includeDrafts) {   // apply the filter to exclude drafts when IncludeDrafts is not true
            dbCaseQueryable = dbCaseQueryable.Where(p => !p.Draft);
        }

        foreach (var tag in filter?.CaseTypeTags ?? []) {
            // If there are more than 1 tag, the linq will be translated into "WHERE [Tag] LIKE %tag1% AND [Tag] LIKE %tag2% ..."
            dbCaseQueryable = dbCaseQueryable.Where(dbCase => EF.Functions.Like(dbCase.CaseType.Tags, $"%{tag}%"));
        }

        // filter by Reference Number
        if (filter?.ReferenceNumbers is { Length: > 0 } referenceNumbers) {
            var expressions = referenceNumbers.Select<string, Expression<Func<DbCase, bool>>>(referenceNumber => c => c.ReferenceNumber == referenceNumber);
            // Aggregate the expressions with OR that resolves to SQL: dbCase.PublicCheckpoint.CheckpointType.Code == checkpoint1 OR == checkpoint2 etc
            var aggregatedExpression = expressions.Aggregate((expression, next) => {
                var orExp = Expression.OrElse(expression.Body, Expression.Invoke(next, expression.Parameters));
                return Expression.Lambda<Func<DbCase, bool>>(orExp, expression.Parameters);
            });
            dbCaseQueryable = dbCaseQueryable.Where(aggregatedExpression);
        }

        // filter Statuses
        if (filter?.Statuses is { Length: > 0 } statuses) {
            var expressions = statuses.Select<CaseStatus, Expression<Func<DbCase, bool>>>(status => c => c.PublicCheckpoint.CheckpointType.Status == status);
            // Aggregate the expressions with OR that resolves to SQL: dbCase.PublicCheckpoint.CheckpointType.Status == status1 OR == status2 etc
            var aggregatedExpression = expressions.Aggregate((expression, next) => {
                var orExp = Expression.OrElse(expression.Body, Expression.Invoke(next, expression.Parameters));
                return Expression.Lambda<Func<DbCase, bool>>(orExp, expression.Parameters);
            });
            dbCaseQueryable = dbCaseQueryable.Where(aggregatedExpression);
        }

        // filter CreatedFrom
        if (filter?.CreatedFrom is DateTimeOffset createdFrom) {
            dbCaseQueryable = dbCaseQueryable.Where(c => c.CreatedBy.When >= createdFrom);
        }
        // filter CreatedTo
        if (filter?.CreatedTo is DateTimeOffset createdTo) {
            dbCaseQueryable = dbCaseQueryable.Where(c => c.CreatedBy.When < createdTo.AddDays(1));
        }
        // filter CompletedFrom
        if (filter?.CompletedFrom is DateTimeOffset completedFrom) {
            dbCaseQueryable = dbCaseQueryable.Where(c => c.CompletedBy != null && c.CompletedBy.When != null && c.CompletedBy.When >= completedFrom);
        }
        // filter CompletedTo
        if (filter?.CompletedTo is DateTimeOffset completedTo) {
            dbCaseQueryable = dbCaseQueryable.Where(c => c.CompletedBy != null && c.CompletedBy.When != null && c.CompletedBy.When < completedTo.AddDays(1));
        }

        // filter by Checkpoint Code
        if (filter?.Checkpoints is { Length: > 0 } checkpoints) {
            var expressions = checkpoints.Select<string, Expression<Func<DbCase, bool>>>(checkpoint => c => c.PublicCheckpoint.CheckpointType.Code == checkpoint);
            // Aggregate the expressions with OR that resolves to SQL: dbCase.PublicCheckpoint.CheckpointType.Code == checkpoint1 OR == checkpoint2 etc
            var aggregatedExpression = expressions.Aggregate((expression, next) => {
                var orExp = Expression.OrElse(expression.Body, Expression.Invoke(next, expression.Parameters));
                return Expression.Lambda<Func<DbCase, bool>>(orExp, expression.Parameters);
            });
            dbCaseQueryable = dbCaseQueryable.Where(aggregatedExpression);
        }

        // filter CaseTypeCodes
        if (filter?.CaseTypeCodes is { Length: > 0 } caseTypeCodes) {
            dbCaseQueryable = dbCaseQueryable.Where(c => caseTypeCodes.Contains(c.CaseType.Code));
        }
        var term = options.Search?.Trim().ToLower();
        if (!string.IsNullOrWhiteSpace(term) && term.Length > 2) {
            if (Guid.TryParse(term, out var guidTerm)) {
                dbCaseQueryable = dbCaseQueryable.Where(x => x.Id == guidTerm);
            } else {
                dbCaseQueryable = dbCaseQueryable.Where(x => (x.Owner.FullName != null && EF.Functions.Like(x.Owner.FullName.ToLower(), $"%{term}%")) ||
                                         (x.Owner.UserId != null && EF.Functions.Like(x.Owner.UserId.ToLower(), $"%{term}%")) ||
                                         (x.Owner.Tin != null && EF.Functions.Like(x.Owner.Tin.ToLower(), $"%{term}%")) ||
                                         (x.ReferenceNumber != null && EF.Functions.Like(x.ReferenceNumber.ToLower(), $"%{term}%")));
            }
        }

        var myCasePartialQueryable = from c in dbCaseQueryable
                                     let reason = c.Approvals.OrderByDescending(a => a.CreatedBy.When).FirstOrDefault()
                                     let reasonMessage = reason != null && reason.Committed && reason.Action == Approval.Reject
                                         ? _caseSharedResourceService.GetLocalizedHtmlString(reason.Reason!)
                                         : string.Empty
                                     select new MyCasePartial {
                                         Id = c.Id,
                                         ReferenceNumber = c.ReferenceNumber,
                                         RelationKey = c.RelationKey,
                                         Created = c.CreatedBy.When,
                                         CaseTypeCode = c.CaseType.Code,
                                         CheckpointType = new CheckpointType {
                                             Status = c.PublicCheckpoint.CheckpointType.Status,
                                             Code = c.PublicCheckpoint.CheckpointType.Code,
                                             Title = c.PublicCheckpoint.CheckpointType.Title,
                                             Description = c.PublicCheckpoint.CheckpointType.Description,
                                             Translations = c.PublicCheckpoint.CheckpointType.Translations
                                         },
                                         Metadata = c.Metadata,
                                         Message = reasonMessage,
                                         Translations = c.CaseType.Translations,
                                         Data = includeData ? c.Data.Data : null
                                     };
        // sorting option
        if (string.IsNullOrEmpty(options.Sort)) {
            options.Sort = $"{nameof(MyCasePartial.Created)}-";
        }

        if (filter?.Data != null) {
            // Execute the query with all the previous "my cases" filters and 
            // select the case Ids
            var caseIds = await dbCaseQueryable.Select(x => x.Id).ToListAsync();

            // For those Ids, execute a second query to filter the cases by caseData json filter
            var caseData = await DbContext.CaseData
                .AsNoTracking()
                .Where(filter.Data)
                .Where(x => caseIds.Contains(x.CaseId))
                .Select(x => x.CaseId)
                .ToListAsync();

            // update the initial queryable, to execute (again) but with paging results
            myCasePartialQueryable = myCasePartialQueryable.Where(x => caseData.Contains(x.Id));
        }

        // Execute the query to the sql 
        var result = await myCasePartialQueryable.ToResultSetAsync(options);

        // translate
        for (var i = 0; i < result.Items.Length; i++) {
            result.Items[i] = result.Items[i].Translate(CultureInfo.CurrentCulture.TwoLetterISOLanguageName, true);
        }

        return result;
    }

    public async Task<CaseTypePartial> GetCaseType(string caseTypeCode) {
        if (caseTypeCode == null) throw new ArgumentNullException(nameof(caseTypeCode));
        var dbCaseType = await GetCaseTypeInternal(caseTypeCode);
        if (dbCaseType == null) {
            throw new BusinessException("Case type not found."); // todo  proper exception & handle from problemConfig (NotFound)
        }

        var caseType = new CaseTypePartial {
            Code = dbCaseType.Code,
            DataSchema = GetSingleOrMultiple(SchemaSelector, dbCaseType.DataSchema)!,
            Layout = GetSingleOrMultiple(SchemaSelector, dbCaseType.Layout),
            LayoutTranslations = dbCaseType.LayoutTranslations,
            Title = dbCaseType.Title,
            Order = dbCaseType.Order,
            Translations = dbCaseType.Translations
        };

        caseType = TranslateCaseType(caseType, CultureInfo.CurrentCulture.TwoLetterISOLanguageName, true);

        return caseType;
    }

    public async Task<ResultSet<CaseTypePartial>> GetCaseTypes(ListOptions<GetMyCaseTypesListFilter> options) {
        var caseTypesQueryable = DbContext.CaseTypes
            .AsQueryable();

        foreach (var tag in options.Filter?.CaseTypeTags ?? []) {
            // If there are more than 1 tag, the linq will be translated into "WHERE [Tag] LIKE %tag1% AND [Tag] LIKE %tag2% ..."
            caseTypesQueryable = caseTypesQueryable.Where(caseType => EF.Functions.Like(caseType.Tags, $"%{tag}%"));
        }

        var caseTypes = await caseTypesQueryable
            .OrderBy(x => x.Category == null ? null : x.Category.Order)
            .ThenBy(x => x.Order)
            .Select(dbCaseType => new CaseTypePartial {
                Id = dbCaseType.Id,
                Title = dbCaseType.Title,
                Description = dbCaseType.Description,
                Category = dbCaseType.Category == null ? null : new Category {
                    Id = dbCaseType.Category.Id,
                    Name = dbCaseType.Category.Name!,
                    Description = dbCaseType.Category.Description,
                    Order = dbCaseType.Category.Order,
                    Translations = dbCaseType.Category.Translations
                },
                DataSchema = GetSingleOrMultiple(SchemaSelector, dbCaseType.DataSchema)!,
                Layout = GetSingleOrMultiple(SchemaSelector, dbCaseType.Layout),
                LayoutTranslations = dbCaseType.LayoutTranslations,
                Code = dbCaseType.Code,
                Order = dbCaseType.Order,
                Translations = dbCaseType.Translations
            })
            .ToListAsync();
        TranslateCaseTypes(caseTypes);
        return caseTypes.ToResultSet();
    }

    /// <inheritdoc/>
    public async Task<ResultSet<CaseCoOwnerBase>> GetCoOwners(Guid caseId) {
        var cases = DbContext.Cases.Where(DbCase.CustomerChannelPredicate());
        var coOwners = await DbContext.CaseCoOwners
            .AsNoTracking()
            .Where(x => x.CaseId == caseId && cases.Any(c => c.Id == x.CaseId))
            .OrderBy(x => x.AddedBy.When)
            .Select(x => new CaseCoOwnerBase {
                UserId = x.UserId,
                FirstName = x.FirstName,
                LastName = x.LastName,
                Permission = x.Permission
            })
            .ToListAsync();
        return coOwners.ToResultSet();
    }

    private void TranslateCaseTypes(List<CaseTypePartial> caseTypes) {
        for (var i = 0; i < caseTypes.Count; i++) {
            caseTypes[i] = TranslateCaseType(caseTypes[i], CultureInfo.CurrentCulture.TwoLetterISOLanguageName, true);
            if (caseTypes[i].Category is not null) {
                caseTypes[i].Category = caseTypes[i].Category!.Translate(CultureInfo.CurrentCulture.TwoLetterISOLanguageName, includeTranslations: true);
            }
        }
    }

    private CaseTypePartial TranslateCaseType(CaseTypePartial caseTypePartial, string culture, bool includeTranslations) {
        var caseType = caseTypePartial.Translate(culture, includeTranslations);
        caseType.Layout = _jsonTranslationService.Translate(caseType.Layout, caseTypePartial.LayoutTranslations, CultureInfo.CurrentCulture.TwoLetterISOLanguageName);
        caseType.DataSchema = _jsonTranslationService.Translate(caseType.DataSchema, caseTypePartial.LayoutTranslations, CultureInfo.CurrentCulture.TwoLetterISOLanguageName)!;
        return caseType;
    }
}