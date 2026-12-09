import { environment } from '../../../environments/environment';
import { IAppSettings, IAuthSettings } from './settings.model';

// Builds the app's runtime settings. When the build is embedded in the .NET host
// (`isTemplate` === true) the real config is read from the <app-root> element attributes injected by
// UseAgentsUI(); otherwise the hardcoded `environment` is used (ng serve / production build).
const THEME_STORAGE_KEY = 'theme';
// The widget frame keeps its own theme: when it is same-origin with a full UI tab, a `?uitheme=` on the frame
// must not re-theme that tab (session storage is shared by same-origin frames of one tab).
const EMBED_THEME_STORAGE_KEY = 'dex.embed.theme';
const THEME_QUERY_PARAM = 'uitheme';
// Same lifetime and frame separation as the theme, so a deep-linked category survives sign-in, reloads and in-app navigation.
const KNOWLEDGE_CATEGORY_STORAGE_KEY = 'dex.category';
const EMBED_KNOWLEDGE_CATEGORY_STORAGE_KEY = 'dex.embed.category';
const KNOWLEDGE_CATEGORY_QUERY_PARAM = 'category';

// Theme names end up in a CSS selector and in the `{theme}-logo.png` file name, so keep them to a safe slug.
const toThemeName = (value: string | null | undefined) => (value || '').trim().toLowerCase().replace(/[^a-z0-9_-]/gu, '');

// Picks the theme: session storage first, then the host's <html data-theme>, then `dex`.
// A `?uitheme=name` query string argument is written to session storage, so it sticks for the rest of the
// browser session (an empty `?uitheme=` clears it and hands control back to the host).
function resolveTheme(storageKey: string): string {
  const root = document.documentElement;
  let stored = '';
  try {
    const params = new URLSearchParams(window.location.search);
    if (params.has(THEME_QUERY_PARAM)) {
      const requested = toThemeName(params.get(THEME_QUERY_PARAM));
      if (requested) {
        sessionStorage.setItem(storageKey, requested);
      } else {
        sessionStorage.removeItem(storageKey);
      }
    }
    stored = toThemeName(sessionStorage.getItem(storageKey));
  } catch {
    // Session storage can be unavailable (blocked site data, private window) — fall through to the host's theme.
  }
  const theme = stored || toThemeName(root.dataset['theme']) || 'dex';
  if (root.dataset['theme'] !== theme) {
    root.dataset['theme'] = theme;
  }
  return theme;
}

// Picks the knowledge base category new conversations are grounded on. A `?category=Acme/Faq` query string argument is
// written to session storage, so it sticks for the rest of the browser session (an empty `?category=` clears it).
function resolveKnowledgeCategory(storageKey: string): string | null {
  const params = new URLSearchParams(window.location.search);
  const requested = params.has(KNOWLEDGE_CATEGORY_QUERY_PARAM) ? (params.get(KNOWLEDGE_CATEGORY_QUERY_PARAM) || '').trim() : null;
  try {
    if (requested !== null) {
      if (requested) {
        sessionStorage.setItem(storageKey, requested);
      } else {
        sessionStorage.removeItem(storageKey);
      }
    }
    return sessionStorage.getItem(storageKey)?.trim() || null;
  } catch {
    // Session storage can be unavailable (blocked site data, private window) — the category holds for this page load only.
    return requested || null;
  }
}

// Decodes the escapes of a CSS string body (CSS Syntax §4.3.7): `\41 ` hex escapes with their optional whitespace
// terminator, escaped newlines (line continuations, dropped) and any other escaped character (kept as itself).
// Zero, surrogate and out-of-range code points become U+FFFD.
const decodeCssStringEscapes = (body: string) =>
  body.replace(
    /\\(?:([0-9a-f]{1,6})(?:\r\n|[ \t\r\n\f])?|(\r\n|[\r\n\f])|(.))/gisu,
    (_match, hex: string | undefined, continuation: string | undefined, escaped: string | undefined) => {
      if (!hex) {
        return continuation ? '' : (escaped ?? '');
      }
      const codePoint = parseInt(hex, 16);
      const invalid = codePoint === 0 || codePoint > 0x10ffff || (codePoint >= 0xd800 && codePoint <= 0xdfff);
      return String.fromCodePoint(invalid ? 0xfffd : codePoint);
    },
  );

/**
 * Reads a CSS string value such as `"Ava"` (quotes removed, escapes decoded, whitespace collapsed). The result is only
 * ever rendered as text, never as markup.
 */
export function parseCssString(value: string): string {
  const trimmed = value.trim();
  const quoted = /^(["'])(.*)\1$/su.exec(trimmed);
  return (quoted ? decodeCssStringEscapes(quoted[2]) : trimmed).replace(/\s+/gu, ' ').trim();
}

/** Reads a CSS on/off switch such as `--hide-sidebar: true;`: `true` or `1` (quoted or not) is on, anything else off. */
export function parseCssFlag(value: string): boolean {
  return /^(true|1)$/iu.test(parseCssString(value));
}

// A theme can name its assistant next to its colours, `--assistant-name: "Ava";` in its `[data-theme]` block, so one
// host serves every client theme with its own assistant. Read once the theme is on <html>; the host's stylesheets
// (`InjectStylesheet`) are loaded by then, as they block the module scripts.
const readThemeAssistantName = () => parseCssString(getComputedStyle(document.documentElement).getPropertyValue('--assistant-name'));

// Whether this page is the compact `/embed` route the chat widget frames — decided from the address, relative to the
// `<base href>` the host renders, before the router exists (auth and storage settings depend on it).
function isEmbedRoute(): boolean {
  const basePath = new URL(document.baseURI).pathname.replace(/\/$/u, '');
  const pathname = window.location.pathname;
  const relative = pathname.toLowerCase().startsWith(basePath.toLowerCase()) ? pathname.slice(basePath.length) : pathname;
  return /^\/embed(\/|$)/iu.test(relative);
}

// The `widgetOrigins` attribute: space-separated parent origins the host allows to frame `/embed`.
const toOrigins = (value: string | null) => (value || '').split(/\s+/u).filter((origin) => /^https?:\/\//iu.test(origin));

function createAppSettings(): IAppSettings {
  const embed = isEmbedRoute();
  const isTemplate = environment.isTemplate;
  let authority = '', clientId = '', host = '', api = '', culture = '', version = '', scopes = '', path = '', assistantName = '';
  let widgetOrigins: string[] = [];
  if (isTemplate) {
    const appRoot = document.getElementsByTagName('app-root')[0];
    authority = appRoot.getAttribute('authority') || '';
    clientId = appRoot.getAttribute('clientId') || '';
    host = appRoot.getAttribute('host') || '';
    api = appRoot.getAttribute('api') || '';
    path = appRoot.getAttribute('path') || '';
    culture = appRoot.getAttribute('culture') || '';
    version = appRoot.getAttribute('version') || '';
    scopes = appRoot.getAttribute('scopes') || '';
    assistantName = appRoot.getAttribute('assistantName') || '';
    widgetOrigins = toOrigins(appRoot.getAttribute('widgetOrigins'));
    if (!authority || !clientId || !host) {
      throw new Error('Please provide authority, clientId and host as attributes of the app-root element.');
    }
    appRoot.attributes.removeNamedItem('authority');
    appRoot.attributes.removeNamedItem('clientId');
    appRoot.attributes.removeNamedItem('host');
    appRoot.attributes.removeNamedItem('api');
    appRoot.attributes.removeNamedItem('path');
    appRoot.attributes.removeNamedItem('culture');
    appRoot.attributes.removeNamedItem('version');
    appRoot.attributes.removeNamedItem('scopes');
    appRoot.removeAttribute('assistantName');
    appRoot.removeAttribute('widgetOrigins');
  }
  const theme = resolveTheme(embed ? EMBED_THEME_STORAGE_KEY : THEME_STORAGE_KEY);
  return {
    assistant_name: readThemeAssistantName() || assistantName || 'Dex',
    theme,
    knowledge_category: resolveKnowledgeCategory(embed ? EMBED_KNOWLEDGE_CATEGORY_STORAGE_KEY : KNOWLEDGE_CATEGORY_STORAGE_KEY),
    embed,
    widget_origins: widgetOrigins,
    // The generated DexApiService / ChatStreamService append "/api/..." to this base, so it must be the
    // origin (no "/api" suffix) — same shape as the dev environment. Embedded = same origin as the host.
    api_url: !isTemplate ? environment.api_url : (api || [host.replace(/\/$/su, ""), 'api'].join('/')),
    auth_settings: {
      accessTokenExpiringNotificationTime: environment.auth_settings.accessTokenExpiringNotificationTime,
      authority: !isTemplate ? environment.auth_settings.authority : authority,
      // The widget frame never signs in (guests only), and must not renew or watch a session it may share with a
      // same-origin full UI tab.
      automaticSilentRenew: !embed && environment.auth_settings.automaticSilentRenew,
      client_id: !isTemplate ? environment.auth_settings.client_id : clientId,
      filterProtocolClaims: environment.auth_settings.filterProtocolClaims,
      loadUserInfo: environment.auth_settings.loadUserInfo,
      monitorSession: !embed && environment.auth_settings.monitorSession,
      post_logout_redirect_uri: !isTemplate
        ? environment.auth_settings.post_logout_redirect_uri
        : [host.replace(/\/$/su, ''), path.replace(/(^\/)|(\/$)/sug, ''), environment.auth_settings.post_logout_redirect_uri].filter(x => x?.length > 0).join('/'),
      redirect_uri: !isTemplate
        ? environment.auth_settings.redirect_uri
        : [host.replace(/\/$/su, ''), path.replace(/(^\/)|(\/$)/sug, ''), environment.auth_settings.redirect_uri].filter(x => x?.length > 0).join('/'),
      response_type: environment.auth_settings.response_type,
      revokeAccessTokenOnSignout: environment.auth_settings.revokeAccessTokenOnSignout,
      scope: `${environment.auth_settings.scope} ${scopes}`.trim(),
      silent_redirect_uri: !isTemplate
        ? environment.auth_settings.silent_redirect_uri
        : [host.replace(/\/$/su, ''), path.replace(/(^\/)|(\/$)/sug, ''), environment.auth_settings.silent_redirect_uri].filter(x => x?.length > 0).join('/'),
      useRefreshToken: environment.auth_settings.useRefreshToken,
      extraQueryParams: environment.auth_settings.extraQueryParams,
    } as IAuthSettings,
    culture: !isTemplate ? environment.culture : culture,
    isTemplate: environment.isTemplate,
    production: environment.production,
    version: version || '1.0.0',
  };
}

/** Singleton, resolved once at module load (the <app-root> element exists before the bottom-of-body scripts run). */
export const settings = createAppSettings();
