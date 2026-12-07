import { Component, computed, input } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { AttachmentScanStatus } from 'src/app/core/services/cases-api.service';
import { scanBlock } from 'src/app/shared/services/attachment-scan';

/** The antivirus scan status of an attachment that cannot be opened. Renders nothing for an attachment that can. */
@Component({
  selector: 'app-scan-badge',
  imports: [TranslatePipe],
  // no box of its own: the badge is laid out by the parent of the host
  host: { class: 'contents' },
  template: `
    @let blocked = blockedBy();
    @if (blocked) {
      <span class="badge badge-sm shrink-0" [attr.title]="description() || null" [class.badge-warning]="blocked === Pending" [class.badge-error]="blocked !== Pending">
        {{ ('attachmentScanStatus.' + blocked) | translate }}
      </span>
    }
  `
})
export class ScanBadgeComponent {
  /** The scan status of the attachment. */
  public readonly status = input<AttachmentScanStatus | undefined>();
  /** What the scanner reported, shown as a tooltip. */
  public readonly description = input<string | undefined>();

  protected readonly Pending = AttachmentScanStatus.Pending;
  protected readonly blockedBy = computed(() => scanBlock(this.status()));
}
