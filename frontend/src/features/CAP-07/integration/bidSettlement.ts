import type { BidIntegration } from "../index";

function decideBid(bidId: string, action: "withdraw" | "reject" | "accept", signal: AbortSignal) {
  return fetch(`/api/v1/bids/${encodeURIComponent(bidId)}/${action}`, {
    method: "POST",
    credentials: "same-origin",
    signal,
  });
}

export default {
  getActiveBidForSeller({ listingId }, { signal }) {
    return fetch(`/api/v1/listings/${encodeURIComponent(listingId)}/active-bid`, {
      credentials: "same-origin",
      cache: "no-store",
      signal,
    });
  },

  withdrawBid({ bidId }, { signal }) {
    return decideBid(bidId, "withdraw", signal);
  },

  rejectBid({ bidId }, { signal }) {
    return decideBid(bidId, "reject", signal);
  },

  acceptBid({ bidId }, { signal }) {
    return decideBid(bidId, "accept", signal);
  },
} satisfies BidIntegration;
