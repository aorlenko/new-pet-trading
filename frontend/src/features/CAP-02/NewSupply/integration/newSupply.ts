import type { NewSupplyBindings } from "../purchase";

async function readJson<Data>(path: string, signal: AbortSignal): Promise<Data> {
  const response = await fetch(path, {
    credentials: "same-origin",
    cache: "no-store",
    signal,
  });
  if (!response.ok) {
    throw new Error(`New supply read failed (HTTP ${response.status})`);
  }
  return response.json();
}

export default {
  dictionary: {
    resource: "newSupply",
    read: (_input, { signal }) => readJson("/api/v1/pet-dictionary", signal),
  },
  supply: {
    resource: "newSupply",
    read: (_input, { signal }) => readJson("/api/v1/new-supply", signal),
  },
  purchase: {
    resource: "newSupply",
    async execute(request, { signal }) {
      const response = await fetch("/api/v1/new-pet-purchases", {
        method: "POST",
        credentials: "same-origin",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify(request),
        signal,
      });

      if (response.status === 401) throw { code: "unauthorized" };
      if (response.status === 400 || response.status === 409) throw await response.json();
      if (!response.ok) {
        throw new Error(`New pet purchase failed (HTTP ${response.status})`);
      }
      const receipt = await response.json();
      if (!Array.isArray(receipt?.pets) || !receipt.pets.length || !Array.isArray(receipt.supplies)
        || !Number.isFinite(receipt.availableCash) || !Number.isFinite(receipt.totalRetailPrice)) {
        throw new Error("Missing purchase receipt");
      }
      return receipt;
    },
  },
} satisfies NewSupplyBindings;
