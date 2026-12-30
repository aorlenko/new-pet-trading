import { createContext, useContext } from "react";
import type { ComponentType, ReactNode } from "react";
import type { FeatureContribution } from "../../../featureRegistry";
import type { RefreshResource } from "../../../refresh/subscription";

export interface WorkspaceView {
  id: string;
  resource: RefreshResource;
  /** Views that render their own panels can opt into a dedicated placement. */
  placement?: "listingManagement";
  Component: ComponentType;
}

interface RowTargets {
  newSupply: { breedId: string };
  traderPanel: { petId: string; listingId?: string };
  marketView: { petId: string; listingId: string };
  ownBids: { bidId: string };
  sellerActiveBid: { bidId: string; listingId: string };
}

type RowResource = keyof RowTargets;

export type WorkspaceRow<Resource extends RowResource = RowResource> = {
  [Key in Resource]: { resource: Key } & RowTargets[Key];
}[Resource];

export type WorkspaceRowAction = {
  [Resource in RowResource]: {
    id: string;
    resource: Resource;
    Component: ComponentType<{ row: WorkspaceRow<Resource> }>;
  };
}[RowResource];

export interface TraderWorkspaceRegistration {
  views?: readonly WorkspaceView[];
  rowActions?: readonly WorkspaceRowAction[];
}

export interface TraderFeature extends FeatureContribution {
  traderWorkspace?: TraderWorkspaceRegistration;
}

const RowActionsContext = createContext<readonly WorkspaceRowAction[]>([]);

export function WorkspaceActionProvider({
  actions, children,
}: { actions: readonly WorkspaceRowAction[]; children: ReactNode }) {
  return <RowActionsContext.Provider value={actions}>{children}</RowActionsContext.Provider>;
}

export function WorkspaceRowActions({ row }: { row: WorkspaceRow }) {
  const actions = useContext(RowActionsContext);
  return actions.map(action => renderAction(action, row));
}

function renderAction(action: WorkspaceRowAction, row: WorkspaceRow) {
  const { id, Component } = action;
  if (action.resource !== row.resource) return null;

  // The discriminants match, so this component receives the row shape it registered.
  const MatchingAction = Component as ComponentType<{ row: WorkspaceRow }>;
  return <MatchingAction key={id} row={row} />;
}
