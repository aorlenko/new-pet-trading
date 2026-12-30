import { useId, useState } from "react";
import type { ResourceRead } from "../../CAP-01";
import { WorkspaceRowActions } from "../../CAP-01/Workspace/contributions";
import { useWorkspaceQuery, useWorkspaceSession } from "../../CAP-01/Workspace/session";
import { PetLifecycleMetrics, usePetLifecycle, type PetLifecycle } from "../../CAP-03";
import { petName } from "../../CAP-03/Lifecycle/petName";

export interface MarketResponse {
  listings: readonly MarketListing[];
}

interface MarketListing {
  listing: {
    listingId: string;
    petId: string;
    sellerId: string;
    askingPrice: number;
    listedAt: string;
  };
  breedId: string;
  breedName: string;
  mostRecentTradePrice: number | null;
  newSupplyCount: number;
}

export interface PetAnalysis {
  breedName: string;
  pet: PetLifecycle;
  maintenanceCost: number;
}

const dollars = new Intl.NumberFormat("en-US", { style: "currency", currency: "USD" });

export function Market({ listings, analysis }: {
  listings?: ResourceRead<void, MarketResponse>;
  analysis?: ResourceRead<string, PetAnalysis | null>;
}) {
  const result = useWorkspaceQuery(listings, undefined);
  const { trader } = useWorkspaceSession();
  const [selectedId, setSelectedId] = useState<string>();
  const analysisId = useId();

  if (result.status === "unavailable") return <p>Market listings unavailable.</p>;
  if (result.status === "idle") return <p role="status">Loading market listings…</p>;
  if (result.status === "error") return <p role="alert">Could not load market listings.</p>;

  const offers = result.data.listings.filter(({ listing }) => listing.sellerId !== trader.traderId);
  const active = offers.find(({ listing }) => listing.listingId === selectedId);
  return (
    <>
      <MarketListings
        listings={offers}
        selectedId={selectedId}
        onSelect={setSelectedId}
      />
      {selectedId !== undefined && (
        <section aria-labelledby={analysisId}>
          <h4 id={analysisId}>
            Pet analysis{active && ` for ${petName(active.listing.petId)} (${active.breedName})`}
          </h4>
          <button type="button" onClick={() => setSelectedId(undefined)}>Close analysis</button>
          {active
            ? <SelectedAnalysis key={selectedId} binding={analysis} row={active} />
            : <p role="status">This listing is no longer available.</p>}
        </section>
      )}
    </>
  );
}

export function MarketListings({ listings, selectedId, onSelect }: MarketResponse & {
  selectedId?: string;
  onSelect: (listingId: string) => void;
}) {
  if (listings.length === 0) return <p>No active listings.</p>;

  return (
    <ol aria-label="Active listings">
      {listings.map(({ breedName, listing, mostRecentTradePrice, newSupplyCount }) => {
        const { listingId, petId, askingPrice } = listing;
        const name = petName(petId);
        return (
          <li key={listingId}>
            <strong>{name}</strong> ({breedName})
            <dl>
              <dt>Asking price</dt>
              <dd>{dollars.format(askingPrice)}</dd>
              <dt>Last secondary trade</dt>
              <dd>{mostRecentTradePrice === null ? "No prior trade" : dollars.format(mostRecentTradePrice)}</dd>
              <dt>New supply</dt>
              <dd>{newSupplyCount}</dd>
            </dl>
            <button type="button" aria-pressed={selectedId === listingId} onClick={() => onSelect(listingId)}>
              Analyse {name}
            </button>
          </li>
        );
      })}
    </ol>
  );
}

function SelectedAnalysis({ binding, row }: {
  binding?: ResourceRead<string, PetAnalysis | null>;
  row: MarketListing;
}) {
  const { listingId, petId } = row.listing;
  const result = useWorkspaceQuery(binding, listingId);
  const lifecycle = usePetLifecycle(petId);
  if (result.status === "unavailable") return <p>Pet analysis unavailable.</p>;
  if (result.status === "idle") return <p role="status">Loading pet analysis…</p>;
  if (result.status === "error") return <p role="alert">Could not load pet analysis.</p>;
  if (!result.data) return <p role="status">This listing is no longer available.</p>;

  return (
    <>
      {lifecycle.status === "idle" && <p role="status">Loading pet lifecycle…</p>}
      {lifecycle.status === "error" && <p role="alert">Could not load pet lifecycle.</p>}
      <PetAnalysisDetails
        {...result.data}
        pet={lifecycle.status === "ready" ? lifecycle.data : undefined}
        hideLifecycle={lifecycle.status === "idle" || lifecycle.status === "error"}
      />
      <WorkspaceRowActions row={{ resource: "marketView", listingId, petId }} />
    </>
  );
}

export function PetAnalysisDetails({ pet, maintenanceCost, hideLifecycle }: {
  pet?: PetLifecycle | null;
  maintenanceCost: number;
  hideLifecycle?: boolean;
}) {
  return (
    <>
      {!hideLifecycle && <PetLifecycleMetrics lifecycle={pet} />}
      <dl>
        <dt>Breed maintenance</dt>
        <dd>{dollars.format(maintenanceCost)}</dd>
      </dl>
    </>
  );
}
