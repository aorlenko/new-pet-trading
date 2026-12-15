import { useSyncExternalStore } from "react";
import type { WorkspaceRow } from "../../CAP-01";
import { useWorkspaceSession } from "../../CAP-01/Workspace/session";
import type { WorkspaceSession } from "../../CAP-01/Workspace/session";

type Listing = Pick<WorkspaceRow<"marketView">, "listingId" | "petId">;

function createSelection() {
  let entries: readonly Listing[] = [];
  const listeners = new Set<() => void>();

  function update(selection: readonly Listing[]) {
    entries = selection;
    listeners.forEach(listener => listener());
  }

  return {
    getSnapshot: () => entries,
    subscribe(listener: () => void) {
      listeners.add(listener);
      return () => { listeners.delete(listener); };
    },
    add(listing: Listing) {
      if (!entries.some(entry => entry.petId === listing.petId || entry.listingId === listing.listingId)) {
        update([...entries, listing]);
      }
    },
    remove(listings: readonly Listing[]) {
      update(entries.filter(entry => !listings.includes(entry)));
    },
  };
}

// Market replaces the selected analysis row when the buyer moves to another pet.
const selections = new WeakMap<WorkspaceSession, ReturnType<typeof createSelection>>();

export function useBatchSelection() {
  const session = useWorkspaceSession();
  let selection = selections.get(session);
  if (!selection) {
    selection = createSelection();
    selections.set(session, selection);
  }
  const entries = useSyncExternalStore(selection.subscribe, selection.getSnapshot, selection.getSnapshot);
  return { entries, add: selection.add, remove: selection.remove };
}
