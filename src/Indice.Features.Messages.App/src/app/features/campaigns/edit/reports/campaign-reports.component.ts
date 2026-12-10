import { DecimalPipe, PercentPipe } from '@angular/common';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { ActivatedRoute } from '@angular/router';
import { TranslatePipe, TranslateService } from '@ngx-translate/core';
import { LucideChartPie, LucideMousePointerClick, LucideSend, LucideTarget, LucideUsers } from '@lucide/angular';
import { CampaignDetailsMetrics, MessagesApiClient } from 'src/app/core/services/messages-api.service';
import { ChannelIconComponent, channelColor, channelLabel } from 'src/app/ui/badges/badges';
import { DoughnutChartComponent, DoughnutChartItem } from 'src/app/ui/charts/doughnut-chart.component';
import { EmptyStateComponent } from 'src/app/ui/list/empty-state.component';

interface ChannelRow {
  kind: string;
  total: number;
  failures: number;
  share: number;
  successRate: number;
  delivered: number | null;
  opened: number | null;
  clicked: number | null;
  deliveryRate: number | null;
  openRate: number | null;
  clickRate: number | null;
}

/** Reports tab: reach / coverage / engagement KPIs and the per channel delivery breakdown. */
@Component({
  selector: 'app-campaign-reports',
  imports: [DecimalPipe, PercentPipe, TranslatePipe, ChannelIconComponent, DoughnutChartComponent, EmptyStateComponent,
    LucideChartPie, LucideMousePointerClick, LucideSend, LucideTarget, LucideUsers],
  template: `
    @let recipient = metrics()?.recipient;
    <div class="space-y-6">
      <div>
        <h2 class="text-lg font-semibold">{{ 'Campaigns.ReportsHeader' | translate }}</h2>
        <p class="text-sm text-base-content/70">{{ 'Campaigns.ReportsDescription' | translate }}</p>
      </div>

      @if (loading()) {
        <div class="grid gap-4 sm:grid-cols-2 xl:grid-cols-4">
          @for (row of [1, 2, 3, 4]; track row) { <div class="skeleton h-28 w-full"></div> }
        </div>
        <div class="skeleton h-72 w-full"></div>
      } @else {
        <div class="grid gap-4 sm:grid-cols-2 xl:grid-cols-4">
          <div class="stat rounded-box border border-base-300 bg-base-100">
            <div class="stat-figure text-primary"><svg lucideUsers class="size-7"></svg></div>
            <div class="stat-title">{{ 'Campaigns.TotalRecipientReachLabel' | translate }}</div>
            <div class="stat-value tabular">{{ (recipient?.reached ?? 0) | number }}</div>
            <div class="stat-desc">{{ 'Campaigns.OutOfConnector' | translate }} <span class="tabular font-medium">{{ (recipient?.total ?? 0) | number }}</span> {{ 'Campaigns.TotalSuffix' | translate }}</div>
          </div>
          <div class="stat rounded-box border border-base-300 bg-base-100">
            <div class="stat-figure">
              <div class="radial-progress text-success text-xs" role="progressbar" [attr.aria-valuenow]="coveragePercent()"
                [style.--value]="coveragePercent()" style="--size: 3.25rem; --thickness: 5px">{{ coveragePercent() }}%</div>
            </div>
            <div class="stat-title">{{ 'Campaigns.AvgReachabilityLabel' | translate }}</div>
            <div class="stat-value tabular text-success">{{ (recipient?.coverage ?? 0) | percent: '1.0-1' }}</div>
            <div class="stat-desc">{{ 'Campaigns.CoverageHint' | translate }}</div>
          </div>
          <div class="stat rounded-box border border-base-300 bg-base-100">
            <div class="stat-figure text-info"><svg lucideTarget class="size-7"></svg></div>
            <div class="stat-title">{{ 'Campaigns.EngagedLabel' | translate }}</div>
            <div class="stat-value tabular">{{ (recipient?.engaged ?? 0) | number }}</div>
            <div class="stat-desc">{{ rate(recipient?.engaged, (recipient?.delivered ?? 0) > 0 ? recipient?.delivered : recipient?.reached) | percent: '1.0-1' }} {{ (recipient?.delivered ?? 0) > 0 ? ('Campaigns.OfDeliveredSuffix' | translate) : ('Campaigns.OfReachedSuffix' | translate) }}</div>
          </div>
          <div class="stat rounded-box border border-base-300 bg-base-100">
            <div class="stat-figure text-accent"><svg lucideMousePointerClick class="size-7"></svg></div>
            <div class="stat-title">{{ 'Campaigns.ActedLabel' | translate }}</div>
            <div class="stat-value tabular">{{ (recipient?.acted ?? 0) | number }}</div>
            <div class="stat-desc">{{ rate(recipient?.acted, recipient?.delivered) | percent: '1.0-1' }} {{ 'Campaigns.OfDeliveredSuffix' | translate }} · {{ (recipient?.clicks ?? 0) | number }} {{ 'Campaigns.ClicksLabel' | translate }}</div>
          </div>
        </div>

        <section class="panel p-5 sm:p-6">
          <div class="mb-5 flex flex-wrap items-end justify-between gap-3">
            <div>
              <h3 class="font-semibold">{{ 'Campaigns.ChannelBreakdownHeader' | translate }}</h3>
              <p class="text-sm text-base-content/70">{{ 'Campaigns.TotalMessagesSentLabel' | translate }}</p>
            </div>
            <div class="flex items-center gap-2 text-3xl font-bold tabular text-primary">
              <svg lucideSend class="size-6"></svg>{{ (recipient?.totalMessages ?? 0) | number }}
            </div>
          </div>
          @if (channels().length) {
            <div class="grid items-center gap-8 md:grid-cols-[16rem_1fr]">
              <div class="relative mx-auto size-64 max-w-full">
                <app-doughnut-chart class="size-full" [items]="chartItems()" />
                <div class="pointer-events-none absolute inset-0 grid place-items-center text-center">
                  <div>
                    <p class="text-2xl font-bold tabular">{{ totalSent() | number }}</p>
                    <p class="text-xs text-base-content/60">{{ 'Campaigns.SentLabel' | translate }}</p>
                  </div>
                </div>
              </div>
              <ul class="divide-y divide-base-300">
                @for (row of channels(); track row.kind) {
                  <li class="space-y-3 py-4">
                    <div class="flex flex-wrap items-center justify-between gap-3">
                      <app-channel-icon [kind]="row.kind" [label]="true" />
                      <div class="flex items-center gap-3">
                        <span class="text-sm text-base-content/60">{{ 'Campaigns.SentLabel' | translate }} <strong class="text-base-content tabular">{{ row.total | number }}</strong></span>
                        @if (row.delivered !== null) {
                          <span class="badge badge-sm badge-soft tabular"
                            [class.badge-success]="(row.deliveryRate ?? 0) >= 0.95"
                            [class.badge-warning]="(row.deliveryRate ?? 0) >= 0.8 && (row.deliveryRate ?? 0) < 0.95"
                            [class.badge-error]="(row.deliveryRate ?? 0) < 0.8">
                            {{ row.deliveryRate | percent: '1.0-0' }} {{ 'Campaigns.DeliveredLabel' | translate }}
                          </span>
                        } @else {
                          <span class="badge badge-sm badge-soft badge-ghost tabular"
                            [class.badge-success]="row.successRate >= 0.95"
                            [class.badge-warning]="row.successRate >= 0.8 && row.successRate < 0.95"
                            [class.badge-error]="row.successRate < 0.8">
                            {{ row.successRate | percent: '1.0-0' }} {{ 'Campaigns.SentLabel' | translate }}
                          </span>
                        }
                      </div>
                    </div>
                    <div class="grid grid-cols-4 gap-2 text-center">
                      <div class="rounded-box bg-base-200/60 p-2">
                        <div class="text-xs text-base-content/60">{{ 'Campaigns.SentLabel' | translate }}</div>
                        <div class="font-semibold tabular">{{ row.total | number }}</div>
                      </div>
                      <div class="rounded-box bg-base-200/60 p-2" [title]="row.delivered === null ? ('Campaigns.NotTrackedHint' | translate) : ''">
                        <div class="text-xs text-base-content/60">{{ 'Campaigns.DeliveredLabel' | translate }}</div>
                        <div class="font-semibold tabular">{{ row.delivered === null ? ('Campaigns.NotTrackedLabel' | translate) : (row.delivered | number) }}</div>
                        <div class="text-xs text-base-content/60 tabular">{{ row.deliveryRate === null ? ('Campaigns.NotTrackedLabel' | translate) : (row.deliveryRate | percent: '1.0-1') }}</div>
                      </div>
                      <div class="rounded-box bg-base-200/60 p-2" [title]="row.opened === null ? ('Campaigns.NotTrackedHint' | translate) : ''">
                        <div class="text-xs text-base-content/60">{{ 'Campaigns.OpenedLabel' | translate }}</div>
                        <div class="font-semibold tabular">{{ row.opened === null ? ('Campaigns.NotTrackedLabel' | translate) : (row.opened | number) }}</div>
                        <div class="text-xs text-base-content/60 tabular">{{ row.openRate === null ? ('Campaigns.NotTrackedLabel' | translate) : (row.openRate | percent: '1.0-1') }}</div>
                      </div>
                      <div class="rounded-box bg-base-200/60 p-2" [title]="row.clicked === null ? ('Campaigns.NotTrackedHint' | translate) : ''">
                        <div class="text-xs text-base-content/60">{{ 'Campaigns.ClickedLabel' | translate }}</div>
                        <div class="font-semibold tabular">{{ row.clicked === null ? ('Campaigns.NotTrackedLabel' | translate) : (row.clicked | number) }}</div>
                        <div class="text-xs text-base-content/60 tabular">{{ row.clickRate === null ? ('Campaigns.NotTrackedLabel' | translate) : (row.clickRate | percent: '1.0-1') }}</div>
                      </div>
                    </div>
                    <div class="flex justify-between gap-2 text-xs text-base-content/60 tabular">
                      <span>{{ row.share | percent: '1.0-1' }} {{ 'Campaigns.OfMessagesSuffix' | translate }}</span>
                      <span [class.text-error]="row.failures > 0">{{ row.failures | number }} {{ 'Campaigns.FailuresLabel' | translate }}</span>
                    </div>
                  </li>
                }
              </ul>
            </div>
          } @else {
            <app-empty-state [title]="'Campaigns.NoReportDataTitle' | translate" [message]="'Campaigns.NoReportDataMessage' | translate">
              <svg icon lucideChartPie class="size-5"></svg>
            </app-empty-state>
          }
        </section>
      }
    </div>
  `
})
export class CampaignReportsComponent implements OnInit {
  private readonly _api = inject(MessagesApiClient);
  private readonly _route = inject(ActivatedRoute);
  private readonly _translate = inject(TranslateService);

  protected readonly loading = signal(true);
  protected readonly metrics = signal<CampaignDetailsMetrics | undefined>(undefined);
  protected readonly coveragePercent = computed(() => Math.round((this.metrics()?.recipient?.coverage ?? 0) * 100));
  protected readonly channels = computed<ChannelRow[]>(() => {
    const items = (this.metrics()?.channels ?? []).filter(c => (c.total ?? 0) > 0);
    const sum = items.reduce((total, c) => total + (c.total ?? 0), 0);
    return items.map(c => {
      const total = c.total ?? 0;
      const delivered = c.delivered ?? null;
      const opened = c.opened ?? null;
      const clicked = c.clicked ?? null;
      return {
        kind: c.kind ?? 'None',
        total,
        failures: c.failures ?? 0,
        share: sum ? total / sum : 0,
        successRate: total ? Math.max(0, (total - (c.failures ?? 0)) / total) : 0,
        delivered,
        opened,
        clicked,
        deliveryRate: delivered === null ? null : (total ? delivered / total : 0),
        openRate: opened === null ? null : (delivered ? opened / delivered : 0),
        clickRate: clicked === null ? null : (delivered ? clicked / delivered : 0)
      };
    });
  });
  protected readonly totalSent = computed(() => this.channels().reduce((total, c) => total + c.total, 0));
  protected readonly chartItems = computed<DoughnutChartItem[]>(() =>
    this.channels().map(c => ({ name: this._translate.instant(channelLabel(c.kind)), value: c.total, color: channelColor(c.kind) })));

  public ngOnInit(): void {
    const campaignId = this._route.parent?.snapshot.paramMap.get('campaignId');
    if (!campaignId) {
      return;
    }
    this._api.getCampaignStatistics(campaignId).subscribe({
      next: metrics => {
        this.metrics.set(metrics);
        this.loading.set(false);
      },
      error: () => this.loading.set(false)
    });
  }

  protected rate(part: number | undefined, whole: number | undefined): number {
    return whole ? (part ?? 0) / whole : 0;
  }

}
