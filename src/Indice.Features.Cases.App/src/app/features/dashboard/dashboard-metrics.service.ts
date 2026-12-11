import { Injectable, inject } from '@angular/core';
import { Params } from '@angular/router';
import { AuthService } from '@indice/ng-auth';
import { Observable, map, of } from 'rxjs';
import {
  CaseDashboardMetrics, CasePartial, CaseStatus, CasesApiService, GroupByReportResult, ReportTag
} from 'src/app/core/services/cases-api.service';
import { FilterClause, Operators } from 'src/app/ui/list/filter-clause';

/** The statuses of a case that is still open. */
export const OPEN_STATUSES: CaseStatus[] = [CaseStatus.Submitted, CaseStatus.InProgress];

/** Days of daily intake requested from the server; the last 7 are "this week". */
export const INTAKE_DAYS = 14;
/** Open cases older than this many days count as stale. */
export const STALE_AFTER_DAYS = 7;

const DAY = 24 * 60 * 60 * 1000;

/**
 * Dashboard data. The figures come from the server's dashboard metrics endpoint (one call, same visibility rules as the
 * case list); the links open the case list with the equivalent filters (checkpoint status, assignee, submission date).
 */
@Injectable()
export class DashboardMetricsService {
  private readonly _api = inject(CasesApiService);
  private readonly _auth = inject(AuthService);

  public get userId(): string | undefined {
    return this._auth.getSubjectId();
  }

  /**
   * Today as UTC midnight of the local calendar date, shifted by `offsetDays`. Used for date filters in list links:
   * the server compares on `DateTimeOffset.Date`, so a local midnight (e.g. 21:00Z for UTC+3) would shift ranges back a day.
   */
  public static day(offsetDays = 0): Date {
    const now = new Date();
    return new Date(Date.UTC(now.getFullYear(), now.getMonth(), now.getDate()) + offsetDays * DAY);
  }

  public metrics(): Observable<CaseDashboardMetrics> {
    return this._api.getDashboardMetrics(INTAKE_DAYS, STALE_AFTER_DAYS);
  }

  /** The latest open cases assigned to the current user. */
  public myQueue(): Observable<CasePartial[]> {
    const assignedTo = this.userId;
    if (!assignedTo) {
      return of([]);
    }
    return this._api
      .getCases(1, 5, 'createdByWhen-', undefined, undefined, undefined, undefined, undefined, undefined, undefined, undefined,
        undefined, undefined, undefined, undefined, undefined, undefined, undefined, assignedTo,
        DashboardMetricsService.statusFilters(OPEN_STATUSES).map(f => f.toApiTerm()))
      .pipe(map(result => result.items ?? []));
  }

  public latest(): Observable<CasePartial[]> {
    return this._api.getCases(1, 5, 'createdByWhen-').pipe(map(result => result.items ?? []));
  }

  /** A server report, optionally limited to the cases of one channel. */
  public report(tag: ReportTag, channel?: string): Observable<GroupByReportResult[]> {
    return this._api.getCaseReport(tag, channel);
  }

  /** Query params that open the cases list with filters equivalent to a KPI. */
  public static casesLink(filters: FilterClause[]): Params {
    return { page: 1, pagesize: 20, sort: 'createdByWhen', dir: 'desc', filter: FilterClause.stringifyList(filters) };
  }

  public static statusFilters(statuses: CaseStatus[]): FilterClause[] {
    return statuses.map(status => new FilterClause('statuses', status, 'eq', 'array'));
  }

  public static unassignedFilter(): FilterClause {
    return new FilterClause('unassigned', 'true', 'eq', 'array');
  }

  public static fromFilter(date: Date): FilterClause {
    return new FilterClause('dateRange', date, Operators.GREATER_THAN_EQUAL.value, 'datetime');
  }

  public static toFilter(date: Date): FilterClause {
    return new FilterClause('dateRange', date, Operators.LESS_THAN_EQUAL.value, 'datetime');
  }

  public static assignedToFilter(userId: string): FilterClause {
    return new FilterClause('assignedTo', userId, 'eq', 'string');
  }
}
