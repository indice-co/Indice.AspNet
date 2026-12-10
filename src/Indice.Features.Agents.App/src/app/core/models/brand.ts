import { computed, signal } from '@angular/core';

import { parseCssFlag, settings } from './settings';

const root = document.documentElement;
const readTheme = () => root.dataset['theme'] || 'dex';
const theme = signal(settings.theme);
// On/off switches a theme sets next to its colours, e.g. `--hide-sidebar: true;` in its `[data-theme]` block.
const readFlag = (name: string) => parseCssFlag(getComputedStyle(root).getPropertyValue(name));
const accountHidden = signal(readFlag('--hide-account'));
const sidebarHidden = signal(readFlag('--hide-sidebar'));

/** The active daisyUI theme — `<html data-theme>`, set by the host (`AgentsUIOptions.Theme`) and followed when it changes at runtime. */
export const brandTheme = theme.asReadonly();

/** Display name of the assistant — `AgentsUIOptions.AssistantName` on the host, `Dex` by default. */
export const assistantName = settings.assistant_name;

/** Brand mark of the active theme. Every theme ships a matching `{theme}-logo.png` (app `public/` or the host's `wwwroot/`). */
export const brandLogo = computed(() => `${theme()}-logo.png`);

/** `--hide-account: true` in the theme: no account anchor in the rail, and no guest bar or sign-in button. */
export const hideAccount = accountHidden.asReadonly();

/** `--hide-sidebar: true` in the theme: no conversation rail (nor its drawer and burger); the top bar then shows at every width. */
export const hideSidebar = sidebarHidden.asReadonly();

const syncFavicon = () => document.querySelector('link[rel="icon"]')?.setAttribute('href', brandLogo());

// The startup theme may differ from the one the host rendered the favicon for (session storage / `?uitheme=`).
syncFavicon();

// A theme switch is a brand switch: follow the attribute and keep the favicon on the same mark.
new MutationObserver(() => {
  theme.set(readTheme());
  accountHidden.set(readFlag('--hide-account'));
  sidebarHidden.set(readFlag('--hide-sidebar'));
  syncFavicon();
}).observe(root, { attributes: true, attributeFilter: ['data-theme'] });
