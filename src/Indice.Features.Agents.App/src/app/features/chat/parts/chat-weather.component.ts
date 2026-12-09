import { DecimalPipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

import { WeatherIcon, WeatherReport } from './part-contracts';

/**
 * Draws the current weather of a city as a card: the `showWeather` client function the app ships with, fed by the
 * server's `get_weather` tool.
 *
 * It only displays. The same part is rendered again whenever the conversation is reopened, and nothing goes back to
 * the server. The data comes from WeatherAPI.com, whose terms ask for a credit and a disclaimer where it is shown:
 * the card's last line carries the credit and the first sentence of that disclaimer.
 */
@Component({
  selector: 'app-chat-weather',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [DecimalPipe],
  template: `
    @if (weather(); as report) {
      <div
        role="figure"
        [attr.aria-label]="'Weather in ' + report.city"
        class="w-full max-w-88 rounded-box border border-base-300 bg-base-100 px-4.5 py-4 text-base-content shadow-sm"
      >
        <div class="text-[0.8rem] text-base-content/65">{{ place() }}</div>
        <div class="mt-2 flex items-center gap-3.5">
          <svg
            viewBox="0 0 24 24"
            fill="none"
            stroke="currentColor"
            stroke-width="1.5"
            stroke-linecap="round"
            stroke-linejoin="round"
            class="size-14 shrink-0 text-primary"
            aria-hidden="true"
          >
            <path [attr.d]="glyph()" />
          </svg>
          <div class="min-w-0">
            <div class="text-4xl font-bold leading-none tabular-nums">{{ report.temperature | number: '1.0-0' }}°C</div>
            @if (report.condition) {
              <div class="mt-1 text-[0.95rem]">{{ report.condition }}</div>
            }
          </div>
        </div>
        <dl class="mt-3.5 grid grid-cols-3 gap-3 border-t border-base-300 pt-3">
          <div class="min-w-0">
            <dt class="text-xs text-base-content/65">Feels like</dt>
            <dd class="text-sm font-semibold tabular-nums">
              {{ report.feelsLike === undefined ? '–' : (report.feelsLike | number: '1.0-0') + '°C' }}
            </dd>
          </div>
          <div class="min-w-0">
            <dt class="text-xs text-base-content/65">Humidity</dt>
            <dd class="text-sm font-semibold tabular-nums">
              {{ report.humidity === undefined ? '–' : (report.humidity | number: '1.0-0') + '%' }}
            </dd>
          </div>
          <div class="min-w-0">
            <dt class="text-xs text-base-content/65">Wind</dt>
            <dd class="text-sm font-semibold tabular-nums">
              {{ report.windSpeed === undefined ? '–' : (report.windSpeed | number: '1.0-0') + ' km/h' }}
            </dd>
          </div>
        </dl>
        <p class="mt-3 text-[0.7rem] leading-snug text-base-content/65">
          Powered by
          <a
            href="https://www.weatherapi.com/"
            title="Free Weather API"
            target="_blank"
            rel="noopener noreferrer"
            class="link"
            >WeatherAPI.com</a
          >. Weather information displayed here is provided for general informational purposes only.
        </p>
      </div>
    }
  `,
})
export class ChatWeatherComponent {
  /** The report to draw, or null when the part carried nothing renderable. */
  readonly weather = input<WeatherReport | null>(null);

  protected readonly place = computed(() => {
    const report = this.weather();
    return report ? [report.city, report.country].filter(Boolean).join(', ') : '';
  });

  protected readonly glyph = computed(() => GLYPHS[this.weather()?.icon ?? 'cloud']);
}

/** 24x24 stroke paths, one per icon the server names. */
const GLYPHS: Record<WeatherIcon, string> = {
  sun: 'M12 7a5 5 0 1 0 0 10 5 5 0 0 0 0-10ZM12 1v2M12 21v2M4.2 4.2l1.4 1.4M18.4 18.4l1.4 1.4M1 12h2M21 12h2M4.2 19.8l1.4-1.4M18.4 5.6l1.4-1.4',
  moon: 'M21 12.8A9 9 0 1 1 11.2 3a7 7 0 0 0 9.8 9.8Z',
  cloud: 'M17.5 19a4.5 4.5 0 0 0 .5-8.97A6 6 0 0 0 6.34 11.5 3.75 3.75 0 0 0 6.75 19Z',
  fog: 'M17.5 13a4 4 0 0 0 .4-7.98A6 6 0 0 0 6.3 6.6 3.5 3.5 0 0 0 6.5 13ZM4 17h16M6 21h12',
  rain: 'M17.5 14a4 4 0 0 0 .4-7.98A6 6 0 0 0 6.3 7.6 3.5 3.5 0 0 0 6.5 14ZM8 18v3M12 18v3M16 18v3',
  snow: 'M17.5 14a4 4 0 0 0 .4-7.98A6 6 0 0 0 6.3 7.6 3.5 3.5 0 0 0 6.5 14ZM8 19h.01M12 21h.01M16 19h.01M12 17h.01',
  storm: 'M17.5 14a4 4 0 0 0 .4-7.98A6 6 0 0 0 6.3 7.6 3.5 3.5 0 0 0 6.5 14ZM13 15l-3 4h4l-2 4',
};
