import { createElement } from "react";
import type { ResourceRead, TraderFeature } from "../CAP-01";
import { Leaderboard } from "./Leaderboard/Leaderboard";
import type { LeaderboardResponse } from "./Leaderboard/Leaderboard";

type LeaderboardRead = ResourceRead<void, LeaderboardResponse>;

// The integration entry default-exports the authenticated read function.
const integrations = import.meta.glob<LeaderboardRead["read"] | undefined>(
  "./integration/leaderboard.ts",
  { eager: true, import: "default" },
);
const read = integrations["./integration/leaderboard.ts"];
const binding: LeaderboardRead | undefined = read && { resource: "leaderboard", read };

function LeaderboardView() {
  return createElement(Leaderboard, { binding });
}

export default {
  traderWorkspace: {
    views: [{ id: "cap-09-leaderboard", resource: "leaderboard", Component: LeaderboardView }],
  },
} satisfies TraderFeature;
