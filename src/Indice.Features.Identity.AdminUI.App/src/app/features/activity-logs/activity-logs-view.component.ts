import { Component, OnInit, computed, inject, input, signal } from '@angular/core';
import { ActivatedRoute } from '@angular/router';
import { LucideActivity, LucideFlag, LucideRotateCcw, LucideSlidersHorizontal } from '@lucide/angular';
import { TranslatePipe } from '@ngx-translate/core';
import { ActivityLogEntry, ActivityLogSeverity, IdentityApiService, SubjectFilterMode } from 'src/app/core/services/identity-api.service';
import { StatusBadgeComponent } from 'src/app/ui/badges/badges';
import { DialogService } from 'src/app/ui/dialog/dialog.service';
import { EmptyStateComponent } from 'src/app/ui/list/empty-state.component';
import { ListState, toApiSort, toBool } from 'src/app/ui/list/list-state';
import { PaginationComponent } from 'src/app/ui/list/pagination.component';
import { SearchInputComponent } from 'src/app/ui/list/search-input.component';
import { SortHeaderComponent } from 'src/app/ui/list/sort-header.component';
import { LogDeviceComponent, LogIpComponent, LogTimeComponent, toDate, toDateInput } from '../sign-in-logs/log-parts';
import { ActivityLogDetailsComponent } from './activity-log-details.component';
import { ACTIVITY_LOG_SEVERITY_TONES } from './activity-log-severity';

/** Query params the activity log list reacts to (besides paging, sorting and `search`). */
const PARAMS = ['severity', 'succeeded', 'from', 'to', 'review', 'subject', 'subjectMode', 'action', 'category', 'resourceType', 'resourceId', 'application'];
const ADVANCED = ['subject', 'action', 'category', 'resourceType', 'resourceId', 'application'];

/**
 * Filterable activity log table. With `subject` set (a user id) it lists that user's entries only (as actor, as
 * affected resource, or both) and hides the subject column and filter. Clicking a row opens the entry details.
 */
@Component({
  selector: 'app-activity-logs-view',
  imports: [
    StatusBadgeComponent, EmptyStateComponent, PaginationComponent, SearchInputComponent, SortHeaderComponent,
    LogDeviceComponent, LogIpComponent, LogTimeComponent, LucideActivity, LucideFlag, LucideRotateCcw, LucideSlidersHorizontal, TranslatePipe
  ],
  host: { class: 'block' },
  template: `
    <div class="mb-3 flex flex-wrap items-end gap-2">
      <app-search-input class="w-full sm:w-64" [value]="list.search()" [placeholder]="'ActivityLogs.Filters.SearchPlaceholder' | translate" (search)="list.setSearch($event)" />
      <select class="select select-sm w-40" [attr.aria-label]="'ActivityLogs.Fields.Severity' | translate" [value]="list.params()['severity'] ?? ''"
        (change)="list.setParams({ severity: $any($event.target).value })">
        <option value="">{{ 'ActivityLogs.Filters.AllSeverities' | translate }}</option>
        @for (severity of severities; track severity) {
          <option [value]="severity">{{ ('ActivityLogs.Severities.' + severity) | translate }}</option>
        }
      </select>
      <select class="select select-sm w-36" [attr.aria-label]="'Logs.Filters.Outcome' | translate" [value]="list.params()['succeeded'] ?? ''"
        (change)="list.setParams({ succeeded: $any($event.target).value })">
        <option value="">{{ 'Logs.Filters.AllOutcomes' | translate }}</option>
        <option value="true">{{ 'Logs.Outcome.Succeeded' | translate }}</option>
        <option value="false">{{ 'Logs.Outcome.Failed' | translate }}</option>
      </select>
      <label class="input input-sm w-40" [title]="'Logs.Filters.FromDate' | translate">
        <span class="text-base-content/55">{{ 'Logs.Filters.From' | translate }}</span>
        <input type="date" [value]="dateValue('from')" (change)="list.setParams({ from: $any($event.target).value })" />
      </label>
      <label class="input input-sm w-40" [title]="'Logs.Filters.ToDate' | translate">
        <span class="text-base-content/55">{{ 'Logs.Filters.To' | translate }}</span>
        <input type="date" [value]="dateValue('to')" (change)="list.setParams({ to: $any($event.target).value })" />
      </label>
      @if (subject() || list.params()['subject']) {
        <select class="select select-sm w-44" [attr.aria-label]="'ActivityLogs.Filters.SubjectMode' | translate" [value]="list.params()['subjectMode'] ?? defaultSubjectMode()"
          (change)="list.setParams({ subjectMode: $any($event.target).value === defaultSubjectMode() ? null : $any($event.target).value })">
          <option value="Actor">{{ 'ActivityLogs.SubjectModes.Actor' | translate }}</option>
          <option value="Resource">{{ 'ActivityLogs.SubjectModes.Resource' | translate }}</option>
          <option value="Any">{{ 'ActivityLogs.SubjectModes.Any' | translate }}</option>
        </select>
      }
      <label class="label h-8 cursor-pointer gap-2 rounded-field border border-base-300 bg-base-100 px-3 text-sm text-base-content">
        <input type="checkbox" class="toggle toggle-xs toggle-warning" [checked]="list.params()['review'] === 'true'"
          (change)="list.setParams({ review: $any($event.target).checked ? 'true' : null })" />
        {{ 'Logs.Review.Marked' | translate }}
      </label>
      <button type="button" class="btn btn-ghost btn-sm" [class.btn-active]="showAdvanced()" (click)="showAdvanced.set(!showAdvanced())"
        [attr.aria-expanded]="showAdvanced()">
        <svg lucideSlidersHorizontal class="size-4"></svg>{{ 'ActivityLogs.Filters.MoreFilters' | translate }}
        @if (advancedCount()) { <span class="badge badge-xs badge-primary">{{ advancedCount() }}</span> }
      </button>
      @if (list.hasFilters()) {
        <button type="button" class="btn btn-ghost btn-sm" (click)="list.clearFilters()"><svg lucideRotateCcw class="size-4"></svg>{{ 'Common.Reset' | translate }}</button>
      }
    </div>
    @if (showAdvanced()) {
      <div class="mb-3 grid gap-2 rounded-box border border-base-300 bg-base-100 p-3 sm:grid-cols-2 lg:grid-cols-3">
        @if (!subject()) {
          <input class="input input-sm w-full" [placeholder]="'ActivityLogs.Filters.SubjectPlaceholder' | translate" [attr.aria-label]="'Logs.Fields.Subject' | translate" [value]="list.params()['subject'] ?? ''"
            (change)="list.setParams({ subject: $any($event.target).value.trim() })" />
        }
        <input class="input input-sm w-full" [placeholder]="'ActivityLogs.Fields.ActionName' | translate" [attr.aria-label]="'ActivityLogs.Fields.ActionName' | translate" [value]="list.params()['action'] ?? ''"
          (change)="list.setParams({ action: $any($event.target).value.trim() })" />
        <input class="input input-sm w-full" [placeholder]="'ActivityLogs.Fields.Category' | translate" [attr.aria-label]="'ActivityLogs.Fields.Category' | translate" [value]="list.params()['category'] ?? ''"
          (change)="list.setParams({ category: $any($event.target).value.trim() })" />
        <input class="input input-sm w-full" [placeholder]="'Logs.Fields.ResourceType' | translate" [attr.aria-label]="'Logs.Fields.ResourceType' | translate" [value]="list.params()['resourceType'] ?? ''"
          (change)="list.setParams({ resourceType: $any($event.target).value.trim() })" />
        <input class="input input-sm w-full font-mono" [placeholder]="'ActivityLogs.Fields.ResourceId' | translate" [attr.aria-label]="'ActivityLogs.Fields.ResourceId' | translate" [value]="list.params()['resourceId'] ?? ''"
          (change)="list.setParams({ resourceId: $any($event.target).value.trim() })" />
        <input class="input input-sm w-full font-mono" [placeholder]="'Logs.Filters.ClientId' | translate" [attr.aria-label]="'Logs.Filters.ApplicationId' | translate" [value]="list.params()['application'] ?? ''"
          (change)="list.setParams({ application: $any($event.target).value.trim() })" />
      </div>
    }

    <div class="panel">
      <div class="overflow-x-auto">
        <table class="table">
          <thead>
            <tr>
              <th app-sort-header [list]="list" field="createdAt">{{ 'Logs.Columns.When' | translate }}</th>
              @if (!subject()) { <th app-sort-header [list]="list" field="subjectName">{{ 'Logs.Fields.Subject' | translate }}</th> }
              <th app-sort-header [list]="list" field="actionName">{{ 'ActivityLogs.Fields.Action' | translate }}</th>
              <th app-sort-header [list]="list" field="severity">{{ 'ActivityLogs.Fields.Severity' | translate }}</th>
              <th app-sort-header [list]="list" field="category">{{ 'ActivityLogs.Fields.Category' | translate }}</th>
              <th app-sort-header [list]="list" field="resourceType">{{ 'ActivityLogs.Fields.Resource' | translate }}</th>
              <th>{{ 'Logs.Fields.Application' | translate }}</th>
              <th app-sort-header [list]="list" field="ipAddress">{{ 'Logs.Fields.IpAddress' | translate }}</th>
              <th>{{ 'Logs.Fields.Device' | translate }}</th>
            </tr>
          </thead>
          <tbody>
            @if (list.loading() && !list.items()?.length) {
              @for (row of [1, 2, 3, 4, 5]; track row) {
                <tr><td [attr.colspan]="columns()"><div class="skeleton h-4 w-full"></div></td></tr>
              }
            } @else {
              @for (entry of list.items(); track entry.id) {
                <tr class="cursor-pointer hover:bg-base-200/60" [class.opacity-60]="list.loading()" tabindex="0"
                  (click)="open(entry)" (keydown.enter)="open(entry)">
                  <td><app-log-time [value]="entry.createdAt" /></td>
                  @if (!subject()) {
                    <td class="max-w-44 truncate" [class.text-error]="entry.subjectUnknown" [title]="entry.subjectName ?? ''">{{ entry.subjectName || '—' }}</td>
                  }
                  <td class="max-w-80">
                    <div class="flex min-w-0 flex-col items-start gap-1">
                      <div class="flex max-w-full min-w-0 items-center gap-2">
                        <app-status-badge [tone]="entry.severity ? severityTones[entry.severity] : 'neutral'" [title]="entry.actionName ?? ''">
                          <span class="truncate">{{ entry.actionName || ((entry.succeeded ? 'Logs.Outcome.Succeeded' : 'Logs.Outcome.Failed') | translate) }}</span>
                        </app-status-badge>
                        @if (entry.review) {
                          <!-- shrink-0: in a wide (overflowing) table the column shrinks to min-content and the svg would collapse to 0px -->
                          <span class="inline-flex shrink-0 text-warning" role="img" [title]="'Logs.Review.Marked' | translate" [attr.aria-label]="'Logs.Review.Marked' | translate">
                            <svg lucideFlag class="size-3.5"></svg>
                          </span>
                        }
                      </div>
                      @if (entry.description) {
                        <span class="max-w-full truncate text-xs text-base-content/65" [title]="entry.description">{{ entry.description }}</span>
                      }
                    </div>
                  </td>
                  <td class="whitespace-nowrap">
                    @if (entry.severity) {
                      <app-status-badge [tone]="severityTones[entry.severity]">{{ ('ActivityLogs.Severities.' + entry.severity) | translate }}</app-status-badge>
                    } @else { — }
                  </td>
                  <td class="whitespace-nowrap">{{ entry.category || '—' }}</td>
                  <td class="max-w-56">
                    <div class="flex min-w-0 flex-col leading-tight">
                      <span class="truncate text-sm">{{ entry.resourceType || '—' }}</span>
                      @if (entry.resourceId) { <span class="truncate font-mono text-xs text-base-content/55" [title]="entry.resourceId">{{ entry.resourceId }}</span> }
                    </div>
                  </td>
                  <td class="max-w-44 truncate" [title]="entry.applicationId ?? ''">{{ entry.applicationName || entry.applicationId || '—' }}</td>
                  <td class="whitespace-nowrap"><app-log-ip [ip]="entry.ipAddress" [country]="entry.countryIsoCode" [location]="entry.location" compact /></td>
                  <td class="max-w-56">
                    <!-- min-w-40 keeps the column from collapsing when the table is squeezed; max-w-full keeps the content inside the cell -->
                    <app-log-device class="min-w-40 max-w-full" [displayName]="entry.extraData?.device?.displayName" [userAgentFamily]="entry.extraData?.device?.userAgentFamily"
                      [platform]="entry.extraData?.device?.platform" wrap />
                  </td>
                </tr>
              } @empty {
                <tr>
                  <td [attr.colspan]="columns()">
                    <app-empty-state [title]="(list.failed() ? 'ActivityLogs.Empty.LoadFailed' : 'ActivityLogs.Empty.Title') | translate"
                      [message]="(list.hasFilters() ? 'Logs.Filters.NoMatches' : 'ActivityLogs.Empty.Message') | translate">
                      <svg icon lucideActivity class="size-5"></svg>
                      @if (list.hasFilters()) {
                        <button actions type="button" class="btn btn-sm" (click)="list.clearFilters()">{{ 'Logs.Filters.ResetFilters' | translate }}</button>
                      }
                    </app-empty-state>
                  </td>
                </tr>
              }
            }
          </tbody>
        </table>
      </div>
      @if (list.count() > 0) {
        <app-pagination class="border-t border-base-300 px-4 py-3" [page]="list.page()" [pageSize]="list.pageSize()" [count]="list.count()"
          (pageChange)="list.setPage($event)" (pageSizeChange)="list.setPageSize($event)" />
      }
    </div>
  `
})
export class ActivityLogsViewComponent implements OnInit {
  private readonly _api = inject(IdentityApiService);
  private readonly _dialog = inject(DialogService);
  private readonly _route = inject(ActivatedRoute);

  /** A user id; limits the list to entries about that user. */
  public readonly subject = input<string>();

  protected readonly severities = Object.values(ActivityLogSeverity);
  protected readonly severityTones = ACTIVITY_LOG_SEVERITY_TONES;

  protected readonly list = new ListState<ActivityLogEntry>({
    sort: 'createdAt',
    dir: 'desc',
    params: PARAMS,
    load: query => {
      const subject = this.subject() || query.params['subject'] || undefined;
      return this._api.getActivityLogs(
        query.page,
        query.pageSize,
        toApiSort(query),
        query.search || undefined,
        subject,
        undefined,
        toBool(query.params['review']),
        toBool(query.params['succeeded']),
        query.params['action'] || undefined,
        query.params['resourceId'] || undefined,
        query.params['resourceType'] || undefined,
        query.params['category'] || undefined,
        subject ? (query.params['subjectMode'] as SubjectFilterMode) || this.defaultSubjectMode() : undefined,
        toDate(query.params['from']),
        toDate(query.params['to']),
        query.params['application'] || undefined,
        this.severities.find(severity => severity === query.params['severity'])
      );
    }
  });

  /** Total number of entries matching the current filters, `undefined` until the first page has loaded. */
  public readonly total = computed(() => this.list.total());

  protected readonly showAdvanced = signal(false);

  protected defaultSubjectMode(): SubjectFilterMode {
    return this.subject() ? SubjectFilterMode.Any : SubjectFilterMode.Actor;
  }

  protected advancedCount(): number {
    const params = this.list.params();
    return ADVANCED.filter(key => !!params[key]).length;
  }

  protected columns(): number {
    return this.subject() ? 8 : 9;
  }

  public ngOnInit(): void {
    this.showAdvanced.set(this.advancedCountFromUrl() > 0);
    this.list.start();
  }

  protected dateValue(param: string): string {
    return toDateInput(this.list.params()[param]);
  }

  protected open(entry: ActivityLogEntry): void {
    const review = entry.review;
    this._dialog.open<boolean, ActivityLogEntry>(ActivityLogDetailsComponent, { data: entry, size: 'xl' }).closed.subscribe(changed => {
      // the dialog may also be dismissed (escape / backdrop) after the flag was toggled
      if (changed || entry.review !== review) {
        this.list.refresh();
      }
    });
  }

  private advancedCountFromUrl(): number {
    const params = this._route.snapshot.queryParamMap;
    return ADVANCED.filter(key => !!params.get(key)).length;
  }
}
