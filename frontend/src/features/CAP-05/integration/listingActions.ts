import type { ListingIntegration } from "../ListingActions/ListingActions";

async function listingResult(response: Response, expectedStatus: number) {
  if (response.status === expectedStatus) {
    return { ok: true } as const;
  }

  const error = await response.json().catch(() => undefined);
  return {
    ok: false,
    status: response.status,
    message: typeof error?.message === "string" ? error.message : undefined,
  } as const;
}

export default {
  // The committed writes publish targeted refresh signals for the workspace reads.
  createListing: {
    resource: "traderPanel",
    async execute({ petId, askingPrice }, { signal }) {
      const response = await fetch("/api/v1/listings", {
        method: "POST",
        credentials: "same-origin",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ petId, askingPrice }),
        signal,
      });

      return listingResult(response, 201);
    },
  },
  withdrawListing: {
    resource: "traderPanel",
    async execute({ listingId }, { signal }) {
      const response = await fetch(`/api/v1/listings/${encodeURIComponent(listingId)}/withdraw`, {
        method: "POST",
        credentials: "same-origin",
        signal,
      });

      return listingResult(response, 200);
    },
  },
} satisfies ListingIntegration;
