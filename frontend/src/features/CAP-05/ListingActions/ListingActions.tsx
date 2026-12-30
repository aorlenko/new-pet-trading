import { useEffect, useRef, useState } from "react";
import type { FormEvent } from "react";
import type { ResourceCommand, WorkspaceRow } from "../../CAP-01";
import { useWorkspaceCommand } from "../../CAP-01/Workspace/session";
import { petName } from "../../CAP-03/Lifecycle/petName";

type ListingResult = { ok: true } | { ok: false; status: number; message?: string };
type ListingCommand<Input> = ResourceCommand<Input, ListingResult> & { resource: "traderPanel" };

// Bindings report CAP-05 HTTP refusals as results so the row can show the server message.
export interface ListingIntegration {
  createListing?: ListingCommand<{ petId: string; askingPrice: number }>;
  withdrawListing?: ListingCommand<{ listingId: string }>;
}

export function ListingActions({
  row, createListing, withdrawListing,
}: ListingIntegration & { row: WorkspaceRow<"traderPanel"> }) {
  const create = useWorkspaceCommand(createListing);
  const withdraw = useWorkspaceCommand(withdrawListing);
  const [price, setPrice] = useState("");
  const [error, setError] = useState("");
  const [pending, setPending] = useState(false);
  const inFlight = useRef(false);
  const [submitted, setSubmitted] = useState<{ listingId?: string }>();
  const { listingId, petId } = row;
  const awaitingRefresh = submitted !== undefined && submitted.listingId === listingId;

  useEffect(() => {
    if (submitted && submitted.listingId !== listingId) {
      setSubmitted(undefined);
      setPrice("");
    }
  }, [listingId, submitted]);

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (inFlight.current || awaitingRefresh) return;

    const askingPrice = Number(price);
    if (listingId === undefined && (!Number.isFinite(askingPrice) || askingPrice <= 0)) {
      setError("Enter an asking price greater than zero.");
      return;
    }

    inFlight.current = true;
    setPending(true);
    setError("");
    const result = listingId === undefined
      ? await create({ petId, askingPrice })
      : await withdraw({ listingId });
    inFlight.current = false;
    setPending(false);

    if (result.status === "ready") {
      if (result.data.ok) {
        setSubmitted({ listingId });
      } else {
        const conflict = listingId === undefined
          ? "Withdraw the active listing before relisting this pet."
          : "This listing is no longer active.";
        setError(result.data.message || (result.data.status === 409
          ? conflict
          : "The listing request was refused."));
      }
    } else if (result.status === "error") {
      setError("Could not complete the listing request.");
    }
  }

  const available = listingId === undefined ? createListing : withdrawListing;
  if (!available) return (
    <>
      <p>Listing actions unavailable.</p>
      {error && <p role="alert">{error}</p>}
    </>
  );

  const disabled = pending || awaitingRefresh;
  return (
    <form onSubmit={submit} noValidate aria-label={`Manage listing for ${petName(petId)}`}>
      {listingId === undefined && (
        <label>
          Asking price (USD)
          <input
            type="number" step="any" name="askingPrice" required
            value={price} disabled={disabled}
            onChange={event => {
              setPrice(event.currentTarget.value);
              setError("");
            }}
          />
        </label>
      )}
      <button type="submit" disabled={disabled}>
        {listingId === undefined ? "List pet" : "Withdraw listing"}
      </button>
      {awaitingRefresh && <p role="status">Waiting for inventory to refresh.</p>}
      {error && <p role="alert">{error}</p>}
    </form>
  );
}
