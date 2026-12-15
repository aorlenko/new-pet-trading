import type { TraderIdentity } from "../identity/client";

const selectors = [
  "newSupply", "traderPanel", "petLifecycle", "marketView", "petAnalysis",
  "ownBids", "sellerActiveBid", "notifications", "leaderboard",
] as const;

export type RefreshResource = typeof selectors[number];

export type RefreshResult<T> =
  | { status: "idle" }
  | { status: "ready"; data: T }
  | { status: "error"; error: unknown };

export interface RefreshQuery<T> {
  resources: readonly RefreshResource[];
  read: (signal: AbortSignal) => Promise<T>;
  update: (result: RefreshResult<T>) => void;
}

interface RegisteredQuery {
  resources: ReadonlySet<RefreshResource>;
  refetch: () => void;
  clear: () => void;
}

function readResources(data: string): RefreshResource[] {
  try {
    const message = JSON.parse(data);
    if (Array.isArray(message?.resources)) {
      return selectors.filter(selector => message.resources.includes(selector));
    }
  } catch {
    // Ignore malformed signals and keep listening.
  }
  return [];
}

export class RefreshSubscription {
  private readonly queries = new Set<RegisteredQuery>();
  private traderId: string | null = null;
  private source: EventSource | null = null;

  /**
   * The session owner calls this after loading the authenticated Trader.
   * Set null before signing out or replacing the session cookie.
   */
  setTrader(trader: Pick<TraderIdentity, "traderId"> | null): void {
    const traderId = trader?.traderId ?? null;
    if (traderId === this.traderId) {
      return;
    }

    const hadTrader = this.traderId !== null;
    this.source?.close();
    this.source = null;
    this.traderId = traderId;
    if (hadTrader) {
      for (const query of this.queries) {
        query.clear();
      }
    }

    if (traderId === null) {
      return;
    }

    const source = new EventSource("/api/v1/refresh");
    this.source = source;

    // Opening the stream also covers changes between the initial HTTP reads
    // and subscription, as well as any interval spent disconnected.
    source.addEventListener("open", () => {
      if (this.source === source) {
        this.refetch();
      }
    });
    source.addEventListener("refresh", (event: MessageEvent<string>) => {
      if (this.source === source) {
        this.refetch(readResources(event.data));
      }
    });
    this.refetch();
  }

  register<T>(query: RefreshQuery<T>): () => void {
    let activeRead: AbortController | undefined;
    const registration: RegisteredQuery = {
      resources: new Set(query.resources),
      refetch: async () => {
        activeRead?.abort();
        const request = new AbortController();
        activeRead = request;
        let result: RefreshResult<T>;
        try {
          result = { status: "ready", data: await query.read(request.signal) };
        } catch (error) {
          result = { status: "error", error };
        }

        if (!request.signal.aborted) {
          activeRead = undefined;
          query.update(result);
        }
      },
      clear: () => {
        activeRead?.abort();
        activeRead = undefined;
        query.update({ status: "idle" });
      },
    };

    this.queries.add(registration);
    if (this.traderId !== null) {
      registration.refetch();
    }

    return () => {
      this.queries.delete(registration);
      activeRead?.abort();
    };
  }

  private refetch(resources?: readonly RefreshResource[]): void {
    for (const query of this.queries) {
      if (resources === undefined || resources.some(resource => query.resources.has(resource))) {
        query.refetch();
      }
    }
  }
}

export const refreshSubscription = new RefreshSubscription();
