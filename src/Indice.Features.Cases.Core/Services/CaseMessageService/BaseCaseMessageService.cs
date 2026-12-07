using Indice.Features.Cases.Core.Services.Abstractions;
using Microsoft.EntityFrameworkCore;
using Indice.Features.Cases.Core.Data;
using Indice.Features.Cases.Core.Data.Models;
using Indice.Features.Cases.Core.Models;
using Indice.Features.Cases.Core.Events;
using Indice.Events;
using Indice.Types;
using Indice.Services;
using Microsoft.Extensions.Options;

namespace Indice.Features.Cases.Core.Services.CaseMessageService;

internal abstract class BaseCaseMessageService
{
    protected CasesDbContext DbContext { get; }
    protected CasesOptions Options { get; }
    private readonly IPlatformEventService _platformEventService;
    private readonly ISchemaValidator _schemaValidator;
    private readonly ICaseAttachmentScanService _scanService;
    private readonly ICaseAttachmentScanner? _scanner;
    private readonly IFileService? _fileService;

    protected BaseCaseMessageService(
        CasesDbContext dbContext,
        IPlatformEventService platformEventService,
        ISchemaValidator schemaValidator,
        IOptions<CasesOptions> options,
        ICaseAttachmentScanService scanService,
        ICaseAttachmentScanner? scanner = null,
        IFileService? fileService = null) {
        DbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        Options = options.Value;
        _platformEventService = platformEventService ?? throw new ArgumentNullException(nameof(platformEventService));
        _schemaValidator = schemaValidator ?? throw new ArgumentNullException(nameof(schemaValidator));
        _scanService = scanService ?? throw new ArgumentNullException(nameof(scanService));
        _scanner = scanner;
        _fileService = fileService;
    }

    protected async Task<Guid?> SendInternal(DbCase @case, Message message, AuditMeta createdBy, bool isCustomerComment = false) {
        Guid? attachmentId = null;
        DbAttachment? newAttachment = null;
        var caseId = @case.Id;
        ArgumentNullException.ThrowIfNull(message);
        if (message.FileStreamAccessor == null && message.CheckpointTypeName == null && message.Comment == null && message.Data is null) {
            return attachmentId;
        }

        var caseType = await DbContext.CaseTypes.FindAsync(@case.CaseTypeId);
        if (caseType == null) throw new ArgumentNullException(nameof(caseType));

        await _platformEventService.Publish(new CaseMessageCreatedEvent(caseId, message));

        var newCheckpointType = await DbContext.CheckpointTypes
            .AsQueryable()
            .SingleOrDefaultAsync(x => x.Code == message.CheckpointTypeName && x.CaseTypeId == caseType.Id);

        if (!string.IsNullOrWhiteSpace(message.CheckpointTypeName) && newCheckpointType == null) {
            throw new BusinessException($"Invalid checkpoint. Not checkpoint was found for the current case with name {message.CheckpointTypeName}.");
        }

        if (message.ReplyToCommentId is Guid replyToCommentId) {
            var exists = await DbContext.Comments.AsQueryable().AnyAsync(x => x.CaseId == caseId && x.Id == replyToCommentId && (!isCustomerComment || !x.Private));
            if (!exists) {
                throw new BusinessException("Invalid reply to comment id. No accessible comment was found on the current case.");
            }
        }
        if (message.AttachmentId is Guid existingAttachmentId &&
            !await DbContext.Attachments.AnyAsync(x => x.Id == existingAttachmentId && x.CaseId == caseId)) {
            throw new BusinessException("Invalid attachment id. Not found on the current case.");
        }

        if (message.FileStreamAccessor == null && message.CheckpointTypeName == null && message.Data is null) {
            await AddComment(createdBy, caseId, message.Comment, message.ReplyToCommentId, message.PrivateComment, message.AttachmentId, isCustomerComment);
        } else if (message.FileStreamAccessor != null && message.CheckpointTypeName == null) {
            newAttachment = await AddAttachment(createdBy, @case, message.Comment, message.FileName!, message.FileStreamAccessor!);
            attachmentId = newAttachment.Id;
        } else if (message.FileStreamAccessor == null && message.CheckpointTypeName != null) {
            //TODO: if message has both Data and Checkpoint name, then Data does not save (check 64 line)
            
            await AddCheckpoint(createdBy, @case, newCheckpointType!);
            if (!string.IsNullOrWhiteSpace(message.Comment)) {
                message.PrivateComment ??= newCheckpointType!.Private;
                await AddComment(createdBy, caseId, message.Comment, message.ReplyToCommentId, message.PrivateComment);
            }
        } else if (message.Data is not null) {
            await AddCaseData(createdBy, @case, message.Data);
            if (!string.IsNullOrWhiteSpace(message.Comment)) {
                await AddComment(createdBy, caseId, message.Comment, message.ReplyToCommentId, message.PrivateComment);
            }
        } else {
            await AddCheckpoint(createdBy, @case, newCheckpointType!);
            newAttachment = await AddAttachment(createdBy, @case, string.Empty, message.FileName!, message.FileStreamAccessor!);
            attachmentId = newAttachment.Id;
        }
        
        if (!string.IsNullOrEmpty(message.CheckpointTypeName)) {
            if (!message.PrivateComment.HasValue) {
                message.PrivateComment = newCheckpointType!.Private;
            }
            var suffix = $"Setting case to '{newCheckpointType!.Code}'";
            message.Comment = string.IsNullOrEmpty(message.Comment) ? suffix : $"{message.Comment}. {suffix}";
        }

        await DbContext.SaveChangesAsync();
        await _platformEventService.Publish(new CaseMessageSentEvent(caseId, message));
        if (newAttachment is not null) {
            await _platformEventService.Publish(new CaseAttachmentAddedEvent {
                CaseId = caseId,
                AttachmentId = newAttachment.Id,
                FileName = newAttachment.Name,
                ContentType = newAttachment.ContentType,
                ContentLength = newAttachment.ContentLength,
                ScanStatus = newAttachment.ScanStatus
            });
            // The in-process scan is optional: without a registered scanner the status comes from outside, through the scan service or the scan status endpoint.
            if (_scanner is not null && Options.AttachmentScanning.Enabled) {
                CaseAttachmentScanResult result;
                try {
                    result = await _scanner.Scan(new CaseAttachmentScanRequest {
                        CaseId = caseId,
                        AttachmentId = newAttachment.Id,
                        Path = _fileService is null ? null : newAttachment.GetPath(),
                        FileName = newAttachment.Name,
                        ContentType = newAttachment.ContentType,
                        ContentLength = newAttachment.ContentLength,
                        Content = message.FileStreamAccessor!
                    });
                } catch (Exception exception) {
                    // The attachment is already stored, so a scanner that throws must not fail the upload. The failure is recorded on the attachment.
                    result = new CaseAttachmentScanResult { Status = AttachmentScanStatus.ScanFailed, Description = exception.Message };
                }
                // A scanner that answers later leaves the attachment pending. A result goes through the scan service, as the one of the scan status endpoint does.
                if (result.Status != AttachmentScanStatus.Pending) {
                    await _scanService.SetStatus(newAttachment.Id, result.Status, _scanner.GetType().Name, result.Description);
                }
            }
        }
        return attachmentId;
    }

    private async Task AddComment(AuditMeta createdBy, Guid caseId, string? text, Guid? replyToCommentId, bool? @private, Guid? attachmentId = null, bool isCustomer = false) {
        var newComment = new DbComment {
            IsCustomer = isCustomer,
            Private = isCustomer ? false : @private ?? true,
            CaseId = caseId,
            Text = text,
            ReplyToCommentId = replyToCommentId,
            AttachmentId = attachmentId,
            CreatedBy = createdBy
        };

        await DbContext.Comments.AddAsync(newComment);
    }

    private async Task<DbAttachment> AddAttachment(AuditMeta createdBy, DbCase @case, string? comment, string fileName, Func<Stream> fileStreamAccessor) {
        // A new attachment is pending, whether scanning is enabled or not.
        var attachment = new DbAttachment(@case.Id);
        var stream = fileStreamAccessor();
        // When a file service is configured only the metadata are stored in the database.
        attachment.PopulateFrom(fileName, stream, saveData: _fileService is null);
        if (_fileService is not null) {
            stream.Seek(0, SeekOrigin.Begin);
            await _fileService.SaveAsync(attachment.GetPath(), stream, attachment.ContentType);
        }
        DbContext.Attachments.Add(attachment);
        @case.Attachments.Add(attachment);
        var link = new CasesAttachmentLink {
            Id = attachment.Id,
            FileGuid = attachment.Guid,
            Size = attachment.ContentLength,
            ContentType = attachment.ContentType,
            Label = attachment.Name,
            //PermaLink = $"/api/requests/{requestId}/files/{(Base64Id)attachment.Guid}"
        };
        var commentEntity = new DbComment {
            CreatedBy = createdBy,
            CaseId = @case.Id,
            Private = true,
            AttachmentId = attachment.Id,
            Text = comment ?? $"{link.Label} {link.SizeText}"
        };
        await DbContext.Comments.AddAsync(commentEntity);
        return attachment;
    }

    private async Task AddCheckpoint(AuditMeta createdBy, DbCase @case, DbCheckpointType checkpointType) {
        ArgumentNullException.ThrowIfNull(checkpointType);
        var checkpoint = await DbContext.Checkpoints
            .Include(p => p.CheckpointType)
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == @case.CheckpointId);

        // If the new checkpoint is the same as the last attempt, only add the comment. 
        if (checkpoint != null && checkpoint.CheckpointType.Code == checkpointType.Code) {
            return;
        }

        // Else continue to change the checkpoint.
        if (checkpoint != null) {
            checkpoint.CompletedDate = DateTimeOffset.UtcNow;
        }

        var nextCheckpoint = new DbCheckpoint {
            CaseId = @case.Id,
            CheckpointTypeId = checkpointType.Id,
            CreatedBy = createdBy
        };

        if (!checkpointType.Private) {
            @case.PublicCheckpointId = nextCheckpoint.Id;
        }

        if (checkpointType.Status == CaseStatus.Completed && @case.CompletedBy is null) {
            @case.CompletedBy = createdBy;
            // fast-forward public data Id
            @case.PublicDataId = @case.DataId;
            // force remove assignment (if any)
            @case.AssignedTo = null;
        }

        @case.CheckpointId = nextCheckpoint.Id;
        @case.Checkpoints.Add(nextCheckpoint);
        await DbContext.Checkpoints.AddAsync(nextCheckpoint);
    }

    private async Task AddCaseData(AuditMeta createdBy, DbCase @case, dynamic data) {
        if (data is null) throw new ArgumentNullException(nameof(data));

        // Validate data against case type json schema, only when schema is present
        if (@case.CaseType.DataSchema is not null && !_schemaValidator.IsValid(@case.CaseType.DataSchema, (object)data)) {
            throw new BusinessException("Data validation error.");
        }

        var newDataVersion = new DbCaseData {
            Case = @case,
            CreatedBy = createdBy,
            Data = data
        };

        @case.DataId = newDataVersion.Id;
        
        // Update checkpoint data
        await DbContext.CaseData.AddAsync(newDataVersion);
    }
}