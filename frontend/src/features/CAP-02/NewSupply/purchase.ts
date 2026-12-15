import type { ResourceCommand, ResourceRead } from "../../CAP-01";

export interface Breed {
  breedId: string;
  type: "Dog" | "Cat" | "Bird" | "Fish";
  breed: string;
  lifespanYears: number;
  startingDesirability: number;
  maintenanceCost: number;
  startingHealthPercent: 100;
  startingAgeYears: 0;
  fixedRetailPrice: number;
}

export interface BreedSupply {
  breedId: string;
  breed: string;
  newSupplyCount: number;
}

export interface PurchaseRequest {
  lines: { breed: string; quantity: number }[];
}

export interface PurchaseResult {
  totalRetailPrice: number;
  availableCash: number;
  pets: {
    petId: string;
    breed: string;
    ageYears: 0;
    healthPercent: 100;
    desirability: number;
    intrinsicValue: number;
    mostRecentSecondaryMarketTradePrice: null;
  }[];
  supplies: BreedSupply[];
}

interface Shortfall {
  breed: string;
  requestedQuantity: number;
  newSupplyCount: number;
}

interface CashConflict {
  availableCash: number;
  totalRetailPrice: number;
}

export type PurchaseFailure =
  | { code: "invalid_request" | "unauthorized" }
  | ({ code: "insufficient_available_cash" } & CashConflict)
  | { code: "insufficient_new_supply"; shortfalls: Shortfall[] }
  | ({ code: "insufficient_new_supply_and_available_cash"; shortfalls: Shortfall[] } & CashConflict);

// Reads and commands resolve with successful response bodies. A rejected
// purchase throws its contract body, or { code: "unauthorized" } for HTTP 401.
export interface NewSupplyBindings {
  dictionary?: ResourceRead<void, { breeds: Breed[] }> & { resource: "newSupply" };
  supply?: ResourceRead<void, { supplies: BreedSupply[] }> & { resource: "newSupply" };
  purchase?: ResourceCommand<PurchaseRequest, PurchaseResult> & { resource: "newSupply" };
}

export interface DraftLine {
  breedId: string;
  quantity: string;
}

export function preparePurchase(
  draft: readonly DraftLine[],
  breeds: readonly Breed[],
  supplies: readonly BreedSupply[],
) {
  if (!draft.length) return;

  const breedById = new Map(breeds.map(breed => [breed.breedId, breed]));
  const stockById = new Map(supplies.map(supply => [supply.breedId, supply.newSupplyCount]));
  const totals = new Map<Breed, number>();
  for (const line of draft) {
    const breed = breedById.get(line.breedId);
    const quantity = Number(line.quantity);
    if (!breed || !Number.isSafeInteger(quantity) || quantity <= 0) return;

    const total = (totals.get(breed) ?? 0) + quantity;
    if (!Number.isSafeInteger(total)) return;
    totals.set(breed, total);
  }

  const request: PurchaseRequest = { lines: [] };
  const shortfalls: Shortfall[] = [];
  let totalCents = 0;
  for (const [breed, quantity] of totals) {
    const stock = stockById.get(breed.breedId);
    if (stock === undefined) return;
    request.lines.push({ breed: breed.breed, quantity });
    totalCents += Math.round(breed.fixedRetailPrice * 100) * quantity;
    if (quantity > stock) {
      shortfalls.push({ breed: breed.breed, requestedQuantity: quantity, newSupplyCount: stock });
    }
  }

  return { request, totalRetailPrice: totalCents / 100, shortfalls };
}

const dollars = new Intl.NumberFormat("en-US", { style: "currency", currency: "USD" });

export function formatDollars(amount: number) {
  return dollars.format(amount);
}

export function describeShortfall(shortfall: Shortfall) {
  return `${shortfall.breed}: requested ${shortfall.requestedQuantity}, ${shortfall.newSupplyCount} in stock.`;
}

export function purchaseMessages(error: unknown): string[] {
  if (!error || typeof error !== "object" || !("code" in error)) {
    return ["Could not confirm the purchase."];
  }
  const failure = error as PurchaseFailure;
  switch (failure.code) {
    case "invalid_request":
      return ["Purchase refused. Choose known breeds and enter positive whole quantities."];
    case "unauthorized":
      return ["Sign in again to purchase new pets."];
    case "insufficient_new_supply":
      return ["Insufficient new supply.", ...failure.shortfalls.map(describeShortfall)];
    case "insufficient_available_cash":
      return ["Insufficient available cash.", describeCashConflict(failure)];
    case "insufficient_new_supply_and_available_cash":
      return [
        "Insufficient new supply and available cash.",
        ...failure.shortfalls.map(describeShortfall),
        describeCashConflict(failure),
      ];
    default:
      return ["Could not confirm the purchase."];
  }
}

function describeCashConflict(conflict: CashConflict) {
  return `The purchase requires ${formatDollars(conflict.totalRetailPrice)} and you have ${formatDollars(conflict.availableCash)} available.`;
}
