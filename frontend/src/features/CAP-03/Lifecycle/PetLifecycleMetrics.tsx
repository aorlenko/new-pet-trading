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

const intrinsicValueFormat = new Intl.NumberFormat("en-US", {
  style: "currency",
  currency: "USD",
});

export function PetLifecycleMetrics({ lifecycle }: {
  lifecycle?: PetLifecycle | null;
}) {
  if (!lifecycle) return <p>Pet lifecycle unavailable.</p>;

  return (
    <dl>
      <dt>Age</dt>
      <dd>{lifecycle.ageYears} {lifecycle.ageYears === 1 ? "year" : "years"}</dd>
      <dt>Health</dt>
      <dd>{lifecycle.health}%</dd>
      <dt>Desirability</dt>
      <dd>{lifecycle.desirability}</dd>
      <dt>Intrinsic value</dt>
      <dd>{intrinsicValueFormat.format(lifecycle.intrinsicValue)}</dd>
      <dt>Lifecycle status</dt>
      <dd>{lifecycle.expired ? "Expired" : "Active"}</dd>
    </dl>
  );
}
