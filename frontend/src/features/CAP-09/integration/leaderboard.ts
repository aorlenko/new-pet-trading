import type { ResourceRead } from "../../CAP-01";
import type { LeaderboardResponse } from "../Leaderboard/Leaderboard";

const readLeaderboard: ResourceRead<void, LeaderboardResponse>["read"] = async (_input, { signal }) => {
  const response = await fetch("/api/v1/leaderboard", {
    credentials: "same-origin",
    cache: "no-store",
    signal,
  });
  if (!response.ok) {
    throw new Error(`Could not read the leaderboard (HTTP ${response.status})`);
  }
  return response.json();
};

export default readLeaderboard;
