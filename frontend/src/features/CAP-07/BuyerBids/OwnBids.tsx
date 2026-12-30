import { formatDollars } from "../../../displayNumbers";
import { WorkspaceRowActions } from "../../CAP-01/Workspace/contributions";
import { useWorkspaceQuery } from "../../CAP-01/Workspace/session";
import { petName } from "../../CAP-03/Lifecycle/petName";
import { bidStatuses } from "./bids";
import type { ListOwnBids, OwnBidList } from "./bids";

export function OwnBids({ binding }: { binding?: ListOwnBids }) {
  const result = useWorkspaceQuery(binding, undefined);
  if (result.status === "unavailable") return <p>My bids unavailable.</p>;
  if (result.status === "idle") return <p role="status">Loading my bids…</p>;
  if (result.status === "error") return <p role="alert">Could not load my bids.</p>;
  return <OwnBidRows bids={result.data.bids} />;
}

export function OwnBidRows({ bids }: OwnBidList) {
  const visible = bids.filter(bid => Object.hasOwn(bidStatuses, bid.status));
  if (visible.length === 0) return <p>No bids.</p>;
  return (
    <ul aria-label="My bid statuses">
      {visible.map(({ bidId, petId, amount, status, reason }) => (
        <li key={bidId}>
          <strong>{petName(petId)}</strong> · {formatDollars(amount)} · {bidStatuses[status]}
          {reason && <> ({reason})</>}
          {status === "active" && <WorkspaceRowActions row={{ resource: "ownBids", bidId }} />}
        </li>
      ))}
    </ul>
  );
}
