import { Component, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { TranslatePipe } from '@ngx-translate/core';
import { AssignCoOwnerRequest, CaseCoOwner, CasesApiService, ContactMeta, ContactPermission } from 'src/app/core/services/cases-api.service';
import { DIALOG_DATA, DialogRef } from 'src/app/ui/dialog/dialog-ref';
import { CONTACT_PERMISSIONS } from '../../contact-permissions';

export interface CoOwnerPermissionDialogData {
  caseId: string;
  coOwner: CaseCoOwner;
  /** The name the co-owner is listed with. */
  name: string;
}

/** Changes what a co-owner can do on a case. Nothing is saved before the save button; closes with `true` once saved. */
@Component({
  selector: 'app-co-owner-permission-dialog',
  imports: [DatePipe, TranslatePipe],
  template: `
    <form (submit)="$event.preventDefault(); save()">
      <h3 class="text-lg font-semibold">{{ 'customerAccess.edit.title' | translate }}</h3>
      <div class="mt-3 min-w-0 text-sm">
        <span class="block break-words font-medium">{{ data.name }}</span>
        <span class="docket block break-all text-base-content/70">{{ data.coOwner.userId }}</span>
        @if (data.coOwner.tin) {
          <span class="block text-base-content/70">{{ 'cases.searchContact.taxId' | translate }}: <span class="docket">{{ data.coOwner.tin }}</span></span>
        }
        @if (data.coOwner.addedBy; as addedBy) {
          <span class="mt-0.5 block text-xs text-base-content/60">
            {{ 'customerAccess.addedBy' | translate: { name: addedBy.name || addedBy.email || addedBy.id } }}
            @if (addedBy.when) { · {{ addedBy.when | date: 'dd/MM/yyyy, HH:mm' }} }
          </span>
        }
      </div>
      <label class="mt-4 block">
        <span class="mb-1 block text-sm font-medium">{{ 'customerAccess.permission' | translate }}</span>
        <select class="select w-full" name="permission" [disabled]="saving()" (change)="permission.set($any($event.target).value)">
          @for (option of permissions; track option.value) {
            <option [value]="option.value" [selected]="option.value === permission()">{{ option.label | translate }}</option>
          }
        </select>
      </label>
      <div class="modal-action">
        <button type="button" class="btn btn-ghost" (click)="ref.close(false)">{{ 'common.cancel' | translate }}</button>
        <button type="submit" class="btn btn-primary" [disabled]="permission() === current || saving()">
          @if (saving()) { <span class="loading loading-spinner loading-xs"></span> }
          {{ 'common.save' | translate }}
        </button>
      </div>
    </form>
  `
})
export class CoOwnerPermissionDialogComponent {
  private readonly _api = inject(CasesApiService);
  protected readonly data = inject<CoOwnerPermissionDialogData>(DIALOG_DATA);
  protected readonly ref = inject<DialogRef<boolean>>(DialogRef);

  protected readonly permissions = CONTACT_PERMISSIONS;
  /** A co-owner without a permission is a reader, as on the server. */
  protected readonly current = this.data.coOwner.permission ?? ContactPermission.Reader;
  protected readonly permission = signal(this.current);
  protected readonly saving = signal(false);

  protected save(): void {
    if (this.permission() === this.current || this.saving()) {
      return;
    }
    const { caseId, coOwner } = this.data;
    this.saving.set(true);
    // the server updates the co-owner with this user id; the contact details go along unchanged
    const contact = new ContactMeta({
      userId: coOwner.userId,
      reference: coOwner.reference,
      firstName: coOwner.firstName,
      lastName: coOwner.lastName,
      tin: coOwner.tin
    });
    this._api.assignCoOwner(caseId, new AssignCoOwnerRequest({ coOwner: contact, permission: this.permission() }))
      .subscribe({
        next: () => this.ref.close(true),
        // the problem details interceptor reports the failure
        error: () => this.saving.set(false)
      });
  }
}
