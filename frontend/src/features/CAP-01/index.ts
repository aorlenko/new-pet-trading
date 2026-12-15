import type { FeatureContribution } from "../../featureRegistry";
import type { TraderFeature, TraderWorkspaceRegistration } from "./Workspace/contributions";
import { createTraderWorkspace } from "./Workspace/TraderWorkspace";

const entries = import.meta.glob<TraderFeature>(
  ["../CAP-[0-9][0-9]/index.ts", "!../CAP-01/index.ts"],
  { eager: true, import: "default" },
);
const integrations = import.meta.glob<TraderWorkspaceRegistration>(
  "./integration/*.ts",
  { eager: true, import: "default" },
);

const registrations = [
  ...Object.keys(entries).sort().flatMap(path => entries[path].traderWorkspace ?? []),
  ...Object.keys(integrations).sort().map(path => integrations[path]),
];

export default {
  workspace: [{ id: "cap-01-trader-workspace", Component: createTraderWorkspace(registrations) }],
} satisfies FeatureContribution;

export type {
  TraderFeature, TraderWorkspaceRegistration, WorkspaceRow, WorkspaceRowAction, WorkspaceView,
} from "./Workspace/contributions";
export type { ResourceCommand, ResourceRead } from "./Workspace/session";
