import type { PetLifecycleRead } from "../index";

const petLifecycle: PetLifecycleRead = {
  resource: "petLifecycle",
  async read(petId, { signal }) {
    const response = await fetch(`/api/v1/pets/${encodeURIComponent(petId)}/lifecycle`, {
      credentials: "same-origin",
      cache: "no-store",
      signal,
    });
    if (response.status === 404) return null;
    if (!response.ok) {
      throw new Error(`Pet lifecycle request failed (HTTP ${response.status})`);
    }

    return response.json();
  },
};

export default { petLifecycle };
