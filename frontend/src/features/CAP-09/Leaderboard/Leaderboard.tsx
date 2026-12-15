import type { ResourceRead } from "../../CAP-01";
import { useWorkspaceQuery } from "../../CAP-01/Workspace/session";

export interface LeaderboardResponse {
  entries: readonly {
    traderName: string;
    totalPortfolioValue: number;
  }[];
}

const dollars = new Intl.NumberFormat("en-US", { style: "currency", currency: "USD" });

export function Leaderboard({ binding }: { binding?: ResourceRead<void, LeaderboardResponse> }) {
  const result = useWorkspaceQuery(binding, undefined);

  switch (result.status) {
    case "unavailable":
      return <p>Unavailable</p>;
    case "idle":
      return <p role="status">Loading leaderboard…</p>;
    case "error":
      return <p role="alert">Could not load the leaderboard.</p>;
    case "ready":
      return <LeaderboardTable entries={result.data.entries} />;
  }
}

export function LeaderboardTable({ entries }: LeaderboardResponse) {
  return (
    <table aria-label="Leaderboard totals">
      <thead>
        <tr>
          <th scope="col">Trader</th>
          <th scope="col">Portfolio total</th>
        </tr>
      </thead>
      <tbody>
        {entries.map(({ traderName, totalPortfolioValue }, index) => (
          <tr key={index}>
            <th scope="row">{traderName}</th>
            <td>{dollars.format(totalPortfolioValue)}</td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}
