import type { BidIntegration } from "../index";

function submitBid(path: string, body: object, signal: AbortSignal): Promise<Response> {
  return fetch(path, {
    method: "POST",
    credentials: "same-origin",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify(body),
    signal,
  });
}

export default {
  placeBid({ listingId, body }, { signal }) {
    return submitBid(`/api/v1/listings/${encodeURIComponent(listingId)}/bids`, body, signal);
  },

  submitBidBatch(body, { signal }) {
    return submitBid("/api/v1/bids/batch", body, signal);
  },

  async listOwnBids(_, { signal }) {
    const response = await fetch("/api/v1/me/bids", {
      credentials: "same-origin",
      cache: "no-store",
      signal,
    });
    if (!response.ok) {
      throw new Error(`My bids request failed (HTTP ${response.status})`);
    }
    return response.json();
  },
} satisfies BidIntegration;
