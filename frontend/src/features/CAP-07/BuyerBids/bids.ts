import { formatPriceInMessage } from "../../../displayNumbers";
import type { ResourceCommand, ResourceRead } from "../../CAP-01";

export interface Bid {
  bidId: string;
  listingId: string;
  petId: string;
  amount: number;
  status: "active" | "rejected" | "withdrawn" | "outbid";
  reason?: string;
}

export interface OwnBidList {
  bids: readonly Bid[];
}

export interface PlaceBidInput {
  listingId: string;
  body: { amount: number };
}

export interface SubmitBidBatchRequest {
  bids: readonly { listingId: string; amount: number }[];
}

export type PlaceBid = ResourceCommand<PlaceBidInput, Response>;
export type SubmitBidBatch = ResourceCommand<SubmitBidBatchRequest, Response>;
export type ListOwnBids = ResourceRead<void, OwnBidList>;

export const bidStatuses = {
  active: "Active",
  rejected: "Rejected",
  withdrawn: "Withdrawn",
  outbid: "Outbid",
} satisfies Record<Bid["status"], string>;

export function bidAmount(value: FormDataEntryValue | null): number | undefined {
  if (typeof value !== "string" || !/^-?\d*\.?\d+(?:e[+-]?\d+)?$/i.test(value)) return;
  const amount = Number(value);
  if (Number.isFinite(amount) && amount >= 0) return amount;
}

interface Feedback {
  kind: "success" | "error";
  message: string;
  listingId?: string;
}

const singleFailure: Feedback = { kind: "error", message: "Could not confirm the bid. Check My bids." };
const batchFailure: Feedback = { kind: "error", message: "Could not confirm the batch. Check My bids." };
export { type Feedback, singleFailure, batchFailure };

function isBid(value: unknown): value is Bid {
  if (!value || typeof value !== "object") return false;
  const bid = value as Partial<Bid>;
  return typeof bid.bidId === "string" && typeof bid.listingId === "string"
    && typeof bid.petId === "string" && typeof bid.amount === "number"
    && Number.isFinite(bid.amount) && bid.amount >= 0
    && typeof bid.status === "string" && Object.hasOwn(bidStatuses, bid.status)
    && (bid.reason === undefined || typeof bid.reason === "string");
}

async function readBody(response: Response) {
  const body: unknown = await response.json().catch(() => undefined);
  if (body && typeof body === "object") {
    return body as { code?: unknown; message?: unknown; bid?: unknown; bids?: unknown; bidIndex?: unknown };
  }
}

export async function singleFeedback(response: Response, input: PlaceBidInput): Promise<Feedback> {
  const body = await readBody(response);
  if (response.status === 201 && isBid(body) && body.listingId === input.listingId) {
    if (body.status === "active") return { kind: "success", message: "Bid is active." };
    if (body.status === "rejected" && body.reason === "below active bid") {
      return { kind: "error", message: "Rejected: below active bid. Your cash remains unlocked." };
    }
  }
  if (response.status === 409 && body?.code === "equal_to_active_bid" && typeof body.message === "string") {
    const message = formatPriceInMessage(body.message, input.body.amount);
    return { kind: "error", message: `${message} Your cash remains unlocked.` };
  }
  if (response.status === 422 && body?.code === "insufficient_available_cash" && isBid(body.bid)
    && body.bid.listingId === input.listingId && body.bid.status === "rejected"
    && body.bid.reason === "insufficient available cash") {
    return { kind: "error", message: "Rejected: insufficient available cash. Your cash remains unlocked." };
  }
  if (response.status === 401) return { kind: "error", message: "Sign in again to place a bid." };
  if ([400, 403, 404, 409].includes(response.status) && typeof body?.code === "string"
    && typeof body.message === "string") {
    return { kind: "error", message: body.message };
  }
  return singleFailure;
}

export async function batchFeedback(response: Response, input: SubmitBidBatchRequest): Promise<Feedback> {
  const body = await readBody(response);
  if (response.status === 201 && Array.isArray(body?.bids) && body.bids.length === input.bids.length
    && body.bids.every((bid, index) => isBid(bid) && bid.status === "active"
      && bid.listingId === input.bids[index].listingId)) {
    return { kind: "success", message: "All bids in the batch are active." };
  }
  if (response.status === 401) return { kind: "error", message: "Sign in again to submit a bid batch." };
  if ([400, 403, 404, 409, 422].includes(response.status) && typeof body?.code === "string"
    && typeof body.message === "string") {
    const bid = typeof body.bidIndex === "number" && Number.isInteger(body.bidIndex)
      ? input.bids[body.bidIndex]
      : undefined;
    const message = bid && body.code === "equal_to_active_bid"
      ? formatPriceInMessage(body.message, bid.amount)
      : body.message;
    return { kind: "error", message: `No bids were created. ${message}`, listingId: bid?.listingId };
  }
  return batchFailure;
}
