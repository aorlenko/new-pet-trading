import { createContext, useContext, useEffect, useState } from "react";
import type { TraderIdentity } from "../../../identity/client";
import { refreshSubscription } from "../../../refresh/subscription";
import type { RefreshResource, RefreshResult } from "../../../refresh/subscription";

export interface WorkspaceSession {
  trader: TraderIdentity;
  signal: AbortSignal;
}

export const WorkspaceSessionContext = createContext<WorkspaceSession | null>(null);

export function useWorkspaceSession(): WorkspaceSession {
  const session = useContext(WorkspaceSessionContext);
  if (!session) throw new Error("Trader workspace session is required");
  return session;
}

export interface ResourceRead<Input, Data> {
  resource: RefreshResource;
  refresh?: readonly RefreshResource[];
  read(input: Input, session: WorkspaceSession): Promise<Data>;
}

export interface ResourceCommand<Input, Data> {
  resource: RefreshResource;
  execute(input: Input, session: WorkspaceSession): Promise<Data>;
}

type WorkspaceQueryResult<Data> = RefreshResult<Data> | { status: "unavailable" };

export function useWorkspaceQuery<Input, Data>(
  binding: ResourceRead<Input, Data> | undefined,
  input: Input,
): WorkspaceQueryResult<Data> {
  const session = useWorkspaceSession();
  const [snapshot, setSnapshot] = useState<{
    binding: ResourceRead<Input, Data>;
    input: Input;
    result: RefreshResult<Data>;
  }>();

  useEffect(() => {
    if (!binding || session.signal.aborted) return;

    return refreshSubscription.register({
      resources: [binding.resource, ...(binding.refresh ?? [])],
      read: signal => binding.read(input, {
        trader: session.trader, signal: AbortSignal.any([signal, session.signal]),
      }),
      update: result => setSnapshot({ binding, input, result }),
    });
  }, [binding, input, session]);

  if (!binding) return { status: "unavailable" };
  if (snapshot?.binding === binding && Object.is(snapshot.input, input)) return snapshot.result;
  return { status: "idle" };
}

type CommandResult<Data> =
  | { status: "ready"; data: Data }
  | { status: "error"; error: unknown }
  | { status: "unavailable" | "cancelled" };

export function useWorkspaceCommand<Input, Data>(
  binding: ResourceCommand<Input, Data> | undefined,
) {
  const session = useWorkspaceSession();

  return async (input: Input): Promise<CommandResult<Data>> => {
    if (!binding) return { status: "unavailable" };
    if (session.signal.aborted) return { status: "cancelled" };

    try {
      const data = await binding.execute(input, session);
      return session.signal.aborted ? { status: "cancelled" } : { status: "ready", data };
    } catch (error) {
      return session.signal.aborted ? { status: "cancelled" } : { status: "error", error };
    }
  };
}
