import type { ResourceRead } from "../../CAP-01";
import { WorkspaceRowActions } from "../../CAP-01/Workspace/contributions";
import { useWorkspaceQuery } from "../../CAP-01/Workspace/session";
import { PetLifecycleMetrics } from "../../CAP-03/Lifecycle/PetLifecycleMetrics";
import type { PetLifecycle } from "../../CAP-03/Lifecycle/PetLifecycleMetrics";

interface InventoryPet {
  lifecycle: PetLifecycle;
  marketValue: number;
  activeListing?: { listingId: string; askingPrice: number };
}

export interface TraderPanelSnapshot {
  inventory: readonly InventoryPet[];
  availableCash: number;
  lockedCash: number;
  totalPortfolioValue: number;
}

const dollars = new Intl.NumberFormat("en-US", { style: "currency", currency: "USD" });

export function TraderPanel({ binding }: { binding?: ResourceRead<void, TraderPanelSnapshot> }) {
  const result = useWorkspaceQuery(binding, undefined);

  switch (result.status) {
    case "unavailable":
      return <p>Unavailable</p>;
    case "idle":
      return <p role="status">Loading your inventory…</p>;
    case "error":
      return <p role="alert">Could not load your inventory and balances.</p>;
    case "ready":
      return <TraderPanelDetails {...result.data} />;
  }
}

export function TraderPanelDetails({
  inventory, availableCash, lockedCash, totalPortfolioValue,
}: TraderPanelSnapshot) {
  return (
    <>
      <dl>
        <dt>Available cash</dt>
        <dd>{dollars.format(availableCash)}</dd>
        <dt>Locked cash</dt>
        <dd>{dollars.format(lockedCash)}</dd>
        <dt>Total portfolio value</dt>
        <dd>{dollars.format(totalPortfolioValue)}</dd>
      </dl>
      <h4>Inventory</h4>
      {inventory.length === 0 ? <p>You do not own any pets yet.</p> : (
        <ul aria-label="Owned pets">
          {inventory.map(({ lifecycle, marketValue, activeListing }) => (
            <li key={lifecycle.petId}>
              <h5>{lifecycle.petId}</h5>
              {activeListing && <p><mark>Listed</mark> · Asking price {dollars.format(activeListing.askingPrice)}</p>}
              <p>Market value {dollars.format(marketValue)}</p>
              <PetLifecycleMetrics lifecycle={lifecycle} />
              <WorkspaceRowActions row={{
                resource: "traderPanel",
                petId: lifecycle.petId,
                listingId: activeListing?.listingId,
              }} />
            </li>
          ))}
        </ul>
      )}
    </>
  );
}
