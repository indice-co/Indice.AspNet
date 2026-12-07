import { Component, inject, input, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { LucidePencil, LucidePlus, LucideTrash } from '@lucide/angular';
import { CaseDetailsService } from 'src/app/core/services/case-details.service';
import { CaseCoOwner, CasesApiService } from 'src/app/core/services/cases-api.service';
import { DialogService } from 'src/app/ui/dialog/dialog.service';
import { ToastService } from 'src/app/ui/toast/toast.service';
import { contactPermissionClass, contactPermissionLabel } from '../../contact-permissions';
import { CoOwnerPermissionDialogComponent, CoOwnerPermissionDialogData } from './co-owner-permission-dialog.component';

/**
 * The co-owners of a case with what each can do on it. Administrators also add co-owners (in a side pane), change the
 * permission of one and remove one; a change is saved only after it is confirmed.
 */
@Component({
  selector: 'app-case-customer-access',
  imports: [RouterLink, TranslatePipe, LucidePencil, LucidePlus, LucideTrash],
  host: { class: 'block' },
  template: `
    <section class="panel p-5">
      <div class="mb-3 flex items-start justify-between gap-2">
        <h2 class="text-sm font-semibold">{{ 'customerAccess.coOwners' | translate }}</h2>
        @if (addLink(); as link) {
          <a class="btn btn-ghost btn-xs btn-square -my-0.5 shrink-0" [routerLink]="link" queryParamsHandling="preserve"
            [title]="'customerAccess.add.title' | translate" [attr.aria-label]="'customerAccess.add.title' | translate">
            <svg lucidePlus class="size-3.5"></svg>
          </a>
        }
      </div>
      <ul class="space-y-2 text-sm">
        @for (coOwner of coOwners(); track coOwner.userId) {
          @let name = coOwnerName(coOwner);
          <li class="flex items-center gap-2">
            <span class="min-w-0 flex-1 break-words font-medium">{{ name }}</span>
            <span class="badge badge-sm shrink-0" [class]="permissionClass(coOwner.permission)">{{ permissionLabel(coOwner.permission) | translate }}</span>
            @if (addLink()) {
              <span class="-mr-1.5 flex shrink-0">
                <button type="button" class="btn btn-ghost btn-xs btn-square" [disabled]="!!removing()" (click)="edit(coOwner)"
                  [title]="'customerAccess.edit.title' | translate" [attr.aria-label]="('customerAccess.edit.title' | translate) + ': ' + name">
                  <svg lucidePencil class="size-3.5"></svg>
                </button>
                <button type="button" class="btn btn-ghost btn-xs btn-square text-error" [disabled]="!!removing()" (click)="remove(coOwner)"
                  [title]="'customerAccess.remove' | translate" [attr.aria-label]="('customerAccess.remove' | translate) + ': ' + name">
                  @if (removing() === coOwner.userId) { <span class="loading loading-spinner loading-xs"></span> } @else { <svg lucideTrash class="size-3.5"></svg> }
                </button>
              </span>
            }
          </li>
        } @empty {
          <li class="text-base-content/65">{{ 'customerAccess.noCoOwners' | translate }}</li>
        }
      </ul>
    </section>
  `
})
export class CaseCustomerAccessComponent {
  private readonly _api = inject(CasesApiService);
  private readonly _caseDetails = inject(CaseDetailsService);
  private readonly _dialog = inject(DialogService);
  private readonly _toast = inject(ToastService);

  public readonly caseId = input.required<string>();
  public readonly coOwners = input<CaseCoOwner[]>([]);
  /** Router link commands of the pane that adds a co-owner. Given for administrators only: it adds the plus next to the title and the edit and remove buttons of each co-owner. */
  public readonly addLink = input<any[]>();

  protected readonly permissionLabel = contactPermissionLabel;
  protected readonly permissionClass = contactPermissionClass;
  /** The user id of the co-owner being removed. */
  protected readonly removing = signal<string | undefined>(undefined);

  protected coOwnerName(coOwner: CaseCoOwner): string {
    return [coOwner.firstName, coOwner.lastName].filter(Boolean).join(' ') || coOwner.userId || '';
  }

  protected async edit(coOwner: CaseCoOwner): Promise<void> {
    const caseId = this.caseId();
    const data: CoOwnerPermissionDialogData = { caseId, coOwner, name: this.coOwnerName(coOwner) };
    const saved = await firstValueFrom(
      this._dialog.open<boolean, CoOwnerPermissionDialogData>(CoOwnerPermissionDialogComponent, { data, size: 'sm' }).closed,
      { defaultValue: false }
    );
    if (saved) {
      this.changed(caseId, 'customerAccess.updated');
    }
  }

  protected async remove(coOwner: CaseCoOwner): Promise<void> {
    const caseId = this.caseId();
    const confirmed = await firstValueFrom(this._dialog.confirm({
      title: 'customerAccess.remove',
      message: 'customerAccess.removeConfirm',
      messageParams: { name: this.coOwnerName(coOwner) },
      confirmLabel: 'customerAccess.remove',
      tone: 'danger'
    }), { defaultValue: false });
    if (!confirmed) {
      return;
    }
    this.removing.set(coOwner.userId);
    try {
      await firstValueFrom(this._api.removeCoOwnerFromCase(caseId, coOwner.userId!));
      this.changed(caseId, 'customerAccess.removed');
    } catch {
      // the problem details interceptor reports the failure
    } finally {
      this.removing.set(undefined);
    }
  }

  /** Tells the user, and the details page so that it reloads the co-owners. */
  private changed(caseId: string, message: string): void {
    this._toast.success('toasts.success.title', message);
    this._caseDetails.notifyCaseChanged(caseId);
  }
}
