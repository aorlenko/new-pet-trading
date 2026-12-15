import type { ListMyNotifications } from "../Notifications/NotificationFeed";

const listMyNotifications: ListMyNotifications = async ({ signal }) => {
  const response = await fetch("/api/v1/me/notifications", {
    credentials: "same-origin",
    signal,
  });
  if (!response.ok) {
    throw new Error(`Notification request failed (HTTP ${response.status})`);
  }
  return response.json();
};

export default listMyNotifications;
