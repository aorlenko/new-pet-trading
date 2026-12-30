import { useRef, useState } from "react";
import type { FormEvent } from "react";
import type { WorkspaceRow } from "../../CAP-01";
import { useWorkspaceCommand, useWorkspaceSession } from "../../CAP-01/Workspace/session";
import { petName } from "../../CAP-03/Lifecycle/petName";
import { useBatchSelection } from "./batchSelection";
import { batchFailure, batchFeedback, bidAmount, singleFailure, singleFeedback } from "./bids";
import type { Feedback, PlaceBid, SubmitBidBatch, SubmitBidBatchRequest } from "./bids";

const invalidAmount = "Enter a nonnegative amount in dollars.";

function BidFeedback({ feedback, name }: { feedback?: Feedback; name?: string }) {
  if (!feedback) return null;
  return (
    <p role={feedback.kind === "error" ? "alert" : "status"}>
      {name && <>{name}. </>}
      {feedback.message}
    </p>
  );
}

export function MarketBidActions({ row, placeBid, canBatch }: {
  row: WorkspaceRow<"marketView">;
  placeBid?: PlaceBid;
  canBatch: boolean;
}) {
  const { entries, add } = useBatchSelection();
  const selected = entries.some(entry => entry.petId === row.petId || entry.listingId === row.listingId);

  return (
    <>
      <SingleBidForm key={row.listingId} listingId={row.listingId} binding={placeBid} />
      {canBatch && (
        <button type="button" disabled={selected} onClick={() => add(row)}>
          {selected ? "Added to bid batch" : "Add pet to bid batch"}
        </button>
      )}
    </>
  );
}

function SingleBidForm({ listingId, binding }: { listingId: string; binding?: PlaceBid }) {
  const execute = useWorkspaceCommand(binding);
  const session = useWorkspaceSession();
  const submitting = useRef(false);
  const [pending, setPending] = useState(false);
  const [feedback, setFeedback] = useState<Feedback>();

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!binding || submitting.current) return;
    const form = event.currentTarget;
    const amount = bidAmount(new FormData(form).get("amount"));
    if (amount === undefined) {
      setFeedback({ kind: "error", message: invalidAmount });
      return;
    }

    submitting.current = true;
    setPending(true);
    setFeedback(undefined);
    const input = { listingId, body: { amount } };
    try {
      const result = await execute(input);
      if (result.status === "cancelled") return;
      const outcome = result.status === "ready" ? await singleFeedback(result.data, input) : singleFailure;
      if (session.signal.aborted) return;
      setFeedback(outcome);
      if (outcome.kind === "success") form.reset();
    } finally {
      submitting.current = false;
      setPending(false);
    }
  }

  if (!binding) return <p>Single bidding unavailable.</p>;
  return (
    <form aria-label="Single bid" onSubmit={submit}>
      <label>
        Bid amount (USD)
        <input type="number" name="amount" min="0" step="any" required disabled={pending} />
      </label>
      <button type="submit" disabled={pending}>Place bid</button>
      <BidFeedback feedback={feedback} />
    </form>
  );
}

export function BatchBids({ binding }: { binding?: SubmitBidBatch }) {
  const execute = useWorkspaceCommand(binding);
  const session = useWorkspaceSession();
  const { entries, remove } = useBatchSelection();
  const submitting = useRef(false);
  const [pending, setPending] = useState(false);
  const [feedback, setFeedback] = useState<Feedback>();
  const feedbackPet = entries.find(entry => entry.listingId === feedback?.listingId);

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!binding || submitting.current || entries.length < 2) return;
    const form = new FormData(event.currentTarget);
    const bids: SubmitBidBatchRequest["bids"][number][] = [];
    for (const { listingId } of entries) {
      const amount = bidAmount(form.get(listingId));
      if (amount === undefined) {
        setFeedback({ kind: "error", message: invalidAmount, listingId });
        return;
      }
      bids.push({ listingId, amount });
    }

    submitting.current = true;
    setPending(true);
    setFeedback(undefined);
    const input = { bids };
    try {
      const result = await execute(input);
      if (result.status === "cancelled") return;
      const outcome = result.status === "ready" ? await batchFeedback(result.data, input) : batchFailure;
      if (session.signal.aborted) return;
      setFeedback(outcome);
      if (outcome.kind === "success") remove(entries);
    } finally {
      submitting.current = false;
      setPending(false);
    }
  }

  if (!binding) return <p>Batch bidding unavailable.</p>;
  return (
    <form aria-label="Bid batch" onSubmit={submit}>
      <h4>Bid batch</h4>
      {entries.length < 2 && <p>Add at least two different pets from Market listings.</p>}
      {entries.length > 0 && (
        <ul>
          {entries.map(entry => {
            const name = petName(entry.petId);
            return (
              <li key={entry.listingId}>
                <label>
                  Bid for {name} (USD)
                  <input type="number" name={entry.listingId} min="0" step="any" required disabled={pending} />
                </label>
                <button type="button" disabled={pending}
                  aria-label={`Remove ${name} from batch`}
                  onClick={() => { remove([entry]); setFeedback(undefined); }}>
                  Remove
                </button>
              </li>
            );
          })}
        </ul>
      )}
      <button type="submit" disabled={pending || entries.length < 2}>Submit bid batch</button>
      <BidFeedback feedback={feedback} name={feedbackPet && petName(feedbackPet.petId)} />
    </form>
  );
}
