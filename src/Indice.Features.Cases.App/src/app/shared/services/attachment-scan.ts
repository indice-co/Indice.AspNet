import { settings } from 'src/app/core/models/settings';
import { AttachmentScanStatus } from 'src/app/core/services/cases-api.service';

/**
 * The antivirus scan status that keeps an attachment from being opened, if any: a status other than safe, while the API scans
 * the attachments (`CasesUIOptions.AttachmentScanningEnabled`). The API refuses these downloads with 409.
 */
export function scanBlock(status: AttachmentScanStatus | undefined): AttachmentScanStatus | undefined {
  return settings.attachmentScanningEnabled && status && status !== AttachmentScanStatus.Safe ? status : undefined;
}
