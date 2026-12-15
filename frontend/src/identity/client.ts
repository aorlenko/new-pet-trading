export interface TraderIdentity {
  traderId: string;
  displayName: string;
}

interface SignInCredentials {
  username: string;
  password: string;
}

const sessionUrl = "/api/v1/identity/session";

export async function signIn(
  credentials: SignInCredentials,
  signal?: AbortSignal,
): Promise<TraderIdentity | null> {
  return readTrader(await fetch(sessionUrl, {
    method: "POST",
    credentials: "same-origin",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify(credentials),
    signal,
  }));
}

export async function getCurrentTrader(signal?: AbortSignal): Promise<TraderIdentity | null> {
  return readTrader(await fetch(sessionUrl, { credentials: "same-origin", signal }));
}

export async function signOut(): Promise<void> {
  const response = await fetch(sessionUrl, { method: "DELETE", credentials: "same-origin" });
  if (!response.ok && response.status !== 401) {
    throw new Error(`Sign-out failed (HTTP ${response.status})`);
  }
}

async function readTrader(response: Response): Promise<TraderIdentity | null> {
  if (response.status === 401) {
    return null;
  }
  if (!response.ok) {
    throw new Error(`Trader identity request failed (HTTP ${response.status})`);
  }
  return response.json();
}
