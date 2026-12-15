import { useMemo, useRef, useState } from "react";
import type { ResourceCommand, ResourceRead, WorkspaceRow, WorkspaceRowAction } from "../../CAP-01";
import { useWorkspaceCommand, useWorkspaceQuery, useWorkspaceSession } from "../../CAP-01/Workspace/session";
import { activeSellerBid, decisionFeedback, dollars } from "./bidDecisions";
import type { BidDecisionBindings, DecisionFeedback, DecisionTarget } from "./bidDecisions";

type BidCommand = ResourceCommand<{ bidId: string }, Response>;
type SellerBidQuery = ResourceRead<
  { listingId: string; petId: string },
  Awaited<ReturnType<typeof activeSellerBid>>
>;
type RunCommand = ReturnType<typeof useWorkspaceCommand<{ bidId: string }, Response>>;

function useBidDecision() {
  const inFlight = useRef(false);
  const [pending, setPending] = useState(false);
  const [feedback, setFeedback] = useState<DecisionFeedback>();
  const [closedBidId, setClosedBidId] = useState<string>();

  async function submit(run: RunCommand, target: DecisionTarget) {
    const bidId = target.action === "accept" ? target.bid.bidId : target.bidId;
    if (inFlight.current || closedBidId === bidId) return;
    inFlight.current = true;
    setPending(true);
    setFeedback(undefined);
    try {
      const result = await run({ bidId });
      if (result.status === "ready") {
        const outcome = await decisionFeedback(result.data, target);
        if (outcome.close) setClosedBidId(bidId);
        setFeedback(outcome);
      } else if (result.status === "error") {
        setFeedback({ kind: "error", message: "Could not confirm the bid decision.", close: false });
      }
    } finally {
      inFlight.current = false;
      setPending(false);
    }
  }
  return { submit, pending, feedback, closedBidId };
}

function Feedback({ feedback }: { feedback?: DecisionFeedback }) {
  return feedback && <p role={feedback.kind === "error" ? "alert" : "status"}>{feedback.message}</p>;
}

function BuyerWithdrawal({ bidId, binding }: { bidId: string; binding?: BidCommand }) {
  const withdraw = useWorkspaceCommand(binding);
  const { submit, pending, feedback, closedBidId } = useBidDecision();
  if (!binding) return <p>Bid withdrawal unavailable.</p>;
  return (
    <>
      {closedBidId !== bidId && (
        <button type="button" disabled={pending} onClick={() => void submit(withdraw, { action: "withdraw", bidId })}>
          Withdraw bid
        </button>
      )}
      <Feedback feedback={feedback} />
    </>
  );
}

function SellerDecisions({ listingId, petId, binding, acceptBinding, rejectBinding }: {
  listingId: string;
  petId: string;
  binding?: SellerBidQuery;
  acceptBinding?: BidCommand;
  rejectBinding?: BidCommand;
}) {
  const { trader } = useWorkspaceSession();
  const input = useMemo(() => ({ listingId, petId }), [listingId, petId]);
  const result = useWorkspaceQuery(binding, input);
  const accept = useWorkspaceCommand(acceptBinding);
  const reject = useWorkspaceCommand(rejectBinding);
  const { submit, pending, feedback, closedBidId } = useBidDecision();
  const bid = result.status === "ready" && "bid" in result.data ? result.data.bid : null;
  const readError = result.status === "ready" && "error" in result.data ? result.data.error
    : result.status === "error" ? "Could not load the active bid." : undefined;
  const noActiveBid = result.status === "ready" && !readError && !bid;

  return (
    <>
      {result.status === "unavailable" && <p>Seller bid actions unavailable.</p>}
      {result.status === "idle" && <p role="status">Loading the active bid…</p>}
      {readError && <p role="alert">{readError}</p>}
      {noActiveBid && <p>No active bid.</p>}
      {bid && bid.bidId !== closedBidId && (
        <>
          <p>Active bid from {bid.buyerTraderName} for {dollars.format(bid.amount)}</p>
          {acceptBinding ? (
            <button type="button" disabled={pending}
              onClick={() => void submit(accept, { action: "accept", bid, sellerTraderId: trader.traderId })}>
              Accept bid
            </button>
          ) : <p>Bid acceptance unavailable.</p>}
          {rejectBinding ? (
            <button type="button" disabled={pending}
              onClick={() => void submit(reject, { action: "reject", bidId: bid.bidId })}>
              Reject bid
            </button>
          ) : <p>Bid rejection unavailable.</p>}
        </>
      )}
      <Feedback feedback={feedback} />
    </>
  );
}

export default function bidActions(bindings: BidDecisionBindings): readonly WorkspaceRowAction[] {
  const { getActiveBidForSeller, withdrawBid, acceptBid, rejectBid } = bindings;
  const withdraw: BidCommand | undefined = withdrawBid && { resource: "ownBids", execute: withdrawBid };
  const accept: BidCommand | undefined = acceptBid && { resource: "sellerActiveBid", execute: acceptBid };
  const reject: BidCommand | undefined = rejectBid && { resource: "sellerActiveBid", execute: rejectBid };
  const sellerBid: SellerBidQuery | undefined = getActiveBidForSeller && {
    resource: "sellerActiveBid",
    async read({ listingId, petId }, session) {
      const response = await getActiveBidForSeller({ listingId }, session);
      return activeSellerBid(response, listingId, petId, session.trader.traderId);
    },
  };

  return [
    {
      id: "cap-07-buyer-withdrawal", resource: "ownBids",
      Component: ({ row }: { row: WorkspaceRow<"ownBids"> }) => (
        <BuyerWithdrawal key={row.bidId} bidId={row.bidId} binding={withdraw} />
      ),
    },
    {
      id: "cap-07-seller-bid-decisions", resource: "traderPanel",
      Component: ({ row }: { row: WorkspaceRow<"traderPanel"> }) => row.listingId ? (
        <SellerDecisions key={row.listingId} listingId={row.listingId} petId={row.petId}
          binding={sellerBid} acceptBinding={accept} rejectBinding={reject} />
      ) : null,
    },
  ];
}
