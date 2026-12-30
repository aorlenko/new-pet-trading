import { createElement } from "react";
import type { ResourceRead, TraderFeature } from "../CAP-01";
import { MyListings, TraderPanel } from "./Inventory/TraderPanel";
import type { TraderPanelSnapshot } from "./Inventory/TraderPanel";

type TraderPanelRead = ResourceRead<void, TraderPanelSnapshot> & { resource: "traderPanel" };

interface InventoryIntegration extends TraderFeature {
  traderPanel?: TraderPanelRead;
}

// An integration can supply the session-scoped owner read and workspace actions.
const integrations = import.meta.glob<InventoryIntegration>(
  "./integration/*.ts",
  { eager: true, import: "default" },
);
const registrations = Object.keys(integrations).sort().map(path => integrations[path]);
const binding = registrations.find(registration => registration.traderPanel)?.traderPanel;

function TraderPanelView() {
  return createElement(TraderPanel, { binding });
}

function MyListingsView() {
  return createElement(MyListings, { binding });
}

export default {
  traderWorkspace: {
    views: [
      { id: "cap-04-trader-panel", resource: "traderPanel", Component: TraderPanelView },
      { id: "cap-04-my-listings", resource: "traderPanel", placement: "listingManagement", Component: MyListingsView },
    ],
    rowActions: registrations.flatMap(registration => registration.traderWorkspace?.rowActions ?? []),
  },
} satisfies TraderFeature;
