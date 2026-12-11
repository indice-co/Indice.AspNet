import { Component, DestroyRef, computed, inject } from '@angular/core';
import { DatePipe, DecimalPipe, NgTemplateOutlet, PercentPipe, SlicePipe } from '@angular/common';
import { toSignal } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { TranslatePipe, TranslateService } from '@ngx-translate/core';
import { AuthService } from '@indice/ng-auth';
import {
  LucideCalendarPlus, LucideChevronRight, LucideCircleAlert, LucideCircleCheck, LucideHourglass, LucideInbox, LucideMinus,
  LucideRefreshCw, LucideTrendingDown, LucideTrendingUp, LucideUserCheck, LucideUserX, LucideClockAlert
} from '@lucide/angular';
import { settings } from 'src/app/core/models/settings';
import { CasePartial, CaseStatus, ReportTag } from 'src/app/core/services/cases-api.service';
import { AppLanguagesService } from 'src/app/shared/services/app-languages.service';
import { BarChartComponent } from './bar-chart.component';
import { BreakdownListComponent } from './breakdown-list.component';
import { CardLoader } from './card-loader';
import { DashboardMetricsService, OPEN_STATUSES, STALE_AFTER_DAYS } from './dashboard-metrics.service';

type Report = { tag: ReportTag; title: string; channel?: string; adminOnly?: boolean; emptyLabelKey?: string };

/** Repeated for each channel of `settings.dashboardChannels`; the title gets the channel's label as `channel`. */
const CHANNEL_REPORTS: Report[] = [
  { tag: ReportTag.GroupedByCasetype, title: 'dashboard.channelGroupedByCasetype' },
  { tag: ReportTag.GroupedByStatus, title: 'dashboard.channelGroupedByStatus' }
];
const DASHBOARD_CHANNELS = [...new Set(settings.dashboardChannels.split(',').map(c => c.trim()).filter(c => c))];

/** The totals, then a row per channel, then the admin's. */
const REPORTS: Report[] = [
  { tag: ReportTag.GroupedByCasetype, title: 'dashboard.groupedByCasetype' },
  { tag: ReportTag.GroupedByStatus, title: 'dashboard.groupedByStatus' },
  ...DASHBOARD_CHANNELS.flatMap(channel => CHANNEL_REPORTS.map(report => ({ ...report, channel }))),
  { tag: ReportTag.GroupedByGroupId, title: 'dashboard.groupedByGroupId', adminOnly: true, emptyLabelKey: 'dashboard.emptyGroup' }
];

const M = DashboardMetricsService;

@Component({
  selector: 'app-dashboard',
  providers: [DashboardMetricsService],
  imports: [
    RouterLink, DatePipe, DecimalPipe, PercentPipe, SlicePipe, NgTemplateOutlet, TranslatePipe, BarChartComponent, BreakdownListComponent,
    LucideCalendarPlus, LucideChevronRight, LucideCircleAlert, LucideCircleCheck, LucideHourglass, LucideInbox, LucideMinus,
    LucideRefreshCw, LucideTrendingDown, LucideTrendingUp, LucideUserCheck, LucideUserX, LucideClockAlert
  ],
  templateUrl: './dashboard.component.html',
  // non-zero "needs attention" figures get the highlighter treatment
  styles: `.attention { box-shadow: inset 0 -0.45em 0 color-mix(in oklab, var(--app-highlight) 45%, transparent); }`
})
export class DashboardComponent {
  private readonly _metrics = inject(DashboardMetricsService);
  private readonly _auth = inject(AuthService);
  private readonly _languages = inject(AppLanguagesService);
  private readonly _translate = inject(TranslateService);
  private readonly _destroyRef = inject(DestroyRef);

  private readonly _user = toSignal(this._auth.user$, { initialValue: this._auth.getCurrentUser() });
  protected readonly firstName = computed(() => {
    const profile = this._user()?.profile;
    return profile?.given_name ?? profile?.name?.split(' ')[0] ?? '';
  });
  protected readonly greetingKey = (() => {
    const hour = new Date().getHours();
    return hour < 12 ? 'dashboard.greeting.morning' : hour < 18 ? 'dashboard.greeting.afternoon' : 'dashboard.greeting.evening';
  })();
  protected readonly today = computed(() =>
    new Intl.DateTimeFormat(this._languages.selected().toLowerCase(), { weekday: 'long', day: 'numeric', month: 'long' }).format(new Date()));

  // --- cards (each loads on its own) ---
  /** All headline figures, from the dashboard metrics endpoint. */
  protected readonly metrics = new CardLoader(() => this._metrics.metrics(), this._destroyRef);
  protected readonly myQueue = new CardLoader(() => this._metrics.myQueue(), this._destroyRef);
  protected readonly latest = new CardLoader(() => this._metrics.latest(), this._destroyRef);
  protected readonly reports = REPORTS
    .filter(r => this.showReport(r.tag) && (!r.adminOnly || this._auth.isAdmin()))
    .map(r => ({ ...r, loader: new CardLoader(() => this._metrics.report(r.tag, r.channel), this._destroyRef) }));

  // --- derived views ---
  protected readonly pipelineView = computed(() => {
    const state = this.metrics.state();
    if (state.status !== 'ready') {
      return null;
    }
    const statuses = state.value.statuses;
    const submitted = statuses?.submitted ?? 0;
    const inProgress = statuses?.inProgress ?? 0;
    const completed = statuses?.completed ?? 0;
    const total = submitted + inProgress + completed;
    const stage = (key: string, label: string, count: number, status: CaseStatus) => ({
      key, label, count, share: total ? count / total : 0, link: M.casesLink(M.statusFilters([status]))
    });
    return {
      open: submitted + inProgress,
      openLink: M.casesLink(M.statusFilters(OPEN_STATUSES)),
      total,
      stages: [
        stage('submitted', 'dashboard.status.submitted', submitted, CaseStatus.Submitted),
        stage('inprogress', 'dashboard.status.inProgress', inProgress, CaseStatus.InProgress),
        stage('completed', 'dashboard.status.completed', completed, CaseStatus.Completed)
      ]
    };
  });

  /** Open cases that need someone's attention: nobody assigned, or waiting longer than the stale threshold. */
  protected readonly attentionView = computed(() => {
    const state = this.metrics.state();
    if (state.status !== 'ready') {
      return null;
    }
    const staleAfterDays = state.value.staleAfterDays ?? STALE_AFTER_DAYS;
    const open = M.statusFilters(OPEN_STATUSES);
    return {
      unassigned: state.value.unassigned ?? 0,
      stale: state.value.stale ?? 0,
      staleAfterDays,
      unassignedLink: M.casesLink([...open, M.unassignedFilter()]),
      staleLink: M.casesLink([...open, M.toFilter(M.day(-staleAfterDays))])
    };
  });

  protected readonly intakeView = computed(() => {
    const state = this.metrics.state();
    if (state.status !== 'ready') {
      return null;
    }
    const days = state.value.intake ?? [];
    const format = new Intl.DateTimeFormat(this._languages.selected().toLowerCase(), { weekday: 'short', day: 'numeric' });
    const thisWeek = state.value.newThisWeek ?? 0;
    return {
      thisWeek,
      delta: thisWeek - (state.value.newPreviousWeek ?? 0),
      categories: days.map(d => d.date ? format.format(d.date) : ''),
      values: days.map(d => d.count ?? 0),
      link: M.casesLink([M.fromFilter(M.day(-6))])
    };
  });

  protected readonly myQueueCount = computed(() => {
    const state = this.metrics.state();
    return state.status === 'ready' ? state.value.assignedToMe ?? 0 : null;
  });

  protected readonly myQueueLink = computed(() => {
    const userId = this._metrics.userId;
    return userId ? M.casesLink([M.assignedToFilter(userId), ...M.statusFilters(OPEN_STATUSES)]) : null;
  });

  protected statusClass(item: CasePartial): string {
    return item.checkpointType?.status ? `stamp-${item.checkpointType.status.toLowerCase()}` : 'stamp-neutral';
  }

  /** `channels.<channel>` when translated, otherwise the channel as is. */
  protected channelLabel(channel: string | undefined): string {
    if (!channel) {
      return '';
    }
    const key = `channels.${channel}`;
    const translated = this._translate.instant(key);
    return translated && translated !== key ? translated : channel;
  }

  private showReport(tag: ReportTag): boolean {
    return settings.dashboardTags === '' || settings.dashboardTags.split(',').some(t => t.trim() === tag);
  }
}
