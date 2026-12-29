import type { ComponentType } from "react";

export interface FeatureRoute {
  /** A unique absolute URL path. The app reserves /. */
  path: string;
  label: string;
  Component: ComponentType;
}

export interface WorkspaceContributionProps {
  headerActions: HTMLDivElement | null;
}

export interface WorkspaceContribution {
  /** A unique ID, for example cap-02-dictionary. */
  id: string;
  Component: ComponentType<WorkspaceContributionProps>;
}

export interface FeatureContribution {
  routes?: readonly FeatureRoute[];
  workspace?: readonly WorkspaceContribution[];
}

/**
 * Default-export an object that satisfies FeatureContribution from
 * features/CAP-xx/index.ts, where xx is the two-digit capability number.
 * The entry can discover optional bindings in its own integration/ directory
 * with a Vite build-time import such as import.meta.glob("./integration/*.ts").
 * Keep those imports in the feature entry so adding bindings needs no shell edits.
 */
const entries = import.meta.glob<FeatureContribution>(
  "./features/CAP-[0-9][0-9]/index.ts",
  { eager: true, import: "default" },
);

const features = Object.keys(entries).sort().map((entry) => entries[entry]);

export const featureRoutes = features.flatMap((feature) => feature.routes ?? []);
export const workspaceContributions = features.flatMap((feature) => feature.workspace ?? []);
