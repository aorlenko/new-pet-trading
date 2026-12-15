import { createElement } from "react";
import type { TraderFeature, WorkspaceRowAction } from "../CAP-01";
import { NewSupplyView } from "./NewSupply/NewSupplyView";
import type { NewSupplyBindings } from "./NewSupply/purchase";

const integrations = import.meta.glob<NewSupplyBindings>(
  "./NewSupply/integration/*.ts",
  { eager: true, import: "default" },
);
const actions = import.meta.glob<readonly WorkspaceRowAction[]>(
  "./NewSupply/actions/*.ts",
  { eager: true, import: "default" },
);

const bindings: NewSupplyBindings = Object.assign(
  {}, ...Object.keys(integrations).sort().map(path => integrations[path]),
);

export default {
  traderWorkspace: {
    views: [{
      id: "cap-02-new-supply",
      resource: "newSupply",
      Component: () => createElement(NewSupplyView, { bindings }),
    }],
    rowActions: Object.keys(actions).sort().flatMap(path => actions[path]),
  },
} satisfies TraderFeature;
