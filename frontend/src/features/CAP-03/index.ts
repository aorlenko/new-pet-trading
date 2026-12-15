import type { TraderFeature, ResourceRead } from "../CAP-01";
import { useWorkspaceQuery } from "../CAP-01/Workspace/session";
import type { PetLifecycle } from "./Lifecycle/PetLifecycleMetrics";

export type PetLifecycleRead = ResourceRead<string, PetLifecycle | null> & {
  resource: "petLifecycle";
};

interface LifecycleIntegration extends TraderFeature {
  petLifecycle?: PetLifecycleRead;
}

const integrations = import.meta.glob<LifecycleIntegration>(
  "./integration/*.ts",
  { eager: true, import: "default" },
);
const registrations = Object.keys(integrations).sort().map(path => integrations[path]);
const lifecycleRead = registrations.find(registration => registration.petLifecycle)?.petLifecycle;

export function usePetLifecycle(petId: string) {
  return useWorkspaceQuery(lifecycleRead, petId);
}

export { PetLifecycleMetrics } from "./Lifecycle/PetLifecycleMetrics";
export type { PetLifecycle } from "./Lifecycle/PetLifecycleMetrics";

export default {
  traderWorkspace: {
    views: registrations.flatMap(registration => registration.traderWorkspace?.views ?? []),
    rowActions: registrations.flatMap(registration => registration.traderWorkspace?.rowActions ?? []),
  },
} satisfies TraderFeature;
