import type { ResourceRead } from "../../CAP-01";
import { WorkspaceRowActions } from "../../CAP-01/Workspace/contributions";
import { useWorkspaceQuery } from "../../CAP-01/Workspace/session";
import { PetLifecycleMetrics } from "../../CAP-03/Lifecycle/PetLifecycleMetrics";
import type { PetLifecycle } from "../../CAP-03/Lifecycle/PetLifecycleMetrics";
import { petName } from "../../CAP-03/Lifecycle/petName";

type TraderPanelRead = ResourceRead<void, TraderPanelSnapshot>;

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

export function TraderPanel({ binding }: { binding?: TraderPanelRead }) {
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

export function MyListings({ binding }: { binding?: TraderPanelRead }) {
  const result = useWorkspaceQuery(binding, undefined);
  if (result.status !== "ready") {
    return (
      <section aria-label="My listings">
        {result.status === "unavailable" && <p>Listing inventory unavailable.</p>}
        {result.status === "idle" && <p role="status">Loading your listings…</p>}
        {result.status === "error" && <p role="alert">Could not load your listings.</p>}
      </section>
    );
  }

  const { inventory } = result.data;
  const unlisted = inventory.filter(pet => !pet.activeListing);
  const listed = inventory.filter(pet => pet.activeListing);
  return (
    <>
      <section aria-labelledby="trader-workspace-my-pets">
        <h3 id="trader-workspace-my-pets">My pets</h3>
        {unlisted.length > 0
          ? <OwnerPets pets={unlisted} label="Pets available to list" heading="h4" />
          : <p>{inventory.length ? "All your pets are listed." : "You do not own any pets yet."}</p>}
      </section>
      <section aria-labelledby="trader-workspace-listed-pets">
        <h3 id="trader-workspace-listed-pets">Listed pets</h3>
        {listed.length > 0
          ? <OwnerPets pets={listed} label="Actively listed pets" heading="h4" />
          : <p>You have no active listings.</p>}
      </section>
    </>
  );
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
      {inventory.length === 0
        ? <p>You do not own any pets yet.</p>
        : <OwnerPets pets={inventory} label="Owned pets" heading="h5" />}
    </>
  );
}

function OwnerPets({ pets, label, heading: PetHeading }: {
  pets: readonly InventoryPet[];
  label: string;
  heading: "h4" | "h5";
}) {
  return (
    <ul className="trader-workspace__pets" aria-label={label}>
      {pets.map(({ lifecycle, marketValue, activeListing }) => (
        <li key={lifecycle.petId}>
          <PetHeading>{petName(lifecycle.petId)}</PetHeading>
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
  );
}
