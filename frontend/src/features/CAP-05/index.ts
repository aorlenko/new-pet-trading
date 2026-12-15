import { createElement } from "react";
import type { TraderFeature, WorkspaceRow } from "../CAP-01";
import { ListingActions } from "./ListingActions/ListingActions";
import type { ListingIntegration } from "./ListingActions/ListingActions";

interface ListingRegistration extends ListingIntegration, TraderFeature {}

const integrations = import.meta.glob<ListingRegistration>(
  "./integration/*.ts",
  { eager: true, import: "default" },
);
const registrations = Object.keys(integrations).sort().map(path => integrations[path]);
const createListing = registrations.find(registration => registration.createListing)?.createListing;
const withdrawListing = registrations.find(registration => registration.withdrawListing)?.withdrawListing;

function OwnerListingActions({ row }: { row: WorkspaceRow<"traderPanel"> }) {
  return createElement(ListingActions, { row, createListing, withdrawListing });
}

export default {
  traderWorkspace: {
    rowActions: [
      { id: "cap-05-listing-actions", resource: "traderPanel", Component: OwnerListingActions },
      ...registrations.flatMap(registration => registration.traderWorkspace?.rowActions ?? []),
    ],
  },
} satisfies TraderFeature;
