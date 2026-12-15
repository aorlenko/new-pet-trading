import type { ResourceRead } from "../../CAP-01";
import type { TraderPanelSnapshot } from "../Inventory/TraderPanel";

const traderPanel = {
  resource: "traderPanel",
  // A change to the owner's active bid can change the pet's market value.
  refresh: ["sellerActiveBid"],
  async read(_input, { signal }) {
    const response = await fetch("/api/v1/me/trader-panel", {
      credentials: "same-origin",
      cache: "no-store",
      signal,
    });
    if (!response.ok) {
      throw new Error(`Could not read the Trader panel (HTTP ${response.status})`);
    }

    return response.json();
  },
} satisfies ResourceRead<void, TraderPanelSnapshot>;

export default { traderPanel };
