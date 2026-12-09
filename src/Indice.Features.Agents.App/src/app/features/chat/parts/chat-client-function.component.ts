import { ChangeDetectionStrategy, Component, ElementRef, computed, effect, input, viewChild } from '@angular/core';

import { ChatWeatherComponent } from './chat-weather.component';
import {
  SHOW_WEATHER_FUNCTION,
  findClientFunction,
  parseClientFunctionArguments,
  parseWeather,
} from './part-contracts';

/**
 * Runs a client function part: the one-way call a server tool makes to display its result.
 *
 * A function comes from one of two places. The app ships some as components (`showWeather`). The hosting page can
 * register its own on `window.DexClientFunctions` from a script it injects — to add a display without changing this
 * app, or to replace a shipped one, since the page's function wins.
 *
 * A page function gets the arguments and an empty element to draw in, and nothing goes back to the server. It runs
 * every time the part is rendered, also when an old conversation is opened again, so it must only display.
 *
 * A name nobody knows, arguments that are not a JSON object, or a function that throws all render nothing — the same
 * forward-compat rule as every other part.
 */
@Component({
  selector: 'app-chat-client-function',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [ChatWeatherComponent],
  template: `
    @if (pageFunction()) {
      <div #target class="w-full" [attr.data-client-function]="name()"></div>
    } @else {
      @switch (name()) {
        @case (showWeather) {
          <app-chat-weather [weather]="weather()" />
        }
      }
    }
  `,
})
export class ChatClientFunctionComponent {
  /** The name of the function to call: the part's `name`. */
  readonly name = input<string | undefined>(undefined);
  /** The arguments as raw JSON text: the part's `value`. */
  readonly value = input<string | undefined>(undefined);

  protected readonly showWeather = SHOW_WEATHER_FUNCTION;
  protected readonly pageFunction = computed(() => findClientFunction(this.name()));
  protected readonly weather = computed(() => parseWeather(this.value()));

  private readonly target = viewChild<ElementRef<HTMLElement>>('target');

  constructor() {
    effect(() => {
      const element = this.target()?.nativeElement;
      const pageFunction = this.pageFunction();
      const args = parseClientFunctionArguments(this.value());
      element?.replaceChildren();
      if (!element || !pageFunction || !args) {
        return;
      }
      try {
        pageFunction(args, element);
      } catch (error) {
        console.error(`Client function '${this.name()}' failed.`, error);
        element.replaceChildren();
      }
    });
  }
}
