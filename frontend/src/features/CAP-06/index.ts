import { createElement } from "react";
import type { ResourceRead, TraderFeature } from "../CAP-01";
import { Market } from "./Market/Market";
import type { MarketResponse, PetAnalysis } from "./Market/Market";

type MarketRead = ResourceRead<void, MarketResponse>;
type AnalysisRead = ResourceRead<string, PetAnalysis | null>;

export interface MarketIntegration extends TraderFeature {
  getMarketListings?: MarketRead["read"];
  /** Return null when the listing analysis endpoint reports that the listing closed. */
  getPetAnalysis?: AnalysisRead["read"];
}

const integrations = import.meta.glob<MarketIntegration>("./integration/*.ts", {
  eager: true,
  import: "default",
});
const registrations = Object.keys(integrations).sort().map(path => integrations[path]);
const getMarketListings = registrations.find(entry => entry.getMarketListings)?.getMarketListings;
const getPetAnalysis = registrations.find(entry => entry.getPetAnalysis)?.getPetAnalysis;

const listings: MarketRead | undefined = getMarketListings && {
  resource: "marketView",
  read: getMarketListings,
};
const analysis: AnalysisRead | undefined = getPetAnalysis && {
  resource: "petAnalysis",
  refresh: ["marketView"],
  read: getPetAnalysis,
};

function MarketView() {
  return createElement(Market, { listings, analysis });
}

export default {
  traderWorkspace: {
    views: [{ id: "cap-06-market", resource: "marketView", Component: MarketView }],
    rowActions: registrations.flatMap(entry => entry.traderWorkspace?.rowActions ?? []),
  },
} satisfies TraderFeature;
