import { ChangeDetectionStrategy, Component, DestroyRef, computed, effect, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Router } from '@angular/router';
import { Subscription } from 'rxjs';

import { AgentInfo, ChatMessagePart, ChatTopic, DexApiService, DexChatResponse, IChatMessagePart, LikeRequest } from '../../core/services/dex-api.service';
import { AuthGuestService } from '../../core/auth/auth-guest.service';
import { ChatStreamFrame, ChatStreamService } from '../../core/services/chat-stream.service';
import { EmbedBridgeService } from '../../core/embed/embed-bridge.service';
import { EMBED_MODE } from '../../core/embed/embed-mode';
import { assistantName } from '../../core/models/brand';
import { KNOWLEDGE_CATEGORY } from '../../core/models/knowledge-category';
import { ConversationsStore } from '../../core/services/conversations.store';
import { JsonPointerPatch } from '../../core/services/json-pointer-patch';
import { ChatComposerComponent } from './chat-composer.component';
import { ChatThreadComponent } from './chat-thread.component';
import { ThreadMessage, responseToThreadMessage, toThreadMessage } from './chat.models';
import { HITL_REQUEST_MEDIA_TYPE, hitlResponseParts, parseHitlRequest, textParts } from './parts/part-contracts';

/**
 * The Dex chat surface: conversation thread + composer, wired to the streaming API.
 *
 * Which conversation is open is owned by `ConversationsStore` — the rail (in the shell) sets it,
 * this page renders it. `loadedId` records the thread actually fetched so a session the stream
 * just created is adopted without a redundant round-trip.
 */
@Component({
  selector: 'app-chat-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [ChatThreadComponent, ChatComposerComponent],
  templateUrl: './chat-page.component.html',
})
export class ChatPageComponent {
  /** Display name of the assistant. */
  protected readonly assistantName = assistantName;

  private readonly dex = inject(DexApiService);
  private readonly streamSvc = inject(ChatStreamService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly store = inject(ConversationsStore);
  private readonly router = inject(Router);
  private readonly guest = inject(AuthGuestService);
  /** The widget frame's channel to the hosting page — only in embed mode, where the shell has already created it. */
  private readonly bridge = inject(EMBED_MODE) ? inject(EmbedBridgeService) : null;

  protected readonly messages = signal<ThreadMessage[]>([]);
  protected readonly threadLoading = signal(false);

  /**
   * Starter prompts shown on the empty conversation canvas, from the knowledge base the conversation is grounded on
   * (GET /my/chats/suggestions); none when they cannot be loaded.
   */
  protected readonly examplePrompts = signal<string[]>([]);
  /** A brand-new, unsent chat — the hero and composer render centered, ChatGPT-style. Never while there is an error to show. */
  protected readonly isEmptySession = computed(
    () =>
      this.messages().length === 0 &&
      !this.isStreaming() &&
      !this.threadLoading() &&
      !this.error() &&
      !this.store.activeId(),
  );

  /**
   * The human-in-the-loop question the thread is waiting on, if any — the latest turn is the assistant's and it
   * carries a request part. Derived rather than stored, so it survives a thread reload and clears itself the moment
   * `send` appends the user turn, exactly like the `isLatest` rule that disables a spent options list.
   */
  protected readonly pendingHitlRequest = computed(() => {
    const messages = this.messages();
    const latest = messages[messages.length - 1];
    if (latest?.role !== 'Assistant') {
      return null;
    }
    const part = latest.content.parts?.find((candidate) => candidate.contentType === HITL_REQUEST_MEDIA_TYPE);
    return part ? parseHitlRequest(part.value, part.requestId, part.name) : null;
  });

  protected readonly isStreaming = signal(false);
  /** The DexChatResponse the stream is assembling — the invariant says the patched document IS one. */
  protected readonly streamResponse = signal<DexChatResponse | null>(null);
  protected readonly streamingMessage = computed(() => responseToThreadMessage(this.streamResponse()));
  protected readonly currentStep = signal<string | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly questionsTotal = signal<number | null>(null);
  /** Whether the open conversation is read-only — the composer disables and no new turns are sent. */
  protected readonly conversationReadOnly = signal(false);

  /** The modes discovered from GET /agents; empty (picker hidden) when discovery fails. */
  protected readonly agents = signal<AgentInfo[]>([]);
  /** The composer's picked mode; `null` falls back to the first discovered agent. */
  protected readonly selectedAgentName = signal<string | null>(null);  /**
   * The record this visit is about, deep-linked as `?refid=...&reftype=...`. It is sent once, with the
   * conversation-creating turn, and grounds the server-side workflow so it can skip asking what the visit is
   * about. Follow-up turns carry nothing: the conversation is already grounded.
   */
  private readonly externalReference = signal<ChatTopic | null>(readExternalReference());
  /** The knowledge base category (`?category=...`) every conversation this page creates is grounded on — never spent. */
  private readonly knowledgeCategory = inject(KNOWLEDGE_CATEGORY);
  /** The deep-linked conversation could not be started — the error offers to try again. */
  protected readonly startupFailed = signal(false);
  /**
   * The reference of the conversation being started by itself, kept until its first turn completes: the address bar no
   * longer carries it once the conversation exists, and a failed start must still be retryable.
   */
  private startupReference: ChatTopic | null = null;
  /** Whether the deep link may still start its conversation — until the visitor opens or starts another one. */
  private autostartArmed = !!this.externalReference()?.referenceId;
  private destroyed = false;

  /** The raw patch target for the turn's `delta` frames — plain JSON; `streamResponse` is its typed projection. */
  private streamDocument: Record<string, any> = {};
  private patcher = new JsonPointerPatch();
  private streamSub?: Subscription;
  private threadSub?: Subscription;
  /** The conversation whose thread is on screen — `null` for an unsent new chat. */
  private loadedId: string | null = null;
  /** The store's `newChatGeneration` this page last acted on — a newer one is a new chat even when no id changed. */
  private loadedGeneration = this.store.newChatGeneration();

  constructor() {
    this.destroyRef.onDestroy(() => (this.destroyed = true));
    let firstRun = true;
    effect(() => {
      const id = this.store.activeId();
      const generation = this.store.newChatGeneration();
      if (id === this.loadedId && generation === this.loadedGeneration) {
        // Already on screen, or a session this page just streamed into existence.
        firstRun = false;
        return;
      }
      if (!firstRun) {
        // The visitor opened another conversation or a new chat: the deep link no longer starts one by itself, and a
        // failed start is no longer theirs to retry.
        this.autostartArmed = false;
        this.startupReference = null;
      }
      firstRun = false;
      this.loadedId = id;
      this.loadedGeneration = generation;
      if (id) {
        this.loadThread(id);
      } else {
        this.resetThread();
      }
    });
    // The widget resumes the chat it had open for this record; when that chat's guest turns out to be dead, the guest is
    // dropped (and the chat with it) — start the record's conversation afresh rather than leave an empty page.
    this.guest.cleared$.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(() => {
      if (!this.autostartArmed || this.isStreaming() || this.store.activeId() || !this.externalReference()?.referenceId) {
        return;
      }
      this.loadedId = null;
      this.resetThread();
      this.autostart();
    });
    this.loadAgents();
    this.loadSuggestions();
    this.autostart();
  }

  protected setLike(change: { messageId: string; like: boolean | null }): void {
    const sessionId = this.store.activeId();
    if (!sessionId) {
      return;
    }
    const previous = this.messages();
    // Optimistic: reflect the rating immediately, roll back if the server rejects it.
    this.messages.update((list) =>
      list.map((message) => (message.messageId === change.messageId ? { ...message, liked: change.like } : message)),
    );
    this.dex
      .like(sessionId, change.messageId, new LikeRequest({ like: change.like ?? undefined }))
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        error: () => {
          this.messages.set(previous);
          this.error.set('Could not save your feedback.');
        },
      });
  }

  protected send(text: string): void {
    const value = text.trim();
    if (!value || this.isStreaming() || this.conversationReadOnly()) {
      return;
    }
    this.cancelStream();
    this.error.set(null);
    // The visitor has taken over from a deep-linked start that failed; the create below still carries the reference.
    this.startupReference = null;
    this.startupFailed.set(false);
    // Read before the turn is appended: once it is, this message is no longer the latest and the request is spent.
    // The answer rides on whatever the next turn is, so typing in the composer answers just as the inline form does.
    const pending = this.pendingHitlRequest();
    const parts = pending ? hitlResponseParts(pending, value) : textParts(value);
    this.messages.update((list) => [
      ...list,
      {
        role: 'User',
        content: { parts: parts.map((part) => new ChatMessagePart(part)) },
        createdAt: new Date(),
      },
    ]);
    this.startTurn(parts, this.selectedAgentName() ?? this.agents()[0]?.name ?? null);
  }

  /**
   * Starts the conversation by itself when the page was deep-linked with a `refid` (`reftype` is optional): an empty turn
   * that carries only the reference, so no user bubble is shown and the server stores no user message. The agent is
   * left to the server's default, which routes a grounded conversation to its workflow.
   */
  private autostart(): void {
    if (!this.canAutostart()) {
      return;
    }
    if (!this.bridge) {
      this.startGrounded();
      return;
    }
    // In the widget the create mints the guest, and the visitor's name only counts then: wait for the hosting page to
    // say who the visitor is (or that it does not know) before starting.
    void this.bridge.configured.then(() => {
      if (!this.destroyed && this.canAutostart()) {
        this.startGrounded();
      }
    });
  }

  private canAutostart(): boolean {
    return this.autostartArmed && !!this.externalReference()?.referenceId && !this.store.activeId() && !this.isStreaming();
  }

  private startGrounded(): void {
    this.startupReference = this.externalReference();
    this.startupFailed.set(false);
    this.startTurn([], null);
  }

  /**
   * Tries the deep-linked start again after it failed. A failure after the server created the conversation leaves that
   * conversation behind; a fresh one is grounded rather than replaying the reference into it.
   */
  protected retryStartup(): void {
    const reference = this.startupReference;
    if (!reference || this.isStreaming()) {
      return;
    }
    if (this.store.activeId()) {
      // Claim the change, so the effect neither reloads nor resets what is started below.
      this.loadedId = null;
      this.store.startNew();
      this.loadedGeneration = this.store.newChatGeneration();
    }
    this.resetThread();
    this.externalReference.set(reference);
    this.startGrounded();
  }

  /** The deep-linked start did not complete: say so, and offer to try again. */
  private failStartup(message: string): void {
    this.error.set(message);
    this.startupFailed.set(true);
  }

  /** Opens the stream for a turn — creating the conversation when none is open — and feeds its frames to the thread. */
  private startTurn(parts: IChatMessagePart[], agentName: string | null): void {
    this.isStreaming.set(true);
    this.streamResponse.set(null);
    this.currentStep.set('Working…');
    this.streamDocument = {};
    this.patcher = new JsonPointerPatch();

    const sessionId = this.store.activeId();
    const stream$ = sessionId
      ? this.streamSvc.streamMessage(sessionId, parts, agentName)
      : this.streamSvc.streamCreate(parts, agentName, this.creationTopic());
    this.streamSub = stream$.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (frame) => this.onFrame(frame),
      error: (err: unknown) => {
        this.isStreaming.set(false);
        this.currentStep.set(null);
        const message = err instanceof Error ? err.message : 'The request failed.';
        if (this.startupReference) {
          this.failStartup(message);
        } else {
          this.error.set(message);
        }
      },
      complete: () => {
        if (this.isStreaming() && this.startupReference) {
          this.failStartup('The connection closed before the conversation could start.');
        }
        this.finalizeIfStreaming();
      },
    });
  }

  /** The topic a new conversation is created with: the deep-linked reference while it is not spent, and the knowledge category. */
  private creationTopic(): ChatTopic | null {
    const reference = this.externalReference();
    if (!reference?.referenceId && !this.knowledgeCategory) {
      return null;
    }
    return new ChatTopic({
      referenceId: reference?.referenceId,
      referenceType: reference?.referenceType,
      category: this.knowledgeCategory ?? undefined,
    });
  }

  protected stop(): void {
    this.cancelStream();
    this.finalizeIfStreaming();
  }

  private onFrame(frame: ChatStreamFrame): void {
    switch (frame.type) {
      case 'start':
        if (!this.store.activeId() && frame.conversationId) {
          // Claim the id before publishing it, so the effect sees no change and skips the fetch.
          this.loadedId = frame.conversationId;
          // The reference still set here is the one the creating request carried.
          this.store.adopt(frame.conversationId, this.externalReference());
          this.externalReference.set(null);
          // Drop the deep link from the address bar, so a reload does not ground (or autostart) a second conversation.
          void this.router.navigate([], {
            queryParams: { refid: null, reftype: null },
            queryParamsHandling: 'merge',
            replaceUrl: true,
          });
        }
        break;
      case 'status':
        this.currentStep.set(frame.value ?? null);
        break;
      case 'delta':
        this.patcher.apply(this.streamDocument, frame);
        this.streamResponse.set(DexChatResponse.fromJS(this.streamDocument));
        break;
      case 'error':
        // The document is abandoned per protocol — the server persisted no answer.
        if (this.startupReference) {
          this.failStartup(frame.reason ?? 'The assistant could not start the conversation.');
        } else {
          this.error.set(frame.reason ?? 'The assistant could not complete the answer.');
        }
        this.resetStreamingState();
        break;
      case 'done':
        this.finalize();
        break;
    }
  }

  /** Terminal success: the assembled document is complete — settle it into the thread. */
  private finalize(): void {
    // The deep-linked conversation has started: nothing is left to retry.
    this.startupReference = null;
    this.startupFailed.set(false);
    const answer = this.streamingMessage();
    if (answer) {
      this.messages.update((list) => [...list, answer]);
    }
    this.questionsTotal.set(this.streamResponse()?.usage?.questionsLimitCount ?? null);
    this.resetStreamingState();
    // Refresh the rail so the new/updated session and its title appear in order.
    this.store.refresh();
  }

  /** Stream ended without `done` (stop pressed / connection closed): keep the partial answer visible. */
  private finalizeIfStreaming(): void {
    if (!this.isStreaming()) {
      return;
    }
    const partial = this.streamingMessage();
    if (partial?.content.parts?.some((part) => part.value)) {
      this.messages.update((list) => [...list, partial]);
    }
    this.resetStreamingState();
  }

  private resetStreamingState(): void {
    this.isStreaming.set(false);
    this.streamResponse.set(null);
    this.currentStep.set(null);
  }

  /** Fetch and show an existing conversation, superseding any load still in flight. */
  private loadThread(id: string): void {
    this.cancelStream();
    this.threadSub?.unsubscribe();
    this.threadLoading.set(true);
    this.error.set(null);
    this.startupFailed.set(false);
    this.streamResponse.set(null);
    this.currentStep.set(null);
    this.isStreaming.set(false);
    this.conversationReadOnly.set(false);
    this.threadSub = this.dex
      .getChatSession(id)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (session) => {
          this.messages.set((session.messages ?? []).map(toThreadMessage));
          this.questionsTotal.set(session.usage?.questionsLimitCount ?? null);
          this.conversationReadOnly.set(session.readOnly ?? false);
          this.threadLoading.set(false);
        },
        error: () => {
          this.threadLoading.set(false);
          this.error.set('Could not load this conversation.');
        },
      });
  }

  /** Clear the surface for an unsent new chat. */
  private resetThread(): void {
    this.cancelStream();
    this.threadSub?.unsubscribe();
    this.threadSub = undefined;
    this.messages.set([]);
    this.streamResponse.set(null);
    this.currentStep.set(null);
    this.error.set(null);
    this.startupFailed.set(false);
    this.isStreaming.set(false);
    this.threadLoading.set(false);
    this.questionsTotal.set(null);
    this.conversationReadOnly.set(false);
  }

  private loadAgents(): void {
    this.dex
      .discovery()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (agents) => this.agents.set(agents ?? []),
        // Non-fatal: without a modes list the picker stays hidden and requests carry no agentName.
        error: () => this.agents.set([]),
      });
  }

  private loadSuggestions(): void {
    // The server answers in the request's culture (the host's request localization middleware).
    this.dex
      .suggestions(this.knowledgeCategory)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (suggestions) => this.examplePrompts.set(suggestions?.prompts ?? []),
        // Non-fatal: the canvas simply offers no starters.
        error: () => this.examplePrompts.set([]),
      });
  }

  private cancelStream(): void {
    this.streamSub?.unsubscribe();
    this.streamSub = undefined;
  }
}

/** Reads the `refid`/`reftype` deep-link parameters of the hosting page, if any. */
function readExternalReference(): ChatTopic | null {
  if (typeof window === 'undefined') {
    return null;
  }
  const params = new URLSearchParams(window.location.search);
  const referenceId = params.get('refid')?.trim();
  const referenceType = params.get('reftype')?.trim();
  return referenceId ? new ChatTopic({
    referenceId: referenceId,
    referenceType: referenceType
  }) : null;
}
