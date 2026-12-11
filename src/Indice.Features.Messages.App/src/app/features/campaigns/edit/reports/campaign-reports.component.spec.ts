import { TestBed } from '@angular/core/testing';
import { ActivatedRoute } from '@angular/router';
import { TranslateService } from '@ngx-translate/core';
import { of, throwError } from 'rxjs';
import {
  CampaignDetailsMetrics,
  ChannelMetrics,
  MessageChannelKind,
  MessagesApiClient,
  RecipientMetrics
} from 'src/app/core/services/messages-api.service';
import { CampaignReportsComponent } from './campaign-reports.component';

describe('CampaignReportsComponent', () => {
  let api: jasmine.SpyObj<MessagesApiClient>;

  beforeEach(async () => {
    api = jasmine.createSpyObj<MessagesApiClient>('MessagesApiClient', ['getCampaignStatistics']);
    const route = {
      parent: {
        snapshot: {
          paramMap: { get: (name: string) => name === 'campaignId' ? 'campaign-123' : null }
        }
      }
    };

    await TestBed.configureTestingModule({
      imports: [CampaignReportsComponent],
      providers: [
        { provide: MessagesApiClient, useValue: api },
        { provide: ActivatedRoute, useValue: route },
        { provide: TranslateService, useValue: { instant: (key: string) => key } }
      ]
    })
      .overrideComponent(CampaignReportsComponent, { set: { template: '<span>{{ totalSent() }}</span>' } })
      .compileComponents();
  });

  it('calculates channel funnel rates and preserves unreported metrics as null', () => {
    api.getCampaignStatistics.and.returnValue(of(new CampaignDetailsMetrics({
      recipient: new RecipientMetrics({ total: 20, reached: 15, engaged: 10, acted: 5, delivered: 12, clicks: 8, coverage: 0.75, totalMessages: 27 }),
      channels: [
        new ChannelMetrics({ kind: MessageChannelKind.Email, total: 10, failures: 1, delivered: 8, opened: 4, clicked: 2 }),
        new ChannelMetrics({ kind: MessageChannelKind.SMS, total: 5, failures: 1, delivered: null, opened: null, clicked: null }),
        new ChannelMetrics({ kind: MessageChannelKind.Inbox, total: 3, failures: 0, delivered: 3, opened: 3, clicked: null })
      ]
    })));

    const fixture = TestBed.createComponent(CampaignReportsComponent);
    fixture.detectChanges();

    const viewModel = fixture.componentInstance as unknown as {
      channels: () => Array<{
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
      }>;
      totalSent: () => number;
      coveragePercent: () => number;
      rate: (part: number | undefined, whole: number | undefined) => number;
      loading: () => boolean;
    };
    const channels = viewModel.channels();

    expect(api.getCampaignStatistics).toHaveBeenCalledOnceWith('campaign-123');
    expect(viewModel.loading()).toBeFalse();
    expect(viewModel.coveragePercent()).toBe(75);
    expect(viewModel.totalSent()).toBe(18);
    expect(fixture.nativeElement.textContent.trim()).toBe('18');
    expect(viewModel.rate(10, 12)).toBeCloseTo(10 / 12);
    expect(viewModel.rate(5, 0)).toBe(0);

    expect(channels[0]).toEqual(jasmine.objectContaining({
      kind: MessageChannelKind.Email,
      total: 10,
      failures: 1,
      delivered: 8,
      opened: 4,
      clicked: 2,
      deliveryRate: 0.8,
      openRate: 0.5,
      clickRate: 0.25,
      successRate: 0.9
    }));
    expect(channels[1]).toEqual(jasmine.objectContaining({
      kind: MessageChannelKind.SMS,
      delivered: null,
      opened: null,
      clicked: null,
      deliveryRate: null,
      openRate: null,
      clickRate: null,
      successRate: 0.8
    }));
    expect(channels[2]).toEqual(jasmine.objectContaining({
      kind: MessageChannelKind.Inbox,
      delivered: 3,
      opened: 3,
      clicked: null,
      deliveryRate: 1,
      openRate: 1,
      clickRate: null
    }));
    fixture.destroy();
  });

  it('ends loading when the statistics request fails and leaves report data empty', () => {
    api.getCampaignStatistics.and.returnValue(throwError(() => new Error('request failed')));

    const fixture = TestBed.createComponent(CampaignReportsComponent);
    fixture.detectChanges();

    const viewModel = fixture.componentInstance as unknown as {
      channels: () => unknown[];
      totalSent: () => number;
      loading: () => boolean;
      metrics: () => CampaignDetailsMetrics | undefined;
    };

    expect(viewModel.loading()).toBeFalse();
    expect(viewModel.metrics()).toBeUndefined();
    expect(viewModel.channels()).toEqual([]);
    expect(viewModel.totalSent()).toBe(0);
    fixture.destroy();
  });
});
