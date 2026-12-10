import { provideZonelessChangeDetection } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { AuthService } from '@indice/ng-auth';
import { NEVER, Observable, Subject, of } from 'rxjs';

import { AuthGuestService } from '../auth/auth-guest.service';
import { ConversationsStore } from './conversations.store';
import { ConversationListItem, ConversationListItemResultSet, DexApiService } from './dex-api.service';

function listOf(...ids: string[]): ConversationListItemResultSet {
  return new ConversationListItemResultSet({
    count: ids.length,
    items: ids.map((id) => new ConversationListItem({ id, title: id.toUpperCase() })),
  });
}

/** Hands out a fresh Subject per `list()` call so response ordering can be driven by the test. */
class ListController {
  readonly pending: Subject<ConversationListItemResultSet>[] = [];

  readonly api = {
    list: () => {
      const subject = new Subject<ConversationListItemResultSet>();
      this.pending.push(subject);
      return subject.asObservable();
    },
    delete: () => of(void 0) as Observable<void>,
  } as unknown as DexApiService;

  emit(index: number, result: ConversationListItemResultSet): void {
    this.pending[index].next(result);
    this.pending[index].complete();
  }
}

describe('ConversationsStore', () => {
  let controller: ListController;
  let store: ConversationsStore;

  beforeEach(() => {
    controller = new ListController();
    TestBed.configureTestingModule({
      providers: [
        provideZonelessChangeDetection(),
        { provide: DexApiService, useValue: controller.api },
        { provide: AuthService, useValue: { user$: NEVER } },
      ],
    });
    store = TestBed.inject(ConversationsStore);
  });

  it('populates the list and clears loading on a plain refresh', () => {
    store.refresh();
    expect(store.loading()).toBe(true);

    controller.emit(0, listOf('c1', 'c2'));

    expect(store.sessions().map((s) => s.id)).toEqual(['c1', 'c2']);
    expect(store.loading()).toBe(false);
  });

  it('does not resurrect a deleted conversation when an older fetch lands after the delete', () => {
    store.refresh();
    store.select('c1');

    // Deletion happens while the list request is still on the wire.
    store.remove('c1');
    expect(store.sessions().map((s) => s.id)).withContext('optimistically dropped').toEqual([]);

    // The response was issued before the delete and still contains c1.
    controller.emit(0, listOf('c1', 'c2'));

    expect(store.sessions().map((s) => s.id)).withContext('no ghost row').toEqual([]);
    expect(store.loading()).withContext('not stranded on skeletons').toBe(false);
    expect(store.activeId()).withContext('open conversation cleared').toBeNull();
  });

  it('ignores a superseded fetch when two refreshes overlap', () => {
    store.refresh();
    store.refresh();
    expect(controller.pending.length).toBe(2);

    controller.emit(1, listOf('fresh'));
    controller.emit(0, listOf('stale'));

    expect(store.sessions().map((s) => s.id)).toEqual(['fresh']);
    expect(store.loading()).toBe(false);
  });

  it('restores the row when the server refuses the delete', () => {
    const failing = {
      list: () => of(listOf('c1')),
      delete: () => new Observable<void>((s) => s.error(new Error('nope'))),
    } as unknown as DexApiService;
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({
      providers: [
        provideZonelessChangeDetection(),
        { provide: DexApiService, useValue: failing },
        { provide: AuthService, useValue: { user$: NEVER } },
      ],
    });
    const s = TestBed.inject(ConversationsStore);

    s.refresh();
    expect(s.sessions().map((x) => x.id)).toEqual(['c1']);

    s.remove('c1');

    expect(s.sessions().map((x) => x.id)).withContext('rolled back').toEqual(['c1']);
    expect(s.error()).toBe('Could not delete the conversation.');
  });

  it('empties the rail and starts a new chat when the guest session is cleared', () => {
    const guest = TestBed.inject(AuthGuestService);
    guest.capture({ accessToken: 'tok', expiresIn: 3600 });
    store.refresh();
    controller.emit(0, listOf('c1'));
    store.select('c1');

    guest.clear();

    expect(store.sessions()).withContext('rows belonged to the old guest').toEqual([]);
    expect(store.activeId()).toBeNull();
    sessionStorage.removeItem('dex.guest.session');
  });

  it('resets synchronously when a cleared guest is replaced before any change detection', () => {
    const guest = TestBed.inject(AuthGuestService);
    guest.capture({ accessToken: 'old', expiresIn: 3600 });
    store.refresh();
    controller.emit(0, listOf('c1'));
    store.select('c1');

    guest.clear();
    guest.capture({ accessToken: 'new', expiresIn: 3600 });

    expect(store.sessions()).withContext('rows belonged to the old guest').toEqual([]);
    expect(store.activeId()).toBeNull();
    sessionStorage.removeItem('dex.guest.session');
  });

  it('resets when a guest is captured and cleared before any change detection', () => {
    const guest = TestBed.inject(AuthGuestService);
    store.select('c1');

    guest.capture({ accessToken: 'tok', expiresIn: 3600 });
    guest.clear();

    expect(store.activeId()).toBeNull();
    sessionStorage.removeItem('dex.guest.session');
  });

  it('counts every new chat, even when none was open', () => {
    const before = store.newChatGeneration();

    store.startNew();
    store.startNew();

    expect(store.activeId()).toBeNull();
    expect(store.newChatGeneration()).toBe(before + 2);
  });

  it('does not count a cleared guest as a new chat', () => {
    const guest = TestBed.inject(AuthGuestService);
    guest.capture({ accessToken: 'tok', expiresIn: 3600 });
    store.select('c1');
    const before = store.newChatGeneration();

    guest.clear();

    expect(store.activeId()).toBeNull();
    expect(store.newChatGeneration()).withContext('a create in flight must not be reset').toBe(before);
    sessionStorage.removeItem('dex.guest.session');
  });
});
