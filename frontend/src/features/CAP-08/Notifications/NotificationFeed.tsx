import { useWorkspaceQuery } from "../../CAP-01/Workspace/session";
import type { ResourceRead, WorkspaceSession } from "../../CAP-01/Workspace/session";
import { petName } from "../../CAP-03/Lifecycle/petName";

interface Notification {
  notificationId: string;
  kind: "bidReceived" | "bidHighest" | "bidAccepted" | "bidRejected" | "bidWithdrawn" | "bidOutbid";
  pet: { petId: string; breed: string };
  price: number;
  counterparty: string;
  message: string;
}

export interface NotificationList {
  notifications: readonly Notification[];
}

export type ListMyNotifications = (session: WorkspaceSession) => Promise<NotificationList>;

const dollars = new Intl.NumberFormat("en-US", {
  style: "currency",
  currency: "USD",
  minimumFractionDigits: 0,
});

export function NotificationFeed({ binding }: { binding?: ResourceRead<void, NotificationList> }) {
  const result = useWorkspaceQuery(binding, undefined);

  if (result.status === "unavailable") return <p>Unavailable</p>;
  if (result.status === "idle") return <p role="status">Loading notifications…</p>;
  if (result.status === "error") return <p role="alert">Could not load notifications.</p>;

  return <NotificationEntries notifications={result.data.notifications} />;
}

export function NotificationEntries({ notifications }: NotificationList) {
  if (notifications.length === 0) return <p>No notifications yet.</p>;

  return (
    <ol>
      {notifications.map(({ notificationId, message, pet, price, counterparty }) => (
        <li key={notificationId}>
          <p>{message}</p>
          <dl>
            <dt>Pet</dt>
            <dd>{petName(pet.petId)} ({pet.breed})</dd>
            <dt>Amount</dt>
            <dd>{dollars.format(price)}</dd>
            <dt>Counterparty</dt>
            <dd>{counterparty}</dd>
          </dl>
        </li>
      ))}
    </ol>
  );
}
