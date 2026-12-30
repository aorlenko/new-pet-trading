import { Fragment, useEffect, useRef, useState } from "react";
import type { FormEvent } from "react";
import { createPortal } from "react-dom";
import type { WorkspaceContributionProps } from "../../../featureRegistry";
import { getCurrentTrader, signIn, signOut } from "../../../identity/client";
import type { TraderIdentity } from "../../../identity/client";
import { refreshSubscription } from "../../../refresh/subscription";
import type { RefreshResource } from "../../../refresh/subscription";
import { WorkspaceActionProvider } from "./contributions";
import type { TraderWorkspaceRegistration } from "./contributions";
import { WorkspaceSessionContext } from "./session";
import type { WorkspaceSession } from "./session";
import "./workspace.css";

const traders = [
  { traderId: "trader-a", displayName: "Trader A" },
  { traderId: "trader-b", displayName: "Trader B" },
  { traderId: "trader-c", displayName: "Trader C" },
] as const;

const screens = ["Dashboard", "Primary market", "Bids", "My listings"] as const;
type Screen = typeof screens[number];

const sections: readonly { screen: Screen; placement: RefreshResource | "listingManagement"; title?: string }[] = [
  { screen: "Primary market", placement: "newSupply", title: "Breed dictionary and buying" },
  { screen: "Bids", placement: "marketView", title: "Market listings" },
  { screen: "Bids", placement: "ownBids", title: "My bids" },
  { screen: "My listings", placement: "listingManagement" },
  { screen: "Dashboard", placement: "traderPanel", title: "Cash and owner inventory" },
  { screen: "Dashboard", placement: "petAnalysis", title: "Pet fundamentals" },
  { screen: "Dashboard", placement: "petLifecycle", title: "Pet lifecycle" },
  { screen: "Dashboard", placement: "notifications", title: "Notifications" },
  { screen: "Dashboard", placement: "leaderboard", title: "Leaderboard" },
];

export function createTraderWorkspace(registrations: readonly TraderWorkspaceRegistration[]) {
  const views = registrations.flatMap(registration => registration.views ?? []);
  const actions = registrations.flatMap(registration => registration.rowActions ?? []);
  const activeSections = sections.map(section => ({
    ...section,
    id: `trader-workspace-${section.placement}`,
    views: views.filter(view => (view.placement ?? view.resource) === section.placement),
  })).filter(section => section.views.length > 0);

  return function TraderWorkspace({ headerActions }: WorkspaceContributionProps) {
    const [screen, setScreen] = useState<Screen>("Dashboard");
    const [selected, setSelected] = useState<TraderIdentity>(traders[0]);
    const [session, setSession] = useState<WorkspaceSession | null>(null);
    const [busy, setBusy] = useState(true);
    const [error, setError] = useState("");
    const [signOutFailed, setSignOutFailed] = useState(false);
    const pending = useRef<AbortController | null>(null);
    const lifetime = useRef<AbortController | null>(null);

    function activate(trader: TraderIdentity) {
      lifetime.current = new AbortController();
      refreshSubscription.setTrader(trader);
      setSelected(trader);
      setScreen("Dashboard");
      setSession({ trader, signal: lifetime.current.signal });
    }

    useEffect(() => {
      const request = new AbortController();
      pending.current = request;

      async function restoreSession() {
        try {
          const trader = await getCurrentTrader(request.signal);
          if (!request.signal.aborted && trader) activate(trader);
        } catch {
          if (!request.signal.aborted) setError("Could not check the current sign-in.");
        } finally {
          if (!request.signal.aborted) {
            pending.current = null;
            setBusy(false);
          }
        }
      }

      void restoreSession();
      return () => {
        pending.current?.abort();
        pending.current = null;
        lifetime.current?.abort();
        refreshSubscription.setTrader(null);
      };
    }, []);

    async function changeSession(target: TraderIdentity, password?: string) {
      if (pending.current) return;

      const request = new AbortController();
      pending.current = request;
      lifetime.current?.abort();
      refreshSubscription.setTrader(null);
      setSession(null);
      setSelected(target);
      setError("");
      setSignOutFailed(false);
      setBusy(true);

      try {
        if (password === undefined) {
          await signOut();
        } else {
          const trader = await signIn({ username: target.traderId, password }, request.signal);
          if (request.signal.aborted) return;
          if (trader) activate(trader);
          else setError("The password did not match this Trader.");
        }
      } catch {
        if (!request.signal.aborted) {
          setError(password === undefined ? "Could not end the session." : "Could not sign in.");
          setSignOutFailed(password === undefined);
        }
      } finally {
        if (!request.signal.aborted) {
          pending.current = null;
          setBusy(false);
        }
      }
    }

    function selectTrader(trader: TraderIdentity) {
      if (session && trader.traderId !== session.trader.traderId) {
        void changeSession(trader);
      } else {
        setSelected(trader);
        setError("");
      }
    }

    function submit(event: FormEvent<HTMLFormElement>) {
      event.preventDefault();
      const form = event.currentTarget;
      const password = String(new FormData(form).get("password") ?? "");
      form.reset();
      void changeSession(selected, password);
    }

    return (
      <div className="trader-workspace">
        {session && headerActions && createPortal(
          <button type="button" onClick={() => void changeSession(selected)}>Sign out</button>,
          headerActions,
        )}
        <nav className="trader-workspace__accounts" aria-label="Trader accounts">
          {traders.map(trader => (
            <button type="button" key={trader.traderId} disabled={busy}
              aria-pressed={trader.traderId === selected.traderId}
              onClick={() => selectTrader(trader)}>
              {trader.displayName}
            </button>
          ))}
        </nav>
        <section aria-labelledby="trader-workspace-title">
          <h2 className="trader-workspace__heading" id="trader-workspace-title">
            {selected.displayName} workspace
          </h2>
          {error && <p role="alert">{error}</p>}
          {busy && <p role="status">Updating Trader session…</p>}
          {signOutFailed && !busy && (
            <button type="button" onClick={() => void changeSession(selected)}>Retry sign-out</button>
          )}
          {!busy && !session && !signOutFailed && (
            <form className="trader-workspace__sign-in" key={selected.traderId} onSubmit={submit}>
              <label>
                Password
                <input type="password" name="password" autoComplete="current-password" required />
              </label>
              <button type="submit">Sign in</button>
            </form>
          )}
          {session && (
            <WorkspaceSessionContext.Provider key={session.trader.traderId} value={session}>
              <WorkspaceActionProvider actions={screen === "Dashboard" ? [] : actions}>
                <nav aria-label="Workspace sections">
                  <ul className="trader-workspace__navigation">
                    {screens.map(name => (
                      <li key={name}>
                        <button type="button" aria-pressed={screen === name} onClick={() => setScreen(name)}>
                          {name}
                        </button>
                      </li>
                    ))}
                  </ul>
                </nav>
                <div className="trader-workspace__sections">
                  {activeSections.filter(section => section.screen === screen).map(({ id, title, views }) => {
                    const content = views.map(({ id: viewId, Component }) => <Component key={viewId} />);
                    return title ? (
                      <section aria-labelledby={id} key={id}>
                        <h3 id={id} tabIndex={-1}>{title}</h3>
                        {content}
                      </section>
                    ) : <Fragment key={id}>{content}</Fragment>;
                  })}
                </div>
              </WorkspaceActionProvider>
            </WorkspaceSessionContext.Provider>
          )}
        </section>
      </div>
    );
  };
}
