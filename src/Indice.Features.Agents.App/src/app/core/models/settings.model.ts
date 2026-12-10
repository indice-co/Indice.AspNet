/** Resolved application settings, built once at startup by `createAppSettings()` in settings.ts. */
export interface IAppSettings {
  /** Display name of the assistant, shown wherever the UI names it: the theme's `--assistant-name` CSS property, else the host's `AgentsUIOptions.AssistantName`, else `Dex`. */
  assistant_name: string;
  /** Theme the app started with: session storage `theme` (fed by the `?uitheme=` query string argument), else the host's `<html data-theme>` (`AgentsUIOptions.Theme`), else `dex`. */
  theme: string;
  /**
   * Knowledge base category every conversation this tab creates is grounded on: session storage (fed by the `?category=`
   * query string argument, e.g. `Acme/Faq`), else `null`. Retrieval is limited to documents under that category path.
   */
  knowledge_category: string | null;
  /** Whether this page is the compact `/embed` route framed by the chat widget (`widget.js`). Guests only: no sign-in, and no use of a signed-in user. */
  embed: boolean;
  /** Parent origins allowed to frame `/embed` and talk to it over `postMessage` (`AgentsUIOptions.Widget.AllowedOrigins`). */
  widget_origins: string[];
  api_url: string;
  auth_settings: IAuthSettings;
  culture: string;
  isTemplate: boolean;
  production: boolean;
  version: string;
}

/** OIDC settings consumed by `@indice/ng-auth` via the `AUTH_SETTINGS` token. */
export interface IAuthSettings {
  accessTokenExpiringNotificationTime: number;
  authority: string;
  automaticSilentRenew: boolean;
  client_id: string;
  filterProtocolClaims: boolean;
  loadUserInfo: boolean;
  monitorSession: boolean;
  post_logout_redirect_uri: string;
  redirect_uri: string;
  response_type: string;
  revokeAccessTokenOnSignout: boolean;
  scope: string;
  silent_redirect_uri: string;
  useRefreshToken: boolean;
  extraQueryParams: Record<string, unknown>;
}
