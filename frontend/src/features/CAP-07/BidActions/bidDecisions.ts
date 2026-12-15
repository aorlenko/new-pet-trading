import type { ResourceCommand, ResourceRead } from "../../CAP-01";

type BidCommand = ResourceCommand<{ bidId: string }, Response>;
export type ReadSellerBid = ResourceRead<{ listingId: string }, Response>;

export interface BidDecisionBindings {
  getActiveBidForSeller?: ReadSellerBid["read"];
  withdrawBid?: BidCommand["execute"];
  acceptBid?: BidCommand["execute"];
  rejectBid?: BidCommand["execute"];
}

export interface SellerBid {
  bidId: string;
  listingId: string;
  petId: string;
  amount: number;
  buyerTraderId: string;
  buyerTraderName: string;
}

export type DecisionTarget =
  | { action: "withdraw" | "reject"; bidId: string }
  | { action: "accept"; bid: SellerBid; sellerTraderId: string };

export interface DecisionFeedback {
  kind: "success" | "error";
  message: string;
  close: boolean;
}

async function payload(response: Response): Promise<Record<string, unknown> | undefined> {
  const data: unknown = await response.json().catch(() => undefined);
  if (data && typeof data === "object" && !Array.isArray(data)) {
    return data as Record<string, unknown>;
  }
}

async function refusal(response: Response, resource: "listing" | "bid") {
  const fallback = response.status === 401 ? "A valid Trader session is required."
    : response.status === 404 ? `The ${resource} was not found.`
    : response.status === 409 ? `This ${resource} is no longer active.`
    : undefined;
  if (!fallback) return;
  const body = await payload(response);
  return typeof body?.message === "string" && body.message.trim() ? body.message : fallback;
}

export const dollars = new Intl.NumberFormat("en-US", { style: "currency", currency: "USD" });

export async function activeSellerBid(
  response: Response, listingId: string, petId: string, sellerTraderId: string,
): Promise<{ bid: SellerBid | null } | { error: string }> {
  if (response.status === 204) return { bid: null };
  if (response.status !== 200) {
    return { error: await refusal(response, "listing") ?? "Could not load the active bid." };
  }
  const bid = await payload(response);
  if (bid?.status !== "active" || bid.listingId !== listingId || bid.petId !== petId
    || typeof bid.bidId !== "string" || !bid.bidId
    || typeof bid.amount !== "number" || !Number.isFinite(bid.amount) || bid.amount < 0
    || typeof bid.buyerTraderId !== "string" || !bid.buyerTraderId || bid.buyerTraderId === sellerTraderId
    || typeof bid.buyerTraderName !== "string") {
    return { error: "Could not load the active bid." };
  }
  return { bid: {
    bidId: bid.bidId, listingId, petId, amount: bid.amount,
    buyerTraderId: bid.buyerTraderId, buyerTraderName: bid.buyerTraderName,
  } };
}

export async function decisionFeedback(response: Response, target: DecisionTarget): Promise<DecisionFeedback> {
  const error = await refusal(response, "bid");
  if (error) return { kind: "error", message: error, close: true };

  if (target.action === "reject" && response.status === 204) {
    return { kind: "success", message: "Bid rejected.", close: true };
  }
  if (target.action === "withdraw" && response.status === 200) {
    const body = await payload(response);
    if (body?.status === "withdrawn" && body.bidId === target.bidId) {
      return { kind: "success", message: "Bid withdrawn.", close: true };
    }
  }
  if (target.action === "accept" && response.status === 200) {
    const body = await payload(response);
    const { bid, sellerTraderId } = target;
    if (body?.bidId === bid.bidId && body.listingId === bid.listingId && body.petId === bid.petId
      && body.sellerTraderId === sellerTraderId && body.buyerTraderId === bid.buyerTraderId
      && body.price === bid.amount && body.mostRecentSecondaryMarketTradePrice === body.price) {
      return { kind: "success", message: `Trade completed for ${dollars.format(body.price)}.`, close: true };
    }
  }
  return { kind: "error", message: "Could not confirm the bid decision.", close: false };
}
