import { createElement } from "react";
import type { ResourceRead, TraderFeature } from "../CAP-01";
import { NotificationFeed } from "./Notifications/NotificationFeed";
import type { ListMyNotifications, NotificationList } from "./Notifications/NotificationFeed";

const integrations = import.meta.glob<ListMyNotifications>(
  "./integration/notifications.ts",
  { eager: true, import: "default" },
);
const listMyNotifications = integrations["./integration/notifications.ts"];
const binding: ResourceRead<void, NotificationList> | undefined = listMyNotifications
  ? {
      resource: "notifications",
      read: (_, session) => listMyNotifications(session),
    }
  : undefined;

function Notifications() {
  return createElement(NotificationFeed, { binding });
}

export default {
  traderWorkspace: {
    views: [{ id: "cap-08-notifications", resource: "notifications", Component: Notifications }],
  },
} satisfies TraderFeature;

export type { ListMyNotifications, NotificationList };
