import { Component, input } from '@angular/core';
import { LucideCircleCheck, LucideCircleMinus } from '@lucide/angular';
import { TranslatePipe } from '@ngx-translate/core';

/** Yes / no indicator for boolean table cells. */
@Component({
  selector: 'app-bool-icon',
  imports: [LucideCircleCheck, LucideCircleMinus, TranslatePipe],
  host: { class: 'inline-flex align-middle' },
  template: `
    @if (value()) {
      <svg lucideCircleCheck class="size-5 text-success" [attr.aria-label]="'Common.Yes' | translate"></svg>
    } @else {
      <svg lucideCircleMinus class="size-5 text-base-content/30" [attr.aria-label]="'Common.No' | translate"></svg>
    }
  `
})
export class BoolIconComponent {
  public readonly value = input<boolean | null | undefined>(false);
}

export type StatusTone = 'neutral' | 'primary' | 'secondary' | 'success' | 'warning' | 'error' | 'info' | 'low' | 'medium' | 'high';

/** Small soft pill with a leading dot, e.g. `<app-status-badge tone="error">Blocked</app-status-badge>`. */
@Component({
  selector: 'app-status-badge',
  host: { class: 'inline-flex min-w-0 max-w-full' },
  template: `
    <span class="badge badge-sm badge-soft max-w-full gap-1.5 font-medium whitespace-nowrap" [class]="toneClass()">
      <span class="size-1.5 shrink-0 rounded-full bg-current"></span><ng-content />
    </span>
  `
})
export class StatusBadgeComponent {
  public readonly tone = input<StatusTone>('neutral');

  protected toneClass(): string {
    return {
      // daisyUI `badge-neutral` + `badge-soft` renders near-black text on a near-black tint in the dark theme; base-content adapts to both themes.
      neutral: '[--badge-color:var(--color-base-content)] text-base-content/80',
      primary: 'badge-primary',
      secondary: 'badge-secondary',
      success: 'badge-success',
      warning: 'badge-warning',
      error: 'badge-error',
      info: 'badge-info',
      low: 'badge-info',
      medium: 'badge-warning',
      high: 'badge-error'
    }[this.tone()];
  }
}
