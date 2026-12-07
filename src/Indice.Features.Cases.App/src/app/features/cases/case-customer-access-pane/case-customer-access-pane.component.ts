import { Component, computed, inject, input, linkedSignal, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { LucideTriangleAlert, LucideUserPlus } from '@lucide/angular';
import { CaseDetailsService } from 'src/app/core/services/case-details.service';
import { AssignCoOwnerRequest, CasesApiService, Contact, ContactMeta, ContactPermission } from 'src/app/core/services/cases-api.service';
import { SearchContactComponent } from 'src/app/shared/components/search-contact/search-contact.component';
import { EmptyStateComponent } from 'src/app/ui/list/empty-state.component';
import { SidePaneLayoutComponent, SidePaneService } from 'src/app/ui/side-pane/side-pane';
import { ToastService } from 'src/app/ui/toast/toast.service';
import { CONTACT_PERMISSIONS } from '../contact-permissions';

/**
 * Side pane (administrators): adds a co-owner to a case, a customer that works on it next to its owner, with what the
 * co-owner can do on it. The co-owners are listed, changed and removed on the case details page.
 */
@Component({
  selector: 'app-case-customer-access-pane',
  imports: [TranslatePipe, EmptyStateComponent, SearchContactComponent, SidePaneLayoutComponent, LucideTriangleAlert, LucideUserPlus],
  template: `
    <app-side-pane-layout [title]="'customerAccess.add.title' | translate" [subtitle]="'customerAccess.add.hint' | translate">
      @if (case(); as caseModel) {
        <app-search-contact [caseTypeCode]="caseModel.caseType?.code" (selectedContact)="contact.set($event)" />
        @if (contact()) {
          @if (addBlocked(); as reason) {
            <p role="alert" class="mt-4 rounded-box bg-warning/15 px-4 py-3 text-sm">{{ reason | translate }}</p>
          } @else {
            <label class="mt-4 block">
              <span class="mb-1 block text-sm font-medium">{{ 'customerAccess.permission' | translate }}</span>
              <select class="select w-full" [disabled]="saving()" (change)="permission.set($any($event.target).value)">
                @for (option of permissions; track option.value) {
                  <option [value]="option.value" [selected]="option.value === permission()">{{ option.label | translate }}</option>
                }
              </select>
            </label>
          }
        }
      } @else if (caseResource.error()) {
        <app-empty-state [title]="'caseDetails.loadError.title' | translate" [message]="'caseDetails.loadError.message' | translate">
          <svg icon lucideTriangleAlert class="size-6"></svg>
          <button actions type="button" class="btn btn-sm" (click)="caseResource.reload()">{{ 'common.retry' | translate }}</button>
        </app-empty-state>
      } @else {
        <div class="skeleton h-11 w-full"></div>
      }
      <div footer class="flex justify-end gap-2 border-t border-base-300 px-6 py-4">
        <button type="button" class="btn btn-ghost" (click)="pane.close()">{{ 'common.cancel' | translate }}</button>
        <button type="button" class="btn btn-primary" [disabled]="!canAdd() || saving()" (click)="add()">
          @if (saving()) { <span class="loading loading-spinner loading-xs"></span> } @else { <svg lucideUserPlus class="size-4"></svg> }
          {{ 'customerAccess.add.action' | translate }}
        </button>
      </div>
    </app-side-pane-layout>
  `
})
export class CaseCustomerAccessPaneComponent {
  private readonly _api = inject(CasesApiService);
  private readonly _caseDetails = inject(CaseDetailsService);
  private readonly _toast = inject(ToastService);
  protected readonly pane = inject(SidePaneService);

  /** The case that gets the co-owner (`case-customer-access;caseId=X`). */
  public readonly caseId = input.required<string>();

  protected readonly permissions = CONTACT_PERMISSIONS;
  protected readonly caseResource = rxResource({
    params: () => this.caseId(),
    stream: ({ params }) => this._api.getCaseById(params)
  });
  protected readonly case = computed(() => this.caseResource.hasValue() ? this.caseResource.value() : undefined);

  /** The contact picked to become a co-owner. */
  protected readonly contact = linkedSignal<string, Contact | undefined>({ source: this.caseId, computation: () => undefined });
  protected readonly permission = linkedSignal<string, ContactPermission>({ source: this.caseId, computation: () => ContactPermission.Reader });
  /** Translation key of why the picked contact cannot be added, if it cannot. */
  protected readonly addBlocked = computed(() => {
    const userId = this.contact()?.userId;
    if (!userId) {
      return 'customerAccess.add.noUserId';
    }
    // `ownerId` is the customer reference of the owner; `userId` is the user to compare with
    if (sameUser(userId, this.case()?.userId)) {
      return 'customerAccess.add.isOwner';
    }
    return (this.case()?.coOwners ?? []).some(coOwner => sameUser(userId, coOwner.userId)) ? 'customerAccess.add.alreadyCoOwner' : undefined;
  });
  protected readonly canAdd = computed(() => !!this.case() && !!this.contact() && !this.addBlocked());
  protected readonly saving = signal(false);

  protected async add(): Promise<void> {
    const contact = this.contact();
    if (!contact || !this.canAdd() || this.saving()) {
      return;
    }
    const caseId = this.caseId();
    const coOwner = new ContactMeta({
      userId: contact.userId,
      reference: contact.reference,
      firstName: contact.firstName,
      lastName: contact.lastName,
      tin: contact.tin
    });
    this.saving.set(true);
    try {
      await firstValueFrom(this._api.assignCoOwner(caseId, new AssignCoOwnerRequest({ coOwner, permission: this.permission() })));
      this._toast.success('toasts.success.title', 'customerAccess.added');
      this._caseDetails.notifyCaseChanged(caseId);
      this.pane.close();
    } catch {
      // the problem details interceptor reports the failure
    } finally {
      this.saving.set(false);
    }
  }
}

/** User ids are compared ignoring case, as the server does. */
function sameUser(a: string | undefined, b: string | undefined): boolean {
  return !!a && !!b && a.toLowerCase() === b.toLowerCase();
}
