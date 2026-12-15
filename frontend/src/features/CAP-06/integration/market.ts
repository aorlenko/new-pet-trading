import type { MarketIntegration } from "../index";

export default {
  async getMarketListings(_, { signal }) {
    const response = await fetch("/api/v1/market/listings", {
      credentials: "same-origin",
      signal,
    });
    if (!response.ok) {
      throw new Error(`Market listings request failed (HTTP ${response.status})`);
    }
    return response.json();
  },

  async getPetAnalysis(listingId, { signal }) {
    const response = await fetch(`/api/v1/listings/${encodeURIComponent(listingId)}/analysis`, {
      credentials: "same-origin",
      signal,
    });
    if (response.status === 404) return null;
    if (!response.ok) {
      throw new Error(`Pet analysis request failed (HTTP ${response.status})`);
    }
    return response.json();
  },
} satisfies MarketIntegration;
