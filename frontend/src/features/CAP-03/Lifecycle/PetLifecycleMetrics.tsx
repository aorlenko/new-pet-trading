import { formatAge, formatDesirability, formatDollars } from "../../../displayNumbers";

export interface PetLifecycle {
  petId: string;
  breedId: string;
  ageYears: number;
  lifespanYears: number;
  health: number;
  desirability: number;
  intrinsicValue: number;
  expired: boolean;
}

export function PetLifecycleMetrics({ lifecycle }: {
  lifecycle?: PetLifecycle | null;
}) {
  if (!lifecycle) return <p>Pet lifecycle unavailable.</p>;

  return (
    <dl>
      <dt>Age</dt>
      <dd>{formatAge(lifecycle.ageYears)}</dd>
      <dt>Health</dt>
      <dd>{lifecycle.health}%</dd>
      <dt>Desirability</dt>
      <dd>{formatDesirability(lifecycle.desirability)}</dd>
      <dt>Intrinsic value</dt>
      <dd>{formatDollars(lifecycle.intrinsicValue)}</dd>
      <dt>Lifecycle status</dt>
      <dd>{lifecycle.expired ? "Expired" : "Active"}</dd>
    </dl>
  );
}
