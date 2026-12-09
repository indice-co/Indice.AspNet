import {
  HttpBackend,
  HttpClient,
  HttpErrorResponse,
  HttpEvent,
  HttpRequest,
  HttpResponse,
  provideHttpClient,
  withInterceptors,
  withXhr,
} from '@angular/common/http';
import { Injectable, Provider, inject, provideZonelessChangeDetection } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { AUTH_SETTINGS, AuthService } from '@indice/ng-auth';
import { provideMarkdown } from 'ngx-markdown';
import { Observable, of, throwError, timer } from 'rxjs';
import { mergeMap } from 'rxjs/operators';

import { AuthGuestService } from '../../core/auth/auth-guest.service';
import { authInterceptor } from '../../core/auth/auth.interceptor';
import { ShellComponent } from '../../core/layout/shell.component';
import { KNOWLEDGE_CATEGORY } from '../../core/models/knowledge-category';
import { ConversationsStore } from '../../core/services/conversations.store';
import { DEX_API_BASE_URL, DexApiService } from '../../core/services/dex-api.service';
import { ChatPageComponent } from './chat-page.component';

const API = 'https://dex.test';
const GUEST_KEY = 'dex.guest.session';
const DEAD = 'Bearer dead';
const DEEP_LINK = '/?uitheme=acme&refid=order-7&reftype=order&utm_source=mail';

/** The server behind `HttpClient`: rejects the dead guest credential, answers everyone else with empty data. */
class FakeServer implements HttpBackend {
  handle(request: HttpRequest<unknown>): Observable<HttpEvent<unknown>> {
    return timer(5).pipe(
      mergeMap(() =>
        request.headers.get('Authorization') === DEAD
          ? throwError(() => new HttpErrorResponse({ status: 401, statusText: 'Unauthorized', url: request.url }))
          : of(new HttpResponse({ status: 200, body: { items: [], messages: [] } })),
      ),
    );
  }
}

/** The conversation list and thread go through `HttpClient`, so the real `authInterceptor` sees their 401s. */
@Injectable()
class FakeDexApi {
  private readonly http = inject(HttpClient);
  list() {
    return this.http.get<{ items: unknown[] }>(`${API}/my/chats`);
  }
  getChatSession(id: string) {
    return this.http.get<{ messages: unknown[] }>(`${API}/my/chats/${id}`);
  }
  discovery() {
    return of([]);
  }
  /** The categories the starters were asked for. */
  readonly suggestionRequests: (string | null | undefined)[] = [];
  suggestions(category: string | null | undefined) {
    this.suggestionRequests.push(category);
    return of({ prompts: ['What can you help me with?', 'How do I pay?'] });
  }
  delete() {
    return of(void 0);
  }
}

interface CreateCall {
  authorization: string | null;
  body: { parts: unknown[]; topic?: { referenceId?: string; referenceType?: string; category?: string } };
}

const sse = (frames: object[]) =>
  new Response(frames.map((frame) => `data: ${JSON.stringify(frame)}\n\n`).join(''), {
    status: 200,
    headers: { 'Content-Type': 'text/event-stream' },
  });

const started = (id: string, token: string) =>
  sse([
    { type: 'start', conversationId: id, guestSession: { accessToken: token, tokenType: 'Bearer', expiresIn: 3600 } },
    {
      type: 'delta',
      op: 'add',
      path: '/messages',
      value: [{ role: 'Assistant', content: { parts: [{ contentType: 'text/markdown', value: 'About order 7' }] } }],
    },
    { type: 'done' },
  ]);

/**
 * The deep link's real startup sequence: the address the page was opened with, the shell (which lists the returning
 * guest's conversations) and the chat page under the router, the real stream client over a stubbed `fetch`, and the
 * real guest credential and interceptor.
 */
describe('ChatPageComponent deep link startup', () => {
  const originalUrl = window.location.href;
  let creates: CreateCall[];
  let respond: (call: CreateCall, index: number) => Response;
  let harness: RouterTestingHarness;

  /** Polls until `condition` holds, settling the page between checks (the markdown renderer lands asynchronously). */
  async function until(condition: () => boolean, what: string): Promise<void> {
    for (let i = 0; i < 200 && !condition(); i++) {
      await new Promise((resolve) => setTimeout(resolve, 10));
      await harness.fixture.whenStable();
    }
    expect(condition()).withContext(what).toBeTrue();
  }

  async function open(url: string, providers: Provider[] = []): Promise<void> {
    // The page reads the deep link from the address it was opened with, before the router has settled.
    history.replaceState(null, '', url);
    TestBed.configureTestingModule({
      providers: [
        provideZonelessChangeDetection(),
        provideRouter([{ path: '', component: ShellComponent, children: [{ path: '', component: ChatPageComponent }] }]),
        provideHttpClient(withXhr(), withInterceptors([authInterceptor])),
        { provide: HttpBackend, useClass: FakeServer },
        provideMarkdown(),
        {
          provide: AuthService,
          useValue: {
            user$: of(null),
            getCurrentUser: () => null,
            getAuthorizationHeaderValue: () => '',
            signinRedirect: () => undefined,
            signoutRedirect: () => undefined,
          },
        },
        { provide: AUTH_SETTINGS, useValue: { authority: 'https://my.indice.gr' } },
        { provide: DEX_API_BASE_URL, useValue: API },
        { provide: DexApiService, useClass: FakeDexApi },
        ...providers,
      ],
    });
    harness = await RouterTestingHarness.create(url);
  }

  const page = () => document.querySelector('app-chat-page') as HTMLElement;
  const activeId = () => TestBed.inject(ConversationsStore).activeId();
  const url = () => TestBed.inject(Router).url;
  const guestToken = () => TestBed.inject(AuthGuestService).session()?.accessToken ?? null;
  const tryAgain = () =>
    Array.from(page().querySelectorAll('button')).find((button) => button.textContent?.trim() === 'Try again');

  beforeEach(() => {
    sessionStorage.removeItem(GUEST_KEY);
    creates = [];
    respond = (_, index) => started(`c-${index + 1}`, `guest-${index + 1}`);
    spyOn(window, 'fetch').and.callFake(async (input: RequestInfo | URL, init?: RequestInit) => {
      expect(String(input)).toBe(`${API}/my/chats/stream`);
      const headers = (init?.headers ?? {}) as Record<string, string>;
      const call: CreateCall = { authorization: headers['Authorization'] ?? null, body: JSON.parse(String(init?.body)) };
      creates.push(call);
      return respond(call, creates.length - 1);
    });
  });

  afterEach(() => {
    history.replaceState(null, '', originalUrl);
    sessionStorage.removeItem(GUEST_KEY);
  });

  it('starts one grounded conversation for a fresh visitor and drops only the reference from the address', async () => {
    await open(DEEP_LINK);
    await until(() => activeId() === 'c-1', 'conversation adopted');

    expect(creates.length).toBe(1);
    expect(creates[0].authorization).toBeNull();
    expect(creates[0].body.parts).toEqual([]);
    expect(creates[0].body.topic).toEqual({ referenceId: 'order-7', referenceType: 'order' });
    await until(() => !url().includes('refid'), 'reference dropped from the address');
    expect(url()).toContain('uitheme=acme');
    expect(url()).toContain('utm_source=mail');
    expect(url()).not.toContain('reftype');
    await until(() => page().textContent!.includes('About order 7'), 'first answer shown');
  });

  it('starts the grounded conversation for a returning guest whose credential the server no longer accepts', async () => {
    sessionStorage.setItem(GUEST_KEY, JSON.stringify({ accessToken: 'dead', tokenType: 'Bearer', subject: null, expiresAt: null }));
    respond = (call) => (call.authorization === DEAD ? new Response('', { status: 401 }) : started('c-1', 'fresh'));

    await open(DEEP_LINK);
    await until(() => activeId() === 'c-1', 'conversation adopted');
    await until(() => page().textContent!.includes('About order 7'), 'first answer shown');

    expect(creates.map((call) => call.authorization)).toEqual([DEAD, null]);
    expect(creates[1].body.topic).toEqual({ referenceId: 'order-7', referenceType: 'order' });
    expect(guestToken()).withContext('the newly minted guest').toBe('fresh');
    expect(page().querySelector('[role="alert"]')).toBeNull();
  });

  it('shows a failed start and retries it with the same reference', async () => {
    respond = (_, index) => (index === 0 ? new Response('', { status: 503 }) : started('c-2', 'guest'));

    await open(DEEP_LINK);
    await until(() => !!page().querySelector('[role="alert"]'), 'failure shown');
    expect(page().textContent).not.toContain('What can I help with?');
    expect(url()).withContext('kept for a reload').toContain('refid=order-7');

    expect(tryAgain()).withContext('actionable').toBeDefined();
    tryAgain()!.click();

    await until(() => activeId() === 'c-2', 'retried conversation adopted');
    expect(creates.length).toBe(2);
    expect(creates[1].body.topic).toEqual({ referenceId: 'order-7', referenceType: 'order' });
    await until(() => !page().querySelector('[role="alert"]'), 'failure cleared');
  });

  it('grounds a new conversation when the start fails after the server created one', async () => {
    respond = (_, index) =>
      index === 0
        ? sse([
            { type: 'start', conversationId: 'c-1', guestSession: { accessToken: 'guest', expiresIn: 3600 } },
            { type: 'error', reason: 'Workflow failed' },
          ])
        : started('c-2', 'guest');

    await open(DEEP_LINK);
    await until(() => page().textContent!.includes('Workflow failed'), 'failure shown');
    expect(tryAgain()).withContext('actionable').toBeDefined();
    tryAgain()!.click();

    await until(() => activeId() === 'c-2', 'new conversation adopted');
    expect(creates.length).toBe(2);
    expect(creates[1].authorization).toBe('Bearer guest');
    expect(creates[1].body.topic).toEqual({ referenceId: 'order-7', referenceType: 'order' });
  });

  it('clears a failed start when the visitor asks for a new chat, and starts nothing by itself', async () => {
    respond = () => new Response('', { status: 503 });

    await open(DEEP_LINK);
    await until(() => !!page().querySelector('[role="alert"]'), 'failure shown');
    expect(activeId()).withContext('failed before the start frame').toBeNull();

    const newChat = Array.from(document.querySelectorAll('app-sidebar button')).find(
      (button) => button.textContent?.trim() === 'New chat' || button.getAttribute('aria-label') === 'New chat',
    ) as HTMLButtonElement | undefined;
    expect(newChat).withContext('the rail offers a new chat').toBeDefined();
    newChat!.click();

    await until(() => !page().querySelector('[role="alert"]'), 'failure cleared');
    await until(() => page().textContent!.includes('What can I help with?'), 'empty chat shown');
    await new Promise((resolve) => setTimeout(resolve, 50));
    expect(creates.length).withContext('no second start').toBe(1);
  });

  it('starts nothing for a link without a reference', async () => {
    await open('/?uitheme=acme');
    await harness.fixture.whenStable();
    await new Promise((resolve) => setTimeout(resolve, 50));

    expect(creates.length).toBe(0);
    expect(page().textContent).toContain('What can I help with?');
  });

  it('grounds every conversation the page creates on the knowledge category, after the reference is spent too', async () => {
    await open(DEEP_LINK, [{ provide: KNOWLEDGE_CATEGORY, useValue: 'Acme/Faq' }]);
    await until(() => activeId() === 'c-1', 'conversation adopted');
    expect(creates[0].body.topic).toEqual({ referenceId: 'order-7', referenceType: 'order', category: 'Acme/Faq' });

    TestBed.inject(ConversationsStore).startNew();
    await until(() => activeId() === null, 'new chat opened');
    const chatPage = harness.fixture.debugElement.query(By.directive(ChatPageComponent)).componentInstance as unknown as {
      send(text: string): void;
    };
    chatPage.send('What are your opening hours?');

    await until(() => creates.length === 2, 'second conversation created');
    expect(creates[1].body.topic).toEqual({ category: 'Acme/Faq' });
  });

  it('starts nothing by itself for a knowledge category without a reference', async () => {
    await open('/?uitheme=acme', [{ provide: KNOWLEDGE_CATEGORY, useValue: 'Acme' }]);
    await harness.fixture.whenStable();
    await new Promise((resolve) => setTimeout(resolve, 50));

    expect(creates.length).toBe(0);
  });

  it('offers the starters of the knowledge base the page is grounded on', async () => {
    await open('/?uitheme=acme', [{ provide: KNOWLEDGE_CATEGORY, useValue: 'Acme/Faq' }]);
    const starters = () =>
      Array.from(page().querySelectorAll('.flex-wrap > button')).map((button) => button.textContent?.trim());
    await until(() => starters().length === 2, 'starters shown');

    expect(starters()).toEqual(['What can you help me with?', 'How do I pay?']);
    expect((TestBed.inject(DexApiService) as unknown as FakeDexApi).suggestionRequests).toEqual(['Acme/Faq']);
  });
});
