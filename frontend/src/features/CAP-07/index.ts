import { createElement } from "react";
import type { TraderFeature, WorkspaceRow } from "../CAP-01";
import { BatchBids, MarketBidActions } from "./BuyerBids/BidEntry";
import { OwnBids } from "./BuyerBids/OwnBids";
import type { ListOwnBids, PlaceBid, SubmitBidBatch } from "./BuyerBids/bids";

export interface BidIntegration extends TraderFeature {
  placeBid?: PlaceBid["execute"];
  submitBidBatch?: SubmitBidBatch["execute"];
  listOwnBids?: ListOwnBids["read"];
}

const integrations = import.meta.glob<BidIntegration>("./integration/*.ts", {
  eager: true,
  import: "default",
});
const registrations = Object.keys(integrations).sort().map(path => integrations[path]);
const placeBid = registrations.find(entry => entry.placeBid)?.placeBid;
const submitBidBatch = registrations.find(entry => entry.submitBidBatch)?.submitBidBatch;
const listOwnBids = registrations.find(entry => entry.listOwnBids)?.listOwnBids;

const single: PlaceBid | undefined = placeBid && { resource: "ownBids", execute: placeBid };
const batch: SubmitBidBatch | undefined = submitBidBatch && { resource: "ownBids", execute: submitBidBatch };
const ownBids: ListOwnBids | undefined = listOwnBids && { resource: "ownBids", read: listOwnBids };

function MarketBidAction({ row }: { row: WorkspaceRow<"marketView"> }) {
  return createElement(MarketBidActions, { row, placeBid: single, canBatch: Boolean(batch) });
}

export default {
  traderWorkspace: {
    views: [
      { id: "cap-07-bid-batch", resource: "marketView", Component: () => createElement(BatchBids, { binding: batch }) },
      { id: "cap-07-own-bids", resource: "ownBids", Component: () => createElement(OwnBids, { binding: ownBids }) },
      ...registrations.flatMap(entry => entry.traderWorkspace?.views ?? []),
    ],
    rowActions: [
      { id: "cap-07-market-bid", resource: "marketView", Component: MarketBidAction },
      ...registrations.flatMap(entry => entry.traderWorkspace?.rowActions ?? []),
    ],
  },
} satisfies TraderFeature;
